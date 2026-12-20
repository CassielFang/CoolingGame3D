using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 单帧 CG 的通用简单演出：黑底淡入，图片从屏幕下方升上来；
    /// 点击/空格/回车后图片滑下去，黑底淡出并销毁。覆盖在所有界面之上。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SimpleCgOverlay : MonoBehaviour
    {
        private const float SlideUpSeconds = 0.7f;
        private const float SlideDownSeconds = 0.45f;
        private const float FadeSeconds = 0.2f;
        private const float ReferenceWidth = 1920f;
        private const float ReferenceHeight = 1080f;
        private const int SortingOrder = 32000;

        private enum Phase
        {
            Raising,
            WaitingForClick,
            Lowering,
            Finished,
        }

        private Phase _phase;
        private float _elapsed;
        private RectTransform _imageRect;
        private Image _backdrop;

        public bool IsPlaying { get; private set; }

        /// <summary>演出完全结束（黑底已淡出）时触发一次。</summary>
        public event Action Finished;

        /// <summary>
        /// 从 Resources 加载一张 CG 并立即开始演出。加载失败返回 null，不创建任何界面。
        /// </summary>
        public static SimpleCgOverlay Show(string resourcePath)
        {
            Texture2D texture = Resources.Load<Texture2D>(resourcePath);
            if (texture == null)
            {
                Debug.LogWarning("[CG] 找不到 CG 图片：" + resourcePath);
                return null;
            }

            GameObject go = new GameObject("SimpleCgOverlay");
            SimpleCgOverlay overlay = go.AddComponent<SimpleCgOverlay>();
            overlay.Build(texture);
            return overlay;
        }

        private void Build(Texture2D texture)
        {
            IsPlaying = true;
            _phase = Phase.Raising;
            _elapsed = 0f;

            Canvas canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;

            CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();

            GameObject backdropGo = new GameObject(
                "Backdrop", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            backdropGo.transform.SetParent(transform, false);
            _backdrop = backdropGo.GetComponent<Image>();
            _backdrop.color = new Color(0f, 0f, 0f, 0f);
            _backdrop.raycastTarget = true;
            RectTransform backdropRect = backdropGo.GetComponent<RectTransform>();
            backdropRect.anchorMin = Vector2.zero;
            backdropRect.anchorMax = Vector2.one;
            backdropRect.offsetMin = Vector2.zero;
            backdropRect.offsetMax = Vector2.zero;

            GameObject imageGo = new GameObject(
                "CG", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            imageGo.transform.SetParent(transform, false);
            _imageRect = imageGo.GetComponent<RectTransform>();
            _imageRect.anchorMin = new Vector2(0.5f, 0.5f);
            _imageRect.anchorMax = new Vector2(0.5f, 0.5f);
            _imageRect.pivot = new Vector2(0.5f, 0.5f);
            _imageRect.sizeDelta = new Vector2(ReferenceWidth, ReferenceHeight);
            _imageRect.anchoredPosition = new Vector2(0f, -ReferenceHeight);

            RawImage image = imageGo.GetComponent<RawImage>();
            image.texture = texture;
            image.color = Color.white;
            image.raycastTarget = false;
        }

        private void Update()
        {
            if (!IsPlaying)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;

            switch (_phase)
            {
                case Phase.Raising:
                {
                    _elapsed += dt;
                    float k = Mathf.Clamp01(_elapsed / SlideUpSeconds);
                    float eased = 1f - Mathf.Pow(1f - k, 3f);
                    _imageRect.anchoredPosition = new Vector2(
                        0f, Mathf.LerpUnclamped(-ReferenceHeight, 0f, eased));
                    _backdrop.color = new Color(0f, 0f, 0f, Mathf.Clamp01(_elapsed / FadeSeconds));
                    if (k >= 1f)
                    {
                        _elapsed = 0f;
                        _phase = Phase.WaitingForClick;
                    }

                    break;
                }

                case Phase.WaitingForClick:
                {
                    if (ContinuePressed())
                    {
                        _elapsed = 0f;
                        _phase = Phase.Lowering;
                    }

                    break;
                }

                case Phase.Lowering:
                {
                    _elapsed += dt;
                    float k = Mathf.Clamp01(_elapsed / SlideDownSeconds);
                    float eased = k * k;
                    _imageRect.anchoredPosition = new Vector2(
                        0f, Mathf.LerpUnclamped(0f, -ReferenceHeight, eased));

                    float fadeStart = SlideDownSeconds - FadeSeconds;
                    float alpha = _elapsed <= fadeStart
                        ? 1f
                        : 1f - Mathf.Clamp01((_elapsed - fadeStart) / FadeSeconds);
                    _backdrop.color = new Color(0f, 0f, 0f, alpha);
                    if (k >= 1f)
                    {
                        Finish();
                    }

                    break;
                }
            }
        }

        private static bool ContinuePressed()
        {
            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                return true;
            }

            Keyboard keyboard = Keyboard.current;
            return keyboard != null
                && (keyboard.spaceKey.wasPressedThisFrame
                    || keyboard.enterKey.wasPressedThisFrame
                    || keyboard.numpadEnterKey.wasPressedThisFrame);
        }

        private void Finish()
        {
            _phase = Phase.Finished;
            IsPlaying = false;
            Action finished = Finished;
            Finished = null;
            finished?.Invoke();
            Destroy(gameObject);
        }
    }
}
