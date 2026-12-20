using System.Collections;
using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 地点环境：每个地点一套灯光/氛围参数。
    /// 切换时做一次淡入淡出（黑幕 + 胶片颗粒在 UI 层），桌子本体不动。
    ///
    /// 现在没有地点背景素材，所以先用灯光和桌面明暗区分；
    /// 等美术给了 BackgroundArtKey 的背景图，把 background 字段填上即可。
    /// </summary>
    public sealed class TableEnvironment : MonoBehaviour
    {
        [System.Serializable]
        public sealed class PlaceConfig
        {
            [Tooltip("scenes.json 里的场景 ID")]
            public string SceneId = "S00";

            [Tooltip("地点名（切换时短暂显示）")]
            public string DisplayName = "";

            [Tooltip("主光颜色")]
            public Color LightColor = new Color(1f, 1f, 1f, 1f);

            [Tooltip("主光强度倍率")]
            public float LightIntensity = 1f;

            [Tooltip("环境光颜色")]
            public Color AmbientColor = new Color(0.26f, 0.26f, 0.27f, 1f);

            [Tooltip("背景（相机清屏）颜色")]
            public Color BackgroundColor = new Color(0.03f, 0.03f, 0.035f, 1f);

            [Tooltip("桌面木纹色调（乘在桌布材质上）")]
            public Color DeskTint = Color.white;

            [Tooltip("这个地点用的桌面贴图；留空就沿用当前的")]
            public Texture2D DeskTexture;
        }

        [Header("引用")]
        [SerializeField] private Light keyLight;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private Renderer deskRenderer;

        [Header("地点配置")]
        [SerializeField] private PlaceConfig[] places =
        {
            new PlaceConfig { SceneId = "S00", DisplayName = "警局·案件室" },
            new PlaceConfig { SceneId = "S01", DisplayName = "珠宝店" },
            new PlaceConfig { SceneId = "S02", DisplayName = "砖瓦巷" },
            new PlaceConfig { SceneId = "S03", DisplayName = "沙龙" },
            new PlaceConfig { SceneId = "S04", DisplayName = "警局" },
        };

        [Header("过渡")]
        [SerializeField] private float fadeDuration = 0.45f;

        private Material _deskMaterial;
        private PlaceConfig _current;
        private TableConfig _tableConfig;
        private bool _lightingBlendActive;
        private LightingSnapshot _lightingBlendFrom;
        private LightingSnapshot _lightingBlendTo;

        /// <summary>参与切场景动画的灯光/环境快照（主灯 + 环境光 + 背景 + 桌布色调）。</summary>
        private struct LightingSnapshot
        {
            public Color keyColor;
            public float keyIntensity;
            public float keyRange;
            public float shadowStrength;
            public float spotAngle;
            public float innerSpotAngle;
            public Color ambient;
            public Color background;
            public Color deskTint;
        }

        private void Awake()
        {
            if (keyLight == null) keyLight = FindKeyLight();
            if (targetCamera == null) targetCamera = Camera.main;
            if (deskRenderer == null) deskRenderer = FindDeskRenderer();
            _tableConfig = FindAnyObjectByType<TableConfig>(FindObjectsInactive.Include);

            if (deskRenderer != null)
            {
                _deskMaterial = deskRenderer.material;
            }

            _current = Find("S00");
        }

        public void Apply(string sceneId, System.Action onMidpoint = null)
        {
            PlaceConfig next = Find(sceneId);
            if (next == null)
            {
                Debug.LogWarning("[场景] 没有配置：" + sceneId);
                return;
            }

            StartCoroutine(Transition(next, onMidpoint));
        }

        private IEnumerator Transition(PlaceConfig next, System.Action onMidpoint)
        {
            // 交给 UI 层做黑幕：这里只调一次回调，让外面淡出 → 切参数 → 淡入
            onMidpoint?.Invoke();

            yield return new WaitForSeconds(fadeDuration);

            _current = next;
            ApplyImmediate(next);
        }

        public void ApplyImmediate(PlaceConfig config)
        {
            if (config == null)
            {
                return;
            }

            // 主场景以 TableConfig 的分地点灯光为准（编辑器「游戏设置」里按地点枚举调的就是它）。
            // 没有 TableConfig 的场景（如 SceneProjectionLab）继续使用这里的 PlaceConfig。
            bool appliedByConfig = _tableConfig != null && _tableConfig.ApplyPlaceLighting(config.SceneId);
            if (!appliedByConfig)
            {
                if (keyLight != null)
                {
                    keyLight.color = config.LightColor;
                    keyLight.intensity = config.LightIntensity;

                    // LampFlicker 每帧用 baseIntensity 覆盖 intensity，必须同步基准值。
                    LampFlicker flicker = keyLight.GetComponent<LampFlicker>();
                    if (flicker != null)
                    {
                        flicker.SetBaseIntensity(config.LightIntensity);
                    }
                }

                RenderSettings.ambientLight = config.AmbientColor;
            }

            if (targetCamera != null)
            {
                targetCamera.backgroundColor = config.BackgroundColor;
            }

            if (_deskMaterial != null)
            {
                _deskMaterial.SetColor("_BaseColor", config.DeskTint);

                if (config.DeskTexture != null)
                {
                    _deskMaterial.SetTexture("_BaseMap", config.DeskTexture);
                }
            }
        }

        /// <summary>
        /// 切场景动画用：先记下当前灯光/环境与新地点的目标值，动画期间由投影动画逐帧调用
        /// <see cref="ApplyLightingTransition"/> 插值，避免在中点硬切造成光线“中断”。
        /// </summary>
        public void BeginLightingTransition(string sceneId)
        {
            PlaceConfig next = Find(sceneId);
            if (next == null)
            {
                _lightingBlendActive = false;
                return;
            }

            _lightingBlendFrom = CaptureLighting();
            _lightingBlendTo = ResolveLighting(next, _lightingBlendFrom);
            _lightingBlendActive = true;
        }

        /// <summary>按整体进度（0~1）把主灯/环境光/背景色/桌布色调从旧地点平滑过渡到新地点。</summary>
        public void ApplyLightingTransition(float progress)
        {
            if (!_lightingBlendActive)
            {
                return;
            }

            ApplyLighting(LightingLerp(_lightingBlendFrom, _lightingBlendTo, Mathf.Clamp01(progress)));
        }

        /// <summary>切场景动画结束：落到新地点的精确参数（包括桌布贴图）。</summary>
        public void FinishLightingTransition(string sceneId)
        {
            _lightingBlendActive = false;
            ApplyById(sceneId);
        }

        /// <summary>
        /// 切场景动画中点：只切换与灯光无关的内容（当前地点登记 / 桌布贴图），
        /// 灯光本身由 <see cref="ApplyLightingTransition"/> 在整个动画里连续插值。
        /// </summary>
        public void ApplySceneContent(string sceneId)
        {
            PlaceConfig next = Find(sceneId);
            if (next == null)
            {
                Debug.LogWarning("[场景] 没有配置：" + sceneId);
                return;
            }

            _current = next;
            if (_deskMaterial != null && next.DeskTexture != null)
            {
                _deskMaterial.SetTexture("_BaseMap", next.DeskTexture);
            }
        }

        private LightingSnapshot CaptureLighting()
        {
            var snapshot = new LightingSnapshot
            {
                keyColor = Color.white,
                keyIntensity = 1f,
                keyRange = 10f,
                shadowStrength = 1f,
                spotAngle = 30f,
                innerSpotAngle = 20f,
                ambient = RenderSettings.ambientLight,
                background = targetCamera != null ? targetCamera.backgroundColor : Color.black,
                deskTint = Color.white,
            };

            if (keyLight != null)
            {
                snapshot.keyColor = keyLight.color;
                snapshot.keyIntensity = keyLight.intensity;
                snapshot.keyRange = keyLight.range;
                snapshot.shadowStrength = keyLight.shadowStrength;
                snapshot.spotAngle = keyLight.spotAngle;
                snapshot.innerSpotAngle = keyLight.innerSpotAngle;
            }

            if (_deskMaterial != null && _deskMaterial.HasProperty("_BaseColor"))
            {
                snapshot.deskTint = _deskMaterial.GetColor("_BaseColor");
            }

            return snapshot;
        }

        private LightingSnapshot ResolveLighting(PlaceConfig config, LightingSnapshot current)
        {
            LightingSnapshot target = current;

            // 和 ApplyImmediate 的优先级一致：主场景优先用 TableConfig 的分地点灯光。
            if (_tableConfig != null && _tableConfig.TryGetPlaceLight(config.SceneId, out TableConfig.PlaceLightSetting setting))
            {
                target.keyColor = setting.lightColor;
                target.keyIntensity = Mathf.Max(0f, setting.lightIntensity);
                target.keyRange = setting.lightRange;
                target.shadowStrength = setting.shadowStrength;
                target.spotAngle = setting.spotAngle;
                target.innerSpotAngle = setting.innerSpotAngle;
                target.ambient = setting.ambientColor;
            }
            else
            {
                target.keyColor = config.LightColor;
                target.keyIntensity = config.LightIntensity;
                target.ambient = config.AmbientColor;
            }

            target.background = config.BackgroundColor;
            target.deskTint = config.DeskTint;
            return target;
        }

        private static LightingSnapshot LightingLerp(LightingSnapshot from, LightingSnapshot to, float t)
        {
            return new LightingSnapshot
            {
                keyColor = Color.Lerp(from.keyColor, to.keyColor, t),
                keyIntensity = Mathf.Lerp(from.keyIntensity, to.keyIntensity, t),
                keyRange = Mathf.Lerp(from.keyRange, to.keyRange, t),
                shadowStrength = Mathf.Lerp(from.shadowStrength, to.shadowStrength, t),
                spotAngle = Mathf.Lerp(from.spotAngle, to.spotAngle, t),
                innerSpotAngle = Mathf.Lerp(from.innerSpotAngle, to.innerSpotAngle, t),
                ambient = Color.Lerp(from.ambient, to.ambient, t),
                background = Color.Lerp(from.background, to.background, t),
                deskTint = Color.Lerp(from.deskTint, to.deskTint, t),
            };
        }

        private void ApplyLighting(LightingSnapshot snapshot)
        {
            if (keyLight != null)
            {
                keyLight.color = snapshot.keyColor;
                keyLight.range = snapshot.keyRange;
                keyLight.shadowStrength = snapshot.shadowStrength;
                if (keyLight.type == LightType.Spot)
                {
                    keyLight.spotAngle = snapshot.spotAngle;
                    keyLight.innerSpotAngle = snapshot.innerSpotAngle;
                }

                keyLight.intensity = Mathf.Max(0f, snapshot.keyIntensity);

                // LampFlicker 每帧用基准亮度覆盖 intensity，必须同步基准值。
                LampFlicker flicker = keyLight.GetComponent<LampFlicker>();
                if (flicker != null)
                {
                    flicker.SetBaseIntensity(keyLight.intensity);
                }
            }

            RenderSettings.ambientLight = snapshot.ambient;

            if (targetCamera != null)
            {
                targetCamera.backgroundColor = snapshot.background;
            }

            if (_deskMaterial != null && _deskMaterial.HasProperty("_BaseColor"))
            {
                _deskMaterial.SetColor("_BaseColor", snapshot.deskTint);
            }
        }

        public string CurrentSceneId => _current != null ? _current.SceneId : "S00";

        public string CurrentDisplayName => _current != null ? _current.DisplayName : "";

        /// <summary>直接切到某个地点（无过渡）。</summary>
        public void ApplyById(string sceneId)
        {
            PlaceConfig config = Find(sceneId);
            if (config == null)
            {
                return;
            }

            _current = config;
            ApplyImmediate(config);
        }

        private PlaceConfig Find(string sceneId)
        {
            foreach (PlaceConfig place in places)
            {
                if (place.SceneId == sceneId)
                {
                    return place;
                }
            }

            return null;
        }

        private static Light FindKeyLight()
        {
            var go = GameObject.Find("KeyLight");
            return go != null ? go.GetComponent<Light>() : null;
        }

        private static Renderer FindDeskRenderer()
        {
            var desk = GameObject.Find("Desk");
            return desk != null ? desk.GetComponentInChildren<Renderer>() : null;
        }
    }
}
