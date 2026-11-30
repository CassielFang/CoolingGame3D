using System.Collections.Generic;
using CoolingGame.Core;
using TMPro;
using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 没有卡面素材的卡：生成一张"文字卡面"占位，而不是拿卡背糊弄。
    /// 用 TMP 渲染到 RenderTexture 再读成贴图，结果按卡 id 缓存。
    /// </summary>
    public static class CardFaceGenerator
    {
        private const int Width = 256;
        private const int Height = 288;

        private static readonly Dictionary<string, Texture2D> Cache = new Dictionary<string, Texture2D>();

        public static Texture2D Make(CardData card, TMP_FontAsset font)
        {
            if (card == null)
            {
                return null;
            }

            if (Cache.TryGetValue(card.Id, out Texture2D cached) && cached != null)
            {
                return cached;
            }

            var root = new GameObject("CardFaceGen_" + card.Id);
            try
            {
                var camGo = new GameObject("Cam");
                camGo.transform.SetParent(root.transform, false);
                var camera = camGo.AddComponent<Camera>();
                camera.orthographic = true;
                camera.orthographicSize = Height * 0.5f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.88f, 0.84f, 0.75f, 1f);
                camera.cullingMask = ~0;
                camera.transform.position = new Vector3(0f, 0f, -10f);
                camera.enabled = false;

                var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
                canvasGo.transform.SetParent(root.transform, false);
                var canvas = canvasGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.worldCamera = camera;

                var canvasRect = canvasGo.GetComponent<RectTransform>();
                canvasRect.sizeDelta = new Vector2(Width, Height);
                canvasRect.position = Vector3.zero;
                canvasRect.localScale = Vector3.one;

                MakeText(canvasRect, card.DisplayName, font, 34f, new Vector2(0f, 40f), new Color(0.16f, 0.14f, 0.12f));
                MakeText(canvasRect, CategoryLabel(card.Category), font, 22f, new Vector2(0f, -10f), new Color(0.42f, 0.38f, 0.33f));
                MakeText(canvasRect, card.Id, font, 18f, new Vector2(0f, -Height * 0.5f + 26f), new Color(0.5f, 0.46f, 0.4f));

                var rt = new RenderTexture(Width, Height, 16);
                camera.targetTexture = rt;
                camera.Render();

                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = rt;
                var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
                texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                texture.Apply();
                RenderTexture.active = previous;

                camera.targetTexture = null;
                rt.Release();
                Object.Destroy(rt);

                Cache[card.Id] = texture;
                return texture;
            }
            finally
            {
                Object.Destroy(root);
            }
        }

        private static void MakeText(RectTransform parent, string value, TMP_FontAsset font, float size, Vector2 position, Color color)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);

            var rect = go.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(Width - 24f, 60f);
            rect.anchoredPosition = position;

            var text = go.GetComponent<TextMeshProUGUI>();
            text.text = value;
            text.fontSize = size;
            text.color = color;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.raycastTarget = false;

            if (font != null)
            {
                text.font = font;
            }
        }

        private static string CategoryLabel(CardCategory category)
        {
            switch (category)
            {
                case CardCategory.Location:
                    return "地点";
                case CardCategory.Person:
                    return "人物";
                default:
                    return "物品";
            }
        }
    }
}
