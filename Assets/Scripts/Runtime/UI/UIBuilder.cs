using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 用代码搭 UGUI 的小工具。所有尺寸都给默认值，调用方传参覆盖——
    /// 布局参数不做成全局常量，方便以后挪到主题资产里。
    /// </summary>
    public static class UIBuilder
    {
        public static Canvas CreateCanvas(string name, int sortOrder)
        {
            var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortOrder;

            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            EnsureEventSystem();
            return canvas;
        }

        public static void EnsureEventSystem()
        {
            if (Object.FindAnyObjectByType<EventSystem>() != null)
            {
                return;
            }

            var go = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            Object.DontDestroyOnLoad(go);
        }

        /// <summary>铺满父级的透明容器。</summary>
        public static RectTransform Stretch(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return rect;
        }

        /// <summary>按锚点 + 尺寸放一块面板。</summary>
        public static RectTransform Panel(
            Transform parent,
            string name,
            Vector2 anchor,
            Vector2 pivot,
            Vector2 size,
            Vector2 offset,
            Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.sizeDelta = size;
            rect.anchoredPosition = offset;

            var image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = true;
            return rect;
        }

        public static Image Sprite(Transform parent, string name, Sprite sprite, Color color, Vector2 anchor, Vector2 pivot, Vector2 size, Vector2 offset)
        {
            RectTransform rect = Panel(parent, name, anchor, pivot, size, offset, color);
            var image = rect.GetComponent<Image>();
            image.sprite = sprite;
            image.type = Image.Type.Simple;
            // 设成 false：preserveAspect 会按图比例改 rect，九宫格和横幅都会被压扁
            image.preserveAspect = false;
            return image;
        }

        public static TMP_Text Text(
            Transform parent,
            string name,
            string content,
            TMP_FontAsset font,
            float size,
            Color color,
            TextAlignmentOptions align,
            Vector2 anchor,
            Vector2 pivot,
            Vector2 rectSize,
            Vector2 offset,
            bool bold = false)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.sizeDelta = rectSize;
            rect.anchoredPosition = offset;

            var text = go.AddComponent<TextMeshProUGUI>();
            text.text = content;
            text.font = font;
            text.fontSize = size;
            text.color = UiColors.Desaturate(color);
            text.alignment = align;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.Normal;
            if (bold)
            {
                text.fontStyle = FontStyles.Bold;
            }

            // 字直接压在桌面上时靠阴影保证可读，不用底板
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.75f);
            shadow.effectDistance = new Vector2(1.4f, -1.4f);
            shadow.useGraphicAlpha = true;

            return text;
        }

        public static Button Button(
            Transform parent,
            string name,
            string label,
            TMP_FontAsset font,
            float fontSize,
            Color background,
            Vector2 anchor,
            Vector2 pivot,
            Vector2 size,
            Vector2 offset,
            Sprite sprite = null,
            Color? labelColor = null,
            bool bold = false)
        {
            RectTransform rect = Panel(parent, name, anchor, pivot, size, offset, background);
            var image = rect.GetComponent<Image>();
            if (sprite != null)
            {
                image.sprite = sprite;
                image.type = Image.Type.Simple;
                image.preserveAspect = false;
            }

            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;

            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
            colors.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.6f);
            colors.fadeDuration = 0.08f;
            button.colors = colors;

            if (!string.IsNullOrEmpty(label))
            {
                TMP_Text text = Text(
                    rect, "Label", label, font, fontSize, labelColor ?? new Color(0.12f, 0.1f, 0.08f, 1f),
                    TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    size, Vector2.zero, bold);
                text.raycastTarget = false;
            }

            return button;
        }

        /// <summary>竖向排列的容器（用 VerticalLayoutGroup）。</summary>
        public static RectTransform VerticalGroup(
            Transform parent,
            string name,
            RectOffset padding,
            float spacing,
            TextAnchor alignment)
        {
            RectTransform rect = Stretch(parent, name);
            var layout = rect.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = padding;
            layout.spacing = spacing;
            layout.childAlignment = alignment;
            layout.childControlHeight = false;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            return rect;
        }
    }
}
