using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 启动主菜单：封面 +「点击进入」+ 退出/重开。
    /// 全部运行时生成，不依赖 Prefab，避免和主策的 UI 预制体互相覆盖。
    /// </summary>
    public sealed class MainMenuPanel : MonoBehaviour
    {
        [Tooltip("封面图（留空则从 Resources/UI/MenuBackground 读）")]
        [SerializeField] private Sprite background;

        private GameObject _canvasRoot;
        private bool _entered;

        private void Start()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            Build();
            SetGameVisible(false);
        }

        private void Build()
        {
            var canvasGo = new GameObject("MainMenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // 封面背景（铺满）
            var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(canvasGo.transform, false);
            var bgRect = bg.GetComponent<RectTransform>();
            bgRect.anchorMin = Vector2.zero;
            bgRect.anchorMax = Vector2.one;
            bgRect.offsetMin = Vector2.zero;
            bgRect.offsetMax = Vector2.zero;
            var bgImage = bg.GetComponent<Image>();
            bgImage.sprite = background != null ? background : LoadBackground();
            bgImage.color = new Color(0.82f, 0.82f, 0.82f, 1f);
            bgImage.preserveAspect = false;
            bgImage.raycastTarget = false;

            // 暗角压暗，方便读字
            var dim = new GameObject("Dim", typeof(RectTransform), typeof(Image));
            dim.transform.SetParent(canvasGo.transform, false);
            var dimRect = dim.GetComponent<RectTransform>();
            dimRect.anchorMin = Vector2.zero;
            dimRect.anchorMax = Vector2.one;
            dimRect.offsetMin = Vector2.zero;
            dimRect.offsetMax = Vector2.zero;
            var dimImage = dim.GetComponent<Image>();
            dimImage.color = new Color(0.02f, 0.02f, 0.03f, 0.45f);
            dimImage.raycastTarget = false;

            // 标题
            MakeText(canvasGo.transform, "迷 城 双 探", 96f, new Vector2(0f, 220f), new Color(0.93f, 0.90f, 0.82f, 1f));
            MakeText(canvasGo.transform, "THE TWIN DETECTIVES", 28f, new Vector2(0f, 140f), new Color(0.72f, 0.68f, 0.6f, 1f));

            // 点击进入
            Button enterButton = MakeButton(canvasGo.transform, "进 入 游 戏", new Vector2(0f, -40f), new Vector2(360f, 88f), EnterGame);

            // 右下角两个小按钮（用美术的图标素材）
            MakeIconButton(canvasGo.transform, "UI/ExitIcon", "退出", new Vector2(-30f, 30f), new Vector2(150f, 150f), Quit);
            MakeIconButton(canvasGo.transform, "UI/RestartIcon", "重开", new Vector2(-200f, 30f), new Vector2(150f, 150f), Restart);

            _canvasRoot = canvasGo;
        }

        private static Sprite LoadBackground()
        {
            var texture = Resources.Load<Texture2D>("UI/MenuBackground");
            if (texture == null)
            {
                return null;
            }

            return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
        }

        private void MakeText(Transform parent, string content, float size, Vector2 position, Color color)
        {
            var go = new GameObject("Text_" + content, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(900f, 140f);
            rect.anchoredPosition = position;

            var text = go.GetComponent<Text>();
            text.text = content;
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = (int)size;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = color;
            text.raycastTarget = false;

            var outline = go.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.6f);
            outline.effectDistance = new Vector2(2f, -2f);
        }

        private Button MakeButton(Transform parent, string label, Vector2 position, Vector2 size, UnityEngine.Events.UnityAction onClick, bool bottomRight = false)
        {
            var go = new GameObject("Button_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            var rect = go.GetComponent<RectTransform>();
            if (bottomRight)
            {
                rect.anchorMin = new Vector2(1f, 0f);
                rect.anchorMax = new Vector2(1f, 0f);
                rect.pivot = new Vector2(1f, 0f);
            }
            else
            {
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
            }

            rect.sizeDelta = size;
            rect.anchoredPosition = position;

            var image = go.GetComponent<Image>();
            image.color = new Color(0.1f, 0.09f, 0.08f, 0.86f);

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(onClick);

            var labelGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
            labelGo.transform.SetParent(go.transform, false);
            var labelRect = labelGo.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = Vector2.zero;
            labelRect.offsetMax = Vector2.zero;

            var text = labelGo.GetComponent<Text>();
            text.text = label;
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = bottomRight ? 24 : 40;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = new Color(0.9f, 0.86f, 0.76f, 1f);
            text.raycastTarget = false;

            return button;
        }

        private void MakeIconButton(Transform parent, string resourcePath, string label, Vector2 position, Vector2 size, UnityEngine.Events.UnityAction onClick)
        {
            var texture = Resources.Load<Texture2D>(resourcePath);
            if (texture == null)
            {
                MakeButton(parent, label, position, size * 0.5f, onClick, true);
                return;
            }

            var go = new GameObject("Button_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.sizeDelta = size;
            rect.anchoredPosition = position;

            var image = go.GetComponent<Image>();
            image.sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            image.color = Color.white;
            image.preserveAspect = true;

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(onClick);
        }

        private void EnterGame()
        {
            if (_entered)
            {
                return;
            }

            _entered = true;
            if (_canvasRoot != null)
            {
                Destroy(_canvasRoot);
            }

            SetGameVisible(true);
        }

        private void SetGameVisible(bool visible)
        {
            // 桌面上的卡牌/物件在菜单期间隐藏，进入后再显示
            var table = FindAnyObjectByType<CoolingGame.Runtime.Presentation.TableInteraction>();
            if (table == null)
            {
                return;
            }

            var cardRoot = GameObject.Find("Cards");
            if (cardRoot != null)
            {
                cardRoot.SetActive(visible);
            }

            var desk = GameObject.Find("Desk");
            if (desk != null)
            {
                desk.SetActive(visible);
            }
        }

        private void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void Restart()
        {
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }
    }
}
