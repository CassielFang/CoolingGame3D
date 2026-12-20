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
    public sealed class SceneProjectionDirector : MonoBehaviour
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

            _root = new GameObject("Projection_" + sceneId);
            _root.transform.SetParent(transform, false);
            _root.transform.localPosition = Vector3.zero;
            _root.transform.localRotation = Quaternion.identity;
            _root.transform.localScale = Vector3.one;

            if (config.Layers == null)
            {
                return;
            }

            for (int i = 0; i < config.Layers.Count; i++)
            {
                SceneProjectionProfile.Layer layer = config.Layers[i];
                if (layer == null || layer.Mask == null || layer.Hidden)
                {
                    continue;
                }

                TryCreateBoard(sceneId, i, layer);
            }
        }

        private void ApplyLightConfig(SceneProjectionProfile.SceneConfig config)
        {
            _activeLightKind = config.LightKind;
            projectionLight.type = ToUnityLightType(config.LightKind);
            projectionLight.shadows = LightShadows.Soft;
            projectionLight.color = config.LightColor;
            projectionLight.intensity = Mathf.Max(0f, config.LightIntensity);
            projectionLight.range = Mathf.Max(1f, config.LightRange);
            projectionLight.spotAngle = Mathf.Clamp(config.SpotAngle, 5f, 179f);
            projectionLight.innerSpotAngle = Mathf.Clamp(config.InnerSpotAngle, 1f, projectionLight.spotAngle - 1f);
            projectionLight.shadowStrength = Mathf.Clamp01(config.ShadowStrength);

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

            Vector3 lightPosition = config.LightPosition;
            Vector3 direction = config.LightTarget - lightPosition;
            Vector3 forward = direction.sqrMagnitude < 0.000001f ? Vector3.down : direction.normalized;

            projectionLight.transform.position = lightPosition;
            if (Mathf.Abs(forward.y) > 0.9995f)
            {
                projectionLight.transform.rotation = Quaternion.LookRotation(forward, Vector3.forward);
            }
            else
            {
                projectionLight.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
            }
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

        private void TryCreateBoard(string sceneId, int index, SceneProjectionProfile.Layer layer)
        {
            EnsureQuadMesh();

            GameObject board = new GameObject(string.IsNullOrEmpty(layer.Label) ? "Layer " + (index + 1) : layer.Label);
            board.layer = BoardLayer;
            board.transform.SetParent(_root.transform, false);
            board.transform.position = layer.BoardPosition;

            // 板子保持竖直并正对来光方向；遮罩在光路中的投影形状最接近原图。
            // 平行光的射线互相平行，所有板子都朝同一个来光方向；点/聚光灯则各自朝向光源位置。
            Vector3 toLight = _activeLightKind == SceneProjectionProfile.ProjectionLightKind.Directional
                ? -projectionLight.transform.forward
                : projectionLight.transform.position - layer.BoardPosition;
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
