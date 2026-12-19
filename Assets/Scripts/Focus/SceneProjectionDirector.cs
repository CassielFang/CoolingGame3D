using System.Collections.Generic;
using CoolingGame.Runtime.Presentation;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 在桌面上叠加当前地点的纹理阴影。
    ///
    /// 每层影子直接贴在桌面高度、位于卡牌之下，由 SceneProjectionShadow 做乘法压暗。
    /// 不再生成遮挡物、不创建额外投影灯、也不修改 KeyLight 的 cullingMask，因此
    /// 场景原有光照结构保持不变；影子的深浅、冷暖会跟随 KeyLight 的强度、锥角、
    /// 距离和颜色实时变化。地点由 TableEnvironment.CurrentSceneId 决定。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("FocusTest/Scene Projection Director")]
    public sealed class SceneProjectionDirector : MonoBehaviour
    {
        private const int OverlayLayer = 2;
        private const float SoftnessUvScale = 0.03f;

        [Header("引用（留空会自动查找 KeyLight / TableEnvironment）")]
        [SerializeField] private SceneProjectionProfile profile;
        [SerializeField] private Light keyLight;
        [SerializeField] private TableEnvironment environment;

        [Header("调试")]
        [Tooltip("非空时无视 TableEnvironment，只显示这个地点的投影（供试玩/截图用）")]
        [SerializeField] private string forcedSceneId = "";

        private readonly List<GameObject> _spawned = new List<GameObject>();
        private readonly List<Material> _materials = new List<Material>();
        private GameObject _root;
        private string _activeSceneId;
        private bool _warnedMissingLight;

        public string ActiveSceneId => _activeSceneId;
        public string ForcedSceneId => forcedSceneId;
        public SceneProjectionProfile Profile => profile;
        public Light KeyLight => keyLight;
        public TableEnvironment EnvironmentReference => environment;
        public int ShadowQuadCount => _spawned.Count;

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
            if (keyLight == null)
            {
                return;
            }

            string sceneId = ResolveSceneId();
            if (sceneId != _activeSceneId)
            {
                Rebuild(sceneId);
                return;
            }

            // 主光移动、变色或调强度时，无需重建四边形，直接把新光线参数写给所有阴影层。
            UpdateLightParameters();
        }

        private void OnDestroy()
        {
            Clear();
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
        public void Configure(SceneProjectionProfile newProfile, Light newKeyLight, TableEnvironment newEnvironment)
        {
            profile = newProfile;
            keyLight = newKeyLight;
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
            if (keyLight == null)
            {
                GameObject lightObject = GameObject.Find("KeyLight");
                if (lightObject != null)
                {
                    keyLight = lightObject.GetComponent<Light>();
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

            if (profile == null || profile.ShadowMaterial == null || string.IsNullOrEmpty(sceneId))
            {
                return;
            }

            if (keyLight == null)
            {
                if (!_warnedMissingLight)
                {
                    _warnedMissingLight = true;
                    Debug.LogWarning("[场景投影] 找不到 KeyLight，无法确定阴影的光线响应。", this);
                }

                return;
            }

            SceneProjectionProfile.SceneConfig config = profile.FindScene(sceneId);
            if (config == null || config.Layers == null || config.Layers.Count == 0)
            {
                return;
            }

            _root = new GameObject("Projection_" + sceneId);
            _root.transform.SetParent(transform, false);
            _root.transform.localPosition = Vector3.zero;
            _root.transform.localRotation = Quaternion.identity;
            _root.transform.localScale = Vector3.one;

            for (int i = 0; i < config.Layers.Count; i++)
            {
                SceneProjectionProfile.Layer layer = config.Layers[i];
                if (layer == null || layer.Mask == null || layer.Hidden)
                {
                    continue;
                }

                TryCreateShadowQuad(sceneId, i, layer);
            }

            UpdateLightParameters();
        }

        private void TryCreateShadowQuad(string sceneId, int index, SceneProjectionProfile.Layer layer)
        {
            float receiverY = profile.ReceiverHeight;
            if (receiverY <= 0f)
            {
                return;
            }

            GameObject overlay = GameObject.CreatePrimitive(PrimitiveType.Quad);
            overlay.name = string.IsNullOrEmpty(layer.Label) ? "Layer " + (index + 1) : layer.Label;
            overlay.layer = OverlayLayer; // 内置 Ignore Raycast，不参与卡牌射线检测
            overlay.transform.SetParent(_root.transform, false);
            overlay.transform.position = new Vector3(layer.TablePosition.x, receiverY, layer.TablePosition.y);
            overlay.transform.rotation =
                Quaternion.Euler(0f, layer.RotationDegrees, 0f) * Quaternion.Euler(90f, 0f, 0f);
            overlay.transform.localScale = new Vector3(
                Mathf.Max(0.01f, layer.TableSize.x),
                Mathf.Max(0.01f, layer.TableSize.y),
                1f);

            Collider collider = overlay.GetComponent<Collider>();
            if (collider != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(collider);
                }
                else
                {
                    DestroyImmediate(collider);
                }
            }

            MeshRenderer renderer = overlay.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            renderer.allowOcclusionWhenDynamic = false;

            Material material = new Material(profile.ShadowMaterial)
            {
                name = $"SceneProjection_{sceneId}_{overlay.name}"
            };
            material.SetTexture("_MainTex", layer.Mask);
            material.SetFloat("_Cutoff", layer.Cutoff);
            material.SetFloat("_UseAlpha", layer.UseAlpha ? 1f : 0f);
            material.SetFloat("_WhiteIsOpaque", layer.WhiteIsOpaque ? 1f : 0f);
            material.SetFloat("_Strength", Mathf.Clamp01(profile.ShadowStrength));
            float heightWeight = Mathf.InverseLerp(0.1f, 1.4f, layer.Height);
            float softness = profile.ShadowSoftness * SoftnessUvScale * Mathf.Lerp(0.7f, 1.15f, heightWeight);
            material.SetFloat("_Softness", Mathf.Clamp(softness, 0f, 0.05f));
            material.SetFloat("_LightResponse", Mathf.Max(0f, profile.ShadowLightResponse));
            ApplyLightParameters(material);
            renderer.sharedMaterial = material;

            _spawned.Add(overlay);
            _materials.Add(material);
        }

        private void UpdateLightParameters()
        {
            if (keyLight == null)
            {
                return;
            }

            for (int i = 0; i < _materials.Count; i++)
            {
                ApplyLightParameters(_materials[i]);
            }
        }

        private void ApplyLightParameters(Material material)
        {
            if (material == null || keyLight == null || profile == null)
            {
                return;
            }

            Vector3 position = keyLight.transform.position;
            Vector3 forward = keyLight.transform.forward;
            material.SetVector("_LightPositionWS", new Vector4(position.x, position.y, position.z, 0f));
            material.SetVector("_LightDirectionWS", new Vector4(forward.x, forward.y, forward.z, 0f));
            material.SetColor("_LightColor", keyLight.color);
            material.SetFloat("_LightIntensity", Mathf.Max(0f, keyLight.intensity));
            material.SetFloat("_LightRange", Mathf.Max(0.01f, keyLight.range));
            material.SetFloat("_KeyLightReferenceIntensity", Mathf.Max(0.01f, profile.KeyLightReferenceIntensity));

            if (keyLight.type == LightType.Spot)
            {
                float outerHalfAngle = Mathf.Clamp(keyLight.spotAngle * 0.5f, 0.1f, 89f);
                float innerHalfAngle = Mathf.Clamp(keyLight.innerSpotAngle * 0.5f, 0f, outerHalfAngle);
                material.SetFloat("_LightKind", 0f);
                material.SetFloat("_LightSpotOuterCos", Mathf.Cos(outerHalfAngle * Mathf.Deg2Rad));
                material.SetFloat("_LightSpotInnerCos", Mathf.Cos(innerHalfAngle * Mathf.Deg2Rad));
            }
            else if (keyLight.type == LightType.Directional)
            {
                material.SetFloat("_LightKind", 2f);
            }
            else
            {
                material.SetFloat("_LightKind", 1f);
            }
        }

        private void Clear()
        {
            for (int i = 0; i < _spawned.Count; i++)
            {
                if (_spawned[i] != null)
                {
                    if (Application.isPlaying)
                    {
                        // Destroy 延迟到帧末，先移出渲染，避免切换地点那一帧出现两层影子。
                        _spawned[i].SetActive(false);
                        Destroy(_spawned[i]);
                    }
                    else
                    {
                        DestroyImmediate(_spawned[i]);
                    }
                }
            }

            _spawned.Clear();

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

            if (_root != null)
            {
                if (Application.isPlaying)
                {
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
