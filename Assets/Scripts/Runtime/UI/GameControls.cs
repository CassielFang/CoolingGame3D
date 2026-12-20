using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 屏幕右下角的两个小按钮：退出、重新开始。
    /// 都在代码里生成，不依赖任何 Prefab，免得调试时还要去场景里拖。
    ///
    /// 尺寸 / 边距 / 间距不在这里存：统一由场景里的 TableConfig 推过来
    /// （见 ApplyLayout），这样在 Inspector 里改完立刻就能看到按钮变化，
    /// 不用改脚本、也不用重进 Play。
    /// </summary>
    public sealed class GameControls : MonoBehaviour
    {
        private const float DefaultButtonWidth = 120f;
        private const float DefaultButtonHeight = 120f;
        private const float DefaultMargin = 24f;
        private const float DefaultGap = 16f;

        private float buttonWidth = DefaultButtonWidth;
        private float buttonHeight = DefaultButtonHeight;
        private float buttonMargin = DefaultMargin;
        private float buttonGap = DefaultGap;

        private RectTransform exitButton;
        private RectTransform restartButton;
        private GameObject _canvasRoot;
        private bool _suppressed;

        /// <summary>
        /// 封面期间由 MainMenuPanel 调用：整块按钮层隐藏，进入游戏后再显示。
        /// 也防止封面挡住视线时，右下角那块区域还能点到「退出 / 重新开始」。
        /// </summary>
        public void SetVisible(bool visible)
        {
            _suppressed = !visible;
            if (_canvasRoot != null)
            {
                _canvasRoot.SetActive(visible);
            }
        }

        private void Start()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            // 自己建一个高优先级的 Overlay Canvas，保证在笔记本/报纸之上也能点到
            var canvasGo = new GameObject("GameControlsCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvasRoot = canvasGo;
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            exitButton = BuildButton("UI/ExitIcon", "退出", Quit, canvasGo.transform);
            restartButton = BuildButton("UI/RestartIcon", "重新开始", Restart, canvasGo.transform);
            LayoutButtons();

            // MainMenuPanel 可能比本组件先 Start：那时就已经请求隐藏了
            if (_suppressed)
            {
                canvasGo.SetActive(false);
            }
        }

        /// <summary>
        /// 由 TableConfig 调用（Awake 一次，之后 Inspector 每次改动再调一次）：
        /// 改尺寸/边距/间距，已建好的按钮立刻重排。
        /// </summary>
        public void ApplyLayout(float width, float height, float margin, float gap)
        {
            buttonWidth = Mathf.Max(1f, width);
            buttonHeight = Mathf.Max(1f, height);
            buttonMargin = Mathf.Max(0f, margin);
            buttonGap = Mathf.Max(0f, gap);
            LayoutButtons();
        }

        /// <summary>把当前尺寸/边距/间距套到两个按钮上。按钮还没建好（编辑模式）时什么也不做。</summary>
        private void LayoutButtons()
        {
            if (exitButton == null || restartButton == null)
            {
                return;
            }

            var size = new Vector2(buttonWidth, buttonHeight);
            exitButton.sizeDelta = size;
            restartButton.sizeDelta = size;

            // 锚点/轴心都挂在屏幕右下角：第一个按钮只吃边距，
            // 第二个再往左让出一个按钮宽 + 间距。
            exitButton.anchoredPosition = new Vector2(-buttonMargin, buttonMargin);
            restartButton.anchoredPosition = new Vector2(-(buttonMargin + buttonWidth + buttonGap), buttonMargin);
        }

        private RectTransform BuildButton(string resourcePath, string label, UnityEngine.Events.UnityAction onClick, Transform parent)
        {
            var go = new GameObject("GameControl_" + label, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);

            var image = go.GetComponent<Image>();
            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(onClick);

            // 有图标就用图标（保持比例），没有图标就退回到深色底板 + 文字
            var texture = string.IsNullOrEmpty(resourcePath) ? null : Resources.Load<Texture2D>(resourcePath);
            if (texture != null)
            {
                image.sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
                image.color = Color.white;
                image.preserveAspect = true;
            }
            else
            {
                image.color = new Color(0.12f, 0.11f, 0.10f, 0.82f);
                image.raycastTarget = true;
                button.transition = Selectable.Transition.None;
                AddLabel(go.transform, label);
            }

            return rect;
        }

        private static void AddLabel(Transform parent, string label)
        {
            var textGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            textGo.transform.SetParent(parent, false);

            var textRect = textGo.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            var text = textGo.GetComponent<Text>();
            text.text = label;
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 20;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = UiColors.Desaturate(new Color(0.86f, 0.82f, 0.74f, 1f));
            text.raycastTarget = false;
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
            // 重新加载当前场景，等于重新开一局
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }
    }
}
