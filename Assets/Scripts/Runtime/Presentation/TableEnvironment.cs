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
