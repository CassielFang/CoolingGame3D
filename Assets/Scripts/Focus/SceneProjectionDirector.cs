using System.Collections.Generic;
using CoolingGame.Runtime.Presentation;
using UnityEngine;
using UnityEngine.Rendering;

namespace FocusTest
{
    /// <summary>
    /// 把当前地点的隐藏遮挡物布置在桌面左上角上方，让专用投影灯在桌面上投下场景影子。
    ///
    /// 遮挡物使用 ShadowsOnly：相机永远看不到它们，它们只参与阴影贴图。
    /// 只用主光时，左上角木纹很暗，影子会被环境光淹没；所以配置开启后会在左上角
    /// 加一盏窄聚光专门烘托这块区域，同时把遮挡层从主光中排除，避免出现两套影子。
    /// 地点由 TableEnvironment.CurrentSceneId 决定；切地点后的下一帧自动换影子。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("FocusTest/Scene Projection Director")]
    public sealed class SceneProjectionDirector : MonoBehaviour
    {
        private const int CasterLayer = 2;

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
        private Vector3 _builtLightPosition;
        private Light _builtProjectionLight;
        private bool _hasBuiltLightPosition;
        private bool _warnedMissingLight;
        private Light _cornerLight;
        private int _savedKeyLightCullingMask;
        private bool _keyLightMaskSaved;

        public string ActiveSceneId => _activeSceneId;
        public string ForcedSceneId => forcedSceneId;
        public SceneProjectionProfile Profile => profile;
        public Light KeyLight => keyLight;
        public Light CornerLight => _cornerLight;
        public TableEnvironment EnvironmentReference => environment;
        public int CasterCount => _spawned.Count;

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

            // 投影灯位置变了（比如美术在 Play 中拖灯）时，遮挡物必须重新定位。
            if (_hasBuiltLightPosition && _builtProjectionLight != null
                && (_builtProjectionLight.transform.position - _builtLightPosition).sqrMagnitude > 0.0001f)
            {
                Rebuild(sceneId);
            }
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

            if (profile == null || profile.CasterMaterial == null || string.IsNullOrEmpty(sceneId))
            {
                return;
            }

            if (keyLight == null)
            {
                if (!_warnedMissingLight)
                {
                    _warnedMissingLight = true;
                    Debug.LogWarning("[场景投影] 找不到 KeyLight，无法布置桌面影子。", this);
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

            Light projectionLight = keyLight;
            if (profile.UseCornerLight && config.CornerLightIntensity > 0.001f)
            {
                _cornerLight = CreateCornerLight(config);
                if (_cornerLight != null)
                {
                    projectionLight = _cornerLight;
                    ExcludeCasterLayerFromKeyLight();
                }
            }

            Vector3 lightPosition = projectionLight.transform.position;
            _builtLightPosition = lightPosition;
            _builtProjectionLight = projectionLight;
            _hasBuiltLightPosition = true;

            float receiverY = profile.ReceiverHeight;
            for (int i = 0; i < config.Layers.Count; i++)
            {
                SceneProjectionProfile.Layer layer = config.Layers[i];
                if (layer == null || layer.Mask == null || layer.Hidden)
                {
                    continue;
                }

                if (!TryProjectLayer(sceneId, i, layer, lightPosition, receiverY))
                {
                    Debug.LogWarning(
                        $"[场景投影] {sceneId} / {layer.Label} 的遮挡物高度 {layer.Height:0.00} 无法放到投影灯与桌面之间，已跳过。",
                        this);
                }
            }
        }

        private Light CreateCornerLight(SceneProjectionProfile.SceneConfig config)
        {
            var go = new GameObject("ProjectionCornerLight");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(
                profile.CornerLightTablePosition.x,
                profile.CornerLightHeight,
                profile.CornerLightTablePosition.y);
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

            Light light = go.AddComponent<Light>();
            light.type = LightType.Spot;
            light.color = config.CornerLightColor;
            light.intensity = config.CornerLightIntensity;
            light.range = profile.CornerLightRange;
            light.spotAngle = profile.CornerLightSpotAngle;
            light.innerSpotAngle = profile.CornerLightInnerSpotAngle;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = profile.CornerLightShadowStrength;
            light.shadowBias = 0.02f;
            light.shadowNormalBias = 0.1f;
            light.shadowNearPlane = 0.05f;
            light.renderMode = LightRenderMode.Auto;
            light.cullingMask = ~0;
            return light;
        }

        private void ExcludeCasterLayerFromKeyLight()
        {
            if (keyLight == null)
            {
                return;
            }

            if (!_keyLightMaskSaved)
            {
                _savedKeyLightCullingMask = keyLight.cullingMask;
                _keyLightMaskSaved = true;
            }

            // 主光仍正常照亮桌面和卡牌，但不再渲染左上角隐藏遮挡物，
            // 影子只由 CornerLight 产生，避免同一张贴图出现两套位置不同的影子。
            keyLight.cullingMask = _savedKeyLightCullingMask & ~(1 << CasterLayer);
        }

        private void RestoreKeyLightCullingMask()
        {
            if (!_keyLightMaskSaved)
            {
                return;
            }

            if (keyLight != null)
            {
                keyLight.cullingMask = _savedKeyLightCullingMask;
            }

            _keyLightMaskSaved = false;
        }

        private bool TryProjectLayer(
            string sceneId,
            int index,
            SceneProjectionProfile.Layer layer,
            Vector3 lightPosition,
            float receiverY)
        {
            // 投影灯在桌面下方或遮挡物贴到灯上时，投影关系不成立。
            float casterY = receiverY + Mathf.Max(0.05f, layer.Height);
            float denominator = lightPosition.y - casterY;
            if (lightPosition.y <= receiverY + 0.01f || denominator <= 0.01f)
            {
                return false;
            }

            // 桌面上的目标点 P 经过投影灯中心投影到高度 casterY 的平面上：
            // casterCenter = Light + (P - Light) / magnification。
            float magnification = (lightPosition.y - receiverY) / denominator;
            Vector3 target = new Vector3(layer.TablePosition.x, receiverY, layer.TablePosition.y);
            Vector3 casterCenter = lightPosition + (target - lightPosition) / magnification;
            casterCenter.y = casterY;

            GameObject caster = GameObject.CreatePrimitive(PrimitiveType.Quad);
            caster.name = string.IsNullOrEmpty(layer.Label) ? "Layer " + (index + 1) : layer.Label;
            caster.layer = CasterLayer; // Ignore Raycast，卡牌射线不要点到隐藏遮挡物
            caster.transform.SetParent(_root.transform, false);
            caster.transform.position = casterCenter;
            caster.transform.rotation =
                Quaternion.Euler(0f, layer.RotationDegrees, 0f) * Quaternion.Euler(90f, 0f, 0f);
            caster.transform.localScale = new Vector3(
                layer.TableSize.x / magnification,
                layer.TableSize.y / magnification,
                1f);

            Collider collider = caster.GetComponent<Collider>();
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

            MeshRenderer renderer = caster.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.allowOcclusionWhenDynamic = false;

            Material material = new Material(profile.CasterMaterial)
            {
                name = $"SceneProjection_{sceneId}_{caster.name}"
            };
            material.SetTexture("_MainTex", layer.Mask);
            material.SetFloat("_Cutoff", layer.Cutoff);
            material.SetFloat("_UseAlpha", layer.UseAlpha ? 1f : 0f);
            material.SetFloat("_WhiteIsOpaque", layer.WhiteIsOpaque ? 1f : 0f);
            renderer.sharedMaterial = material;

            _spawned.Add(caster);
            _materials.Add(material);
            return true;
        }

        private void Clear()
        {
            RestoreKeyLightCullingMask();

            if (_cornerLight != null)
            {
                if (Application.isPlaying)
                {
                    _cornerLight.gameObject.SetActive(false);
                    Destroy(_cornerLight.gameObject);
                }
                else
                {
                    DestroyImmediate(_cornerLight.gameObject);
                }

                _cornerLight = null;
            }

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

            _hasBuiltLightPosition = false;
            _builtProjectionLight = null;
        }
    }
}
