using System.Collections;
using System.Collections.Generic;
using CoolingGame.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 合成结算时，新线索条目从卡牌位置飞到笔记本位置。
    /// 放在独立的顶层 Canvas 上，笔记本关着也能播放。
    /// </summary>
    public sealed class ClueFlightEffect : MonoBehaviour
    {
        private Sprite _sprite;
        private TMP_FontAsset _font;
        private Color _textColor = Color.white;
        private Canvas _canvas;

        public void Configure(Sprite sprite, TMP_FontAsset font, Color textColor)
        {
            _sprite = sprite;
            _font = font;
            _textColor = textColor;
        }

        public void Play(IReadOnlyList<ClueEntry> clues, Vector2 fromScreen, Vector2 toScreen)
        {
            if (!Application.isPlaying || clues == null || clues.Count == 0)
            {
                return;
            }

            EnsureCanvas();
            RectTransform canvasRect = (RectTransform)_canvas.transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, fromScreen, null, out Vector2 fromLocal);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, toScreen, null, out Vector2 toLocal);

            for (int i = 0; i < clues.Count; i++)
            {
                if (clues[i] == null)
                {
                    continue;
                }

                GameObject go = CreateBar(clues[i], canvasRect, fromLocal);
                StartCoroutine(Fly(go, fromLocal, toLocal + new Vector2(i * 8f, -i * 8f), i));
            }
        }

        private void EnsureCanvas()
        {
            if (_canvas != null)
            {
                return;
            }

            var go = new GameObject("ClueFlightOverlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            go.transform.SetParent(transform.parent, false);
            _canvas = go.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 200;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
        }

        private GameObject CreateBar(ClueEntry entry, RectTransform parent, Vector2 position)
        {
            var go = new GameObject("Flight_" + entry.Id, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(300f, 56f);
            rect.anchoredPosition = position;

            var image = go.GetComponent<Image>();
            image.sprite = _sprite;
            image.type = _sprite != null && _sprite.border.sqrMagnitude > 0f
                ? Image.Type.Sliced
                : Image.Type.Simple;
            image.preserveAspect = false;
            image.color = Color.white;
            image.raycastTarget = false;

            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.4f);
            shadow.effectDistance = new Vector2(2f, -3f);
            shadow.useGraphicAlpha = true;

            var textGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var textRect = (RectTransform)textGo.transform;
            textRect.SetParent(rect, false);
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(24f, 4f);
            textRect.offsetMax = new Vector2(-8f, -4f);
            var text = textGo.GetComponent<TextMeshProUGUI>();
            text.font = _font;
            text.fontSize = 16f;
            text.color = UiColors.Desaturate(_textColor);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.enableAutoSizing = true;
            text.fontSizeMin = 10f;
            text.fontSizeMax = 16f;
            text.text = entry.Text;
            text.raycastTarget = false;

            var group = go.GetComponent<CanvasGroup>();
            group.alpha = 0f;
            group.blocksRaycasts = false;
            group.interactable = false;
            return go;
        }

        private IEnumerator Fly(GameObject go, Vector2 from, Vector2 to, int index)
        {
            var rect = (RectTransform)go.transform;
            var group = go.GetComponent<CanvasGroup>();

            float delay = index * 0.13f;
            while (delay > 0f)
            {
                delay -= Time.unscaledDeltaTime;
                yield return null;
            }

            if (go == null)
            {
                yield break;
            }

            float duration = 0.85f;
            float t = 0f;
            Vector2 control = (from + to) * 0.5f + new Vector2(0f, 160f + index * 30f);
            float startRotation = -6f + index * 3f;

            while (t < duration)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.Clamp01(t / duration);
                float eased = k * k * (3f - 2f * k);
                Vector2 a = Vector2.LerpUnclamped(from, control, eased);
                Vector2 b = Vector2.LerpUnclamped(control, to, eased);
                rect.anchoredPosition = Vector2.LerpUnclamped(a, b, eased);
                float scale = Mathf.Lerp(0.86f, 1f, Mathf.Clamp01(k / 0.25f));
                scale *= Mathf.Lerp(1f, 0.58f, Mathf.Clamp01((k - 0.72f) / 0.28f));
                rect.localScale = new Vector3(scale, scale, 1f);
                rect.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(startRotation, 3f, eased));
                group.alpha = k < 0.88f ? 1f : Mathf.Clamp01((1f - k) / 0.12f);
                yield return null;
            }

            if (go != null)
            {
                Destroy(go);
            }
        }
    }
}
