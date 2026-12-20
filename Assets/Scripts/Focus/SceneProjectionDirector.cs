using System;
using System.Collections;
using System.Collections.Generic;
using CoolingGame.Runtime.Presentation;
using UnityEngine;
using UnityEngine.Rendering;

namespace FocusTest
{
    /// <summary>
    /// 按当前地点布置真实投影：把独立的投影光放到地点指定的光位，并在游戏镜头外生成竖直剪影板。
    ///
    /// 板子用遮罩做 Alpha Clip，实体部分写入真实 Shadow Map；阴影由投影光照到桌面、
    /// 卡牌、报纸和笔记本上。KeyLight 只负责正常的桌面照明，不再参与投影。
    /// 地点由 TableEnvironment.CurrentSceneId 决定。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("FocusTest/Scene Projection Director")]
    public sealed class SceneProjectionDirector : MonoBehaviour, ISceneProjectionTransition
    {
        private const int BoardLayer = 2; // 内置 Ignore Raycast，不参与卡牌射线检测
        private const string ProjectionLightName = "Projection Light";

        [Header("引用（留空会自动查找 Projection Light / TableEnvironment）")]
        [SerializeField] private SceneProjectionProfile profile;
        [SerializeField] private Light projectionLight;
        [SerializeField] private TableEnvironment environment;

        [Header("调试")]
        [Tooltip("非空时无视 TableEnvironment，只显示这个地点的投影（供试玩/截图用）")]
        [SerializeField] private string forcedSceneId = "";

        [Header("切换地点动画")]
        [Tooltip("旧场景投影光移动到远处的时长（秒）")]
        [SerializeField] private float lightMoveAwayDuration = 0.35f;
        [Tooltip("新场景投影光从远处回到光位的时长（秒）")]
        [SerializeField] private float lightMoveInDuration = 0.45f;
        [Tooltip("投影光移开时沿光轴远离场景的距离")]
        [SerializeField] private float lightMoveAwayDistance = 80f;

        private bool _transitioning;
        private Coroutine _transitionRoutine;

        private readonly List<GameObject> _boards = new List<GameObject>();
        private readonly List<MeshRenderer> _boardRenderers = new List<MeshRenderer>();
        private readonly List<Material> _materials = new List<Material>();
        private GameObject _root;
        private Mesh _quadMesh;
        private string _activeSceneId;
        private bool _warnedMissingLight;
        private bool _previewBoardsVisible;
        private SceneProjectionProfile.ProjectionLightKind _activeLightKind = SceneProjectionProfile.ProjectionLightKind.Spot;

        public string ActiveSceneId => _activeSceneId;
        public string ForcedSceneId => forcedSceneId;
        public SceneProjectionProfile Profile => profile;
        public Light ProjectionLight => projectionLight;
        public TableEnvironment EnvironmentReference => environment;
        public int BoardCount => _boards.Count;
        public bool IsTransitioning => _transitioning;

        /// <summary>
        /// 默认 false：剪影板只进入 Shadow Map，不对任何相机可见（游戏内只保留投影）。
        /// 只有调试工具会把它设为 true，让调试相机能看到板子以方便摆放和选中。
        /// </summary>
        public bool PreviewBoardsVisible
        {
            get => _previewBoardsVisible;
            set
            {
                if (_previewBoardsVisible == value)
                {
                    return;
                }

                _previewBoardsVisible = value;
                ApplyBoardPreviewVisibility();
            }
        }

        private void Awake()
        {
            ResolveReferences();
        }

        private void OnEnable()
        {
            ResolveReferences();
        }

        private void Start()
        {
            ResolveReferences();
            Rebuild(ResolveSceneId());
        }

        private void Update()
        {
            if (_transitioning)
            {
                return;
            }

            if (profile == null)
            {
                return;
            }

            ResolveReferences();
            if (projectionLight == null)
            {
                return;
            }

            string sceneId = ResolveSceneId();
            if (sceneId != _activeSceneId)
            {
                Rebuild(sceneId);
            }
        }

        private void OnDestroy()
        {
            Clear();
            if (_quadMesh != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_quadMesh);
                }
                else
                {
                    DestroyImmediate(_quadMesh);
                }

                _quadMesh = null;
            }
        }

        /// <summary>强制预览某个地点；传空字符串恢复跟随 TableEnvironment。</summary>
        public void SetForcedScene(string sceneId)
        {
            forcedSceneId = string.IsNullOrEmpty(sceneId) ? "" : sceneId;
            Rebuild(ResolveSceneId());
        }

        /// <summary>恢复跟随 TableEnvironment 的当前地点。</summary>
        public void ClearForcedScene()
        {
            SetForcedScene("");
        }

        /// <summary>立即按当前地点重建投影。</summary>
        public void RebuildNow()
        {
            ResolveReferences();
            Rebuild(ResolveSceneId());
        }

        /// <summary>供编辑器/测试用：不依赖当前环境，直接布置某个地点。</summary>
        public void RebuildForScene(string sceneId)
        {
            ResolveReferences();
            Rebuild(sceneId);
        }

        /// <summary>供编辑器/测试用：替换配置引用。</summary>
        public void Configure(SceneProjectionProfile newProfile, Light newProjectionLight, TableEnvironment newEnvironment)
        {
            profile = newProfile;
            projectionLight = newProjectionLight;
            environment = newEnvironment;
        }

        private string ResolveSceneId()
        {
            if (!string.IsNullOrEmpty(forcedSceneId))
            {
                return forcedSceneId;
            }

            return environment != null ? environment.CurrentSceneId : "";
        }

        private void ResolveReferences()
        {
            if (projectionLight == null)
            {
                GameObject lightObject = GameObject.Find(ProjectionLightName);
                if (lightObject != null)
                {
                    projectionLight = lightObject.GetComponent<Light>();
                }
            }

            if (environment == null)
            {
                environment = FindAnyObjectByType<TableEnvironment>(FindObjectsInactive.Include);
            }
        }

        private void Rebuild(string sceneId)
        {
            Clear();
            _activeSceneId = sceneId ?? "";

            if (profile == null || profile.CutoutMaterial == null || string.IsNullOrEmpty(sceneId))
            {
                return;
            }

            if (projectionLight == null)
            {
                if (!_warnedMissingLight)
                {
                    _warnedMissingLight = true;
                    Debug.LogWarning("[场景投影] 找不到 Projection Light，无法计算剪影板的投影方向。", this);
                }

                return;
            }

            SceneProjectionProfile.SceneConfig config = profile.FindScene(sceneId);
            if (config == null)
            {
                return;
            }

            ApplyLightConfig(config);
            CreateProjectionRoot(sceneId, config, config.LightPosition);
        }

        private void CreateProjectionRoot(string sceneId, SceneProjectionProfile.SceneConfig config, Vector3 lightPosition)
        {
            _root = new GameObject("Projection_" + sceneId);
            _root.transform.SetParent(transform, false);
            _root.transform.localPosition = Vector3.zero;
            _root.transform.localRotation = Quaternion.identity;
            _root.transform.localScale = Vector3.one;

            if (config.Layers == null)
            {
                return;
            }

            // 板子的朝向按「投影光最终所在的灯位」来算，而不是按当前动画中的实际位置：
            // 切场景时新遮罩先搭好，投影光还在远处，不能把板子朝到错误方向。
            Vector3 forward = config.LightTarget - lightPosition;
            forward = forward.sqrMagnitude < 0.000001f ? Vector3.down : forward.normalized;

            for (int i = 0; i < config.Layers.Count; i++)
            {
                SceneProjectionProfile.Layer layer = config.Layers[i];
                if (layer == null || layer.Mask == null || layer.Hidden)
                {
                    continue;
                }

                TryCreateBoard(sceneId, i, layer, lightPosition, forward);
            }
        }

        private void ApplyLightConfig(SceneProjectionProfile.SceneConfig config)
        {
            ApplyLightSettings(config);
            SetLightPose(config.LightPosition, config.LightTarget);
        }

        /// <summary>只改灯光参数（颜色/强度/范围/遮罩层），不改投影光位置与朝向。</summary>
        private void ApplyLightSettings(SceneProjectionProfile.SceneConfig config)
        {
            ApplyLightRuntimeSetup(config);
            ApplyLightState(StateFromConfig(config));
        }

        /// <summary>切场动画里参与插值的投影光参数。</summary>
        private struct ProjectionLightState
        {
            public Color color;
            public float intensity;
            public float range;
            public float spotAngle;
            public float innerSpotAngle;
            public float shadowStrength;
        }

        private ProjectionLightState CaptureLightState()
        {
            var state = new ProjectionLightState
            {
                color = Color.white,
                intensity = 1f,
                range = 10f,
                spotAngle = 30f,
                innerSpotAngle = 20f,
                shadowStrength = 1f,
            };

            if (projectionLight != null)
            {
                state.color = projectionLight.color;
                state.intensity = projectionLight.intensity;
                state.range = projectionLight.range;
                state.spotAngle = projectionLight.spotAngle;
                state.innerSpotAngle = projectionLight.innerSpotAngle;
                state.shadowStrength = projectionLight.shadowStrength;
            }

            return state;
        }

        private static ProjectionLightState StateFromConfig(SceneProjectionProfile.SceneConfig config)
        {
            float spot = Mathf.Clamp(config.SpotAngle, 5f, 179f);
            return new ProjectionLightState
            {
                color = config.LightColor,
                intensity = Mathf.Max(0f, config.LightIntensity),
                range = Mathf.Max(1f, config.LightRange),
                spotAngle = spot,
                innerSpotAngle = Mathf.Clamp(config.InnerSpotAngle, 1f, spot - 1f),
                shadowStrength = Mathf.Clamp01(config.ShadowStrength),
            };
        }

        private void ApplyLightState(ProjectionLightState state)
        {
            if (projectionLight == null)
            {
                return;
            }

            projectionLight.color = state.color;
            projectionLight.intensity = Mathf.Max(0f, state.intensity);
            projectionLight.range = Mathf.Max(1f, state.range);
            projectionLight.spotAngle = Mathf.Clamp(state.spotAngle, 5f, 179f);
            projectionLight.innerSpotAngle = Mathf.Clamp(state.innerSpotAngle, 1f, projectionLight.spotAngle - 1f);
            projectionLight.shadowStrength = Mathf.Clamp01(state.shadowStrength);
        }

        private void ApplyLightBlendValues(ProjectionLightState from, ProjectionLightState to, float t)
        {
            if (projectionLight == null)
            {
                return;
            }

            float k = Mathf.Clamp01(t);
            ApplyLightState(new ProjectionLightState
            {
                color = Color.Lerp(from.color, to.color, k),
                intensity = Mathf.Lerp(from.intensity, to.intensity, k),
                range = Mathf.Lerp(from.range, to.range, k),
                spotAngle = Mathf.Lerp(from.spotAngle, to.spotAngle, k),
                innerSpotAngle = Mathf.Lerp(from.innerSpotAngle, to.innerSpotAngle, k),
                shadowStrength = Mathf.Lerp(from.shadowStrength, to.shadowStrength, k),
            });
        }

        /// <summary>只改灯光类型/阴影/遮罩层，不改数值参数与位置朝向。</summary>
        private void ApplyLightRuntimeSetup(SceneProjectionProfile.SceneConfig config)
        {
            _activeLightKind = config.LightKind;
            projectionLight.type = ToUnityLightType(config.LightKind);
            projectionLight.shadows = LightShadows.Soft;

            // 剪影板只应该被投影光照到；KeyLight 的照明要保持原样，不能把板子投成第二层影子。
            projectionLight.cullingMask |= 1 << BoardLayer;
            GameObject keyObject = GameObject.Find("KeyLight");
            if (keyObject != null)
            {
                Light key = keyObject.GetComponent<Light>();
                if (key != null)
                {
                    key.cullingMask &= ~(1 << BoardLayer);
                }
            }
        }

        private void SetLightPose(Vector3 lightPosition, Vector3 lightTarget)
        {
            Vector3 direction = lightTarget - lightPosition;
            Vector3 forward = direction.sqrMagnitude < 0.000001f ? Vector3.down : direction.normalized;
            projectionLight.transform.position = lightPosition;
            projectionLight.transform.rotation = LookRotationFor(forward);
        }

        private static Quaternion LookRotationFor(Vector3 forward)
        {
            return Mathf.Abs(forward.y) > 0.9995f
                ? Quaternion.LookRotation(forward, Vector3.forward)
                : Quaternion.LookRotation(forward, Vector3.up);
        }

        // ────────────────────────────────────────────────────────────────
        // 切换地点动画（ISceneProjectionTransition）
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// 切场景投影动画：旧投影光移到远处 → 移去旧投影 → onMidpoint（切换环境）→
        /// 搭好新地点遮罩 → 新投影光从远处回到光位 → onCompleted。
        /// 动画期间不允许玩家操作，由 TableInteraction 的 PlayerState.SceneTransition 负责锁输入和延迟发牌。
        /// </summary>
        public void PlaySceneTransition(string toSceneId, Action onMidpoint, Action onCompleted)
        {
            ResolveReferences();

            if (_transitionRoutine != null)
            {
                StopCoroutine(_transitionRoutine);
                _transitionRoutine = null;
            }

            _transitioning = true;
            _transitionRoutine = StartCoroutine(TransitionRoutine(toSceneId, onMidpoint, onCompleted));
        }

        private IEnumerator TransitionRoutine(string toSceneId, Action onMidpoint, Action onCompleted)
        {
            string targetSceneId = string.IsNullOrEmpty(forcedSceneId) ? (toSceneId ?? "") : forcedSceneId;
            SceneProjectionProfile.SceneConfig oldConfig = null;
            if (profile != null && !string.IsNullOrEmpty(_activeSceneId))
            {
                oldConfig = profile.FindScene(_activeSceneId);
            }

            bool hasLight = projectionLight != null;

            // 动画参数以场景里的 TableConfig（游戏设置 → 场景与光照 → 场景切换动画）为准
            TableConfig tableConfig = FindAnyObjectByType<TableConfig>();
            float moveAwayDistance = Mathf.Max(
                0f, tableConfig != null ? tableConfig.SceneLightMoveAwayDistance : lightMoveAwayDistance);
            float moveAwayDuration = Mathf.Max(
                0f, tableConfig != null ? tableConfig.SceneLightMoveAwayDuration : lightMoveAwayDuration);
            float moveInDuration = Mathf.Max(
                0f, tableConfig != null ? tableConfig.SceneLightMoveInDuration : lightMoveInDuration);
            float totalDuration = moveAwayDuration + moveInDuration;

            SceneProjectionProfile.SceneConfig config =
                profile != null && !string.IsNullOrEmpty(targetSceneId) ? profile.FindScene(targetSceneId) : null;
            bool canBuildNew = hasLight && profile != null && profile.CutoutMaterial != null && config != null;

            ProjectionLightState fromState = CaptureLightState();
            ProjectionLightState toState = canBuildNew ? StateFromConfig(config) : fromState;
            Quaternion startRotation = hasLight ? projectionLight.transform.rotation : Quaternion.identity;
            Vector3 startPosition = hasLight ? projectionLight.transform.position : Vector3.zero;
            Vector3 farPosition = startPosition;
            if (hasLight)
            {
                // 旧光沿光轴移远；光位/朝向的起点都取自当前位置，避免中点跳变。
                Vector3 awayDirection = oldConfig != null
                    ? startPosition - oldConfig.LightTarget
                    : -projectionLight.transform.forward;
                if (awayDirection.sqrMagnitude < 0.000001f)
                {
                    awayDirection = Vector3.up;
                }

                farPosition = startPosition + awayDirection.normalized * moveAwayDistance;
            }

            // 主灯 / 环境光 / 背景 / 桌布色调：整段动画连续插值，不再在中点硬切。
            // forcedSceneId 只影响投影预览；环境仍按流程实际切换的场景走。
            string environmentSceneId = string.IsNullOrEmpty(toSceneId) ? targetSceneId : toSceneId;
            TableEnvironment env = environment != null
                ? environment
                : FindAnyObjectByType<TableEnvironment>(FindObjectsInactive.Include);
            if (env != null)
            {
                env.BeginLightingTransition(environmentSceneId);
            }

            // 1. 旧投影光移远：采用加速曲线，中点处的运动不“刹车”。
            if (hasLight && moveAwayDuration > 0f)
            {
                float elapsed = 0f;
                while (elapsed < moveAwayDuration)
                {
                    elapsed += Time.deltaTime;
                    float a = Mathf.Clamp01(elapsed / moveAwayDuration);
                    float eased = a * a;
                    projectionLight.transform.position = Vector3.Lerp(startPosition, farPosition, eased);
                    projectionLight.transform.rotation = startRotation;
                    float k = overallProgress(elapsed, totalDuration);
                    ApplyLightBlendValues(fromState, toState, k);
                    if (env != null)
                    {
                        env.ApplyLightingTransition(k);
                    }

                    yield return null;
                }
            }

            if (hasLight)
            {
                projectionLight.transform.position = farPosition;
                projectionLight.transform.rotation = startRotation;
            }

            // 2. 移去旧场景的投影剪影板
            Clear();
            _activeSceneId = targetSceneId;

            // 3. 中点：切换场景内容（桌布贴图/地点牌正面/显隐），灯光本身保持连续插值
            onMidpoint?.Invoke();

            if (!canBuildNew)
            {
                if (env != null)
                {
                    env.FinishLightingTransition(environmentSceneId);
                }

                _transitioning = false;
                _transitionRoutine = null;
                onCompleted?.Invoke();
                yield break;
            }

            // 4. 中点：只在这里换投影光类型与遮罩层，再按新地点灯位搭新遮罩（此时光还在远处）
            ApplyLightRuntimeSetup(config);
            projectionLight.transform.rotation = startRotation;

            Vector3 destination = config.LightPosition;
            Quaternion startRotationAtMid = projectionLight.transform.rotation;
            Quaternion destinationRotation = LookRotationFor(
                (config.LightTarget - destination).sqrMagnitude < 0.000001f
                    ? Vector3.down
                    : (config.LightTarget - destination).normalized);

            CreateProjectionRoot(targetSceneId, config, destination);

            // 5. 新光移入 + 朝向连续转到目标点，同时把灯光参数/环境光收束到目标值
            if (moveInDuration > 0f)
            {
                float elapsed = 0f;
                while (elapsed < moveInDuration)
                {
                    elapsed += Time.deltaTime;
                    float b = Mathf.Clamp01(elapsed / moveInDuration);
                    float eased = 1f - (1f - b) * (1f - b);
                    projectionLight.transform.position = Vector3.Lerp(farPosition, destination, eased);
                    projectionLight.transform.rotation =
                        Quaternion.Slerp(startRotationAtMid, destinationRotation, eased);
                    float k = overallProgress(moveAwayDuration + elapsed, totalDuration);
                    ApplyLightBlendValues(fromState, toState, k);
                    if (env != null)
                    {
                        env.ApplyLightingTransition(k);
                    }

                    yield return null;
                }
            }

            // 收尾：落到精确目标值
            projectionLight.transform.position = destination;
            projectionLight.transform.rotation = destinationRotation;
            ApplyLightState(toState);
            if (env != null)
            {
                env.FinishLightingTransition(environmentSceneId);
            }

            _transitioning = false;
            _transitionRoutine = null;
            onCompleted?.Invoke();
        }

        /// <summary>整段动画的归一化进度（0~1），平滑起止，中点推进速度连续。</summary>
        private static float overallProgress(float elapsed, float totalDuration)
        {
            if (totalDuration <= 0.0001f)
            {
                return 1f;
            }

            return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / totalDuration));
        }

        private static LightType ToUnityLightType(SceneProjectionProfile.ProjectionLightKind kind)
        {
            switch (kind)
            {
                case SceneProjectionProfile.ProjectionLightKind.Point:
                    return LightType.Point;
                case SceneProjectionProfile.ProjectionLightKind.Directional:
                    return LightType.Directional;
                default:
                    return LightType.Spot;
            }
        }

        private void TryCreateBoard(string sceneId, int index, SceneProjectionProfile.Layer layer, Vector3 lightPosition, Vector3 lightForward)
        {
            EnsureQuadMesh();

            GameObject board = new GameObject(string.IsNullOrEmpty(layer.Label) ? "Layer " + (index + 1) : layer.Label);
            board.layer = BoardLayer;
            board.transform.SetParent(_root.transform, false);
            board.transform.position = layer.BoardPosition;

            // 板子保持竖直并正对来光方向；遮罩在光路中的投影形状最接近原图。
            // 平行光的射线互相平行，所有板子都朝同一个来光方向；点/聚光灯则各自朝向光源位置。
            Vector3 toLight = _activeLightKind == SceneProjectionProfile.ProjectionLightKind.Directional
                ? -lightForward
                : lightPosition - layer.BoardPosition;
            toLight.y = 0f;
            if (toLight.sqrMagnitude < 0.0001f)
            {
                toLight = Vector3.back;
            }

            board.transform.rotation =
                Quaternion.LookRotation(toLight.normalized, Vector3.up)
                * Quaternion.Euler(0f, layer.YawOffsetDegrees, 0f);
            board.transform.localScale = new Vector3(
                Mathf.Max(0.01f, layer.BoardSize.x),
                Mathf.Max(0.01f, layer.BoardSize.y),
                1f);

            MeshFilter filter = board.AddComponent<MeshFilter>();
            filter.sharedMesh = _quadMesh;

            MeshRenderer renderer = board.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = _previewBoardsVisible ? ShadowCastingMode.On : ShadowCastingMode.ShadowsOnly;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.allowOcclusionWhenDynamic = false;

            Material material = new Material(profile.CutoutMaterial)
            {
                name = $"SceneProjection_{sceneId}_{board.name}"
            };
            material.SetTexture("_MainTex", layer.Mask);
            material.SetFloat("_Cutoff", layer.Cutoff);
            material.SetFloat("_UseAlpha", layer.UseAlpha ? 1f : 0f);
            material.SetFloat("_WhiteIsOpaque", layer.WhiteIsOpaque ? 1f : 0f);
            renderer.sharedMaterial = material;

            _boards.Add(board);
            _boardRenderers.Add(renderer);
            _materials.Add(material);
        }

        private void ApplyBoardPreviewVisibility()
        {
            ShadowCastingMode mode = _previewBoardsVisible ? ShadowCastingMode.On : ShadowCastingMode.ShadowsOnly;
            for (int i = 0; i < _boardRenderers.Count; i++)
            {
                if (_boardRenderers[i] != null)
                {
                    _boardRenderers[i].shadowCastingMode = mode;
                }
            }
        }

        private void EnsureQuadMesh()
        {
            if (_quadMesh != null)
            {
                return;
            }

            _quadMesh = new Mesh
            {
                name = "SceneProjectionCutoutQuad",
                hideFlags = HideFlags.HideAndDontSave
            };
            _quadMesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f)
            };
            _quadMesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            _quadMesh.normals = new[]
            {
                Vector3.forward,
                Vector3.forward,
                Vector3.forward,
                Vector3.forward
            };
            _quadMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            _quadMesh.RecalculateBounds();
        }

        private void Clear()
        {
            for (int i = 0; i < _materials.Count; i++)
            {
                if (_materials[i] != null)
                {
                    if (Application.isPlaying)
                    {
                        Destroy(_materials[i]);
                    }
                    else
                    {
                        DestroyImmediate(_materials[i]);
                    }
                }
            }

            _materials.Clear();
            _boards.Clear();
            _boardRenderers.Clear();

            if (_root != null)
            {
                if (Application.isPlaying)
                {
                    // Destroy 延迟到帧末，先移出渲染，避免切换地点那一帧出现两层投影。
                    _root.SetActive(false);
                    Destroy(_root);
                }
                else
                {
                    DestroyImmediate(_root);
                }

                _root = null;
            }
        }
    }
}
