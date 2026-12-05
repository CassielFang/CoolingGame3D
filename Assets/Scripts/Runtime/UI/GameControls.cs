using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 屏幕右下角的两个小按钮：退出、重新开始。
    /// 都在代码里生成，不依赖任何 Prefab，免得调试时还要去场景里拖。
    /// </summary>
    public sealed class GameControls : MonoBehaviour
    {
        [SerializeField] private float buttonWidth = 150f;
        [SerializeField] private float buttonHeight = 150f;
        [SerializeField] private float margin = 30f;
        [SerializeField] private float gap = 20f;

        private void Start()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            // 自己建一个高优先级的 Overlay Canvas，保证在笔记本/报纸之上也能点到
            var canvasGo = new GameObject("GameControlsCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            BuildIconButton("UI/ExitIcon", "退出", new Vector2(margin, margin), Quit, canvasGo.transform);
            BuildIconButton("UI/RestartIcon", "重新开始", new Vector2(margin + buttonWidth + gap, margin), Restart, canvasGo.transform);
        }

        private void BuildIconButton(string resourcePath, string label, Vector2 anchoredPosition, UnityEngine.Events.UnityAction onClick, Transform parent)
        {
            var texture = Resources.Load<Texture2D>(resourcePath);
            if (texture == null)
            {
                BuildButton(label, anchoredPosition, onClick, parent);
                return;
            }

            var go = new GameObject("GameControl_" + label, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.sizeDelta = new Vector2(buttonWidth, buttonHeight);
            rect.anchoredPosition = new Vector2(-anchoredPosition.x, anchoredPosition.y);

            var image = go.GetComponent<Image>();
            image.sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            image.color = Color.white;
            image.preserveAspect = true;

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(onClick);
        }

        private void BuildButton(string label, Vector2 anchoredPosition, UnityEngine.Events.UnityAction onClick, Transform parent)
        {
            var go = new GameObject("GameControl_" + label, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.sizeDelta = new Vector2(buttonWidth, buttonHeight);
            rect.anchoredPosition = new Vector2(-anchoredPosition.x, anchoredPosition.y);

            var image = go.GetComponent<Image>();
            image.color = new Color(0.12f, 0.11f, 0.10f, 0.82f);
            image.raycastTarget = true;

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(onClick);

            var textGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            textGo.transform.SetParent(go.transform, false);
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
            text.color = new Color(0.86f, 0.82f, 0.74f, 1f);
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
