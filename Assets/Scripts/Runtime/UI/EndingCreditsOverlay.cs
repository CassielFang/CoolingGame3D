using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 结局滚动字幕：黑屏 + 老电影质感（复用 FilmNoise 的胶片颗粒，以及代码驱动的闪烁与轻微抖动），
    /// 制作人员名单自下而上滚过。播完后停在黑屏并触发 <see cref="Finished"/>，
    /// 由 TableInteraction 负责把右下角退出按钮显示出来。
    /// 结束后的黑屏会继续挡住桌面输入，直到退出游戏。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EndingCreditsOverlay : MonoBehaviour
    {
        private const float ReferenceWidth = 1920f;
        private const float ReferenceHeight = 1080f;
        private const float ContentWidth = 1280f;
        private const int SortingOrder = 400; // 低于 GameControls(500)：字幕播完后退出按钮才能盖在黑屏上
        private const float FadeInSeconds = 1.0f;
        private const float HoldAtStartSeconds = 0.8f;
        private const float HoldAtEndSeconds = 0.6f;
        private const float ScrollBottomGap = 70f;
        private const float ScrollTopGap = 90f;
        private static readonly Color BackdropColor = new Color(0.015f, 0.014f, 0.013f, 1f);
        private static readonly Color TitleColor = new Color(0.95f, 0.90f, 0.78f, 1f);
        private static readonly Color NameColor = new Color(0.94f, 0.90f, 0.80f, 1f);
        private static readonly Color BodyColor = new Color(0.82f, 0.77f, 0.65f, 1f);
        private static readonly Color RoleColor = new Color(0.68f, 0.58f, 0.40f, 1f);

        private CanvasGroup _rootGroup;
        private RectTransform _content;
        private CanvasGroup _contentGroup;
        private float _cursor;
        private float _scrollStartY;
        private float _scrollEndY;
        private float _scrollY;
        private float _scrollSpeed = 78f;
        private float _filmStrength = 1f;
        private float _fadeElapsed;
        private float _holdElapsed;
        private float _finishedHold;
        private bool _scrolling;
        private bool _finished;
        private bool _finishedRaised;
        private float _flickerTimer;
        private float _dipLeft;
        private float _dip;
        private float _slipTimer = 1.5f;
        private float _slipLeft;

        public bool IsPlaying { get; private set; }

        /// <summary>字幕全部滚出屏幕后触发一次；之后黑屏仍保留并继续挡住桌面输入。</summary>
        public event Action Finished;

        public static EndingCreditsOverlay Show(
            TMP_FontAsset font,
            float scrollSpeed,
            float filmStrength,
            Texture2D icon)
        {
            GameObject go = new GameObject("EndingCreditsOverlay");
            EndingCreditsOverlay overlay = go.AddComponent<EndingCreditsOverlay>();
            overlay.Build(font, scrollSpeed, filmStrength, icon);
            return overlay;
        }

        private void Build(TMP_FontAsset font, float scrollSpeed, float filmStrength, Texture2D icon)
        {
            IsPlaying = true;
            _scrollSpeed = Mathf.Max(5f, scrollSpeed);
            _filmStrength = Mathf.Clamp(filmStrength, 0f, 2f);
            TMP_FontAsset resolvedFont = font != null ? font : TMP_Settings.defaultFontAsset;

            Canvas canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;

            CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();

            _rootGroup = gameObject.AddComponent<CanvasGroup>();
            _rootGroup.alpha = 0f;

            // 纯黑底：同时吃掉所有点击，避免字幕播放期间点到底下的桌面
            GameObject backdropGo = new GameObject(
                "Backdrop", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            backdropGo.transform.SetParent(transform, false);
            Image backdrop = backdropGo.GetComponent<Image>();
            backdrop.color = BackdropColor;
            backdrop.raycastTarget = true;
            RectTransform backdropRect = (RectTransform)backdropGo.transform;
            backdropRect.anchorMin = Vector2.zero;
            backdropRect.anchorMax = Vector2.one;
            backdropRect.offsetMin = Vector2.zero;
            backdropRect.offsetMax = Vector2.zero;

            // 字幕视口：裁掉屏幕外的部分
            GameObject viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewportGo.transform.SetParent(transform, false);
            RectTransform viewportRect = (RectTransform)viewportGo.transform;
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = Vector2.zero;

            GameObject contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            _content = (RectTransform)contentGo.transform;
            _content.anchorMin = new Vector2(0.5f, 0.5f);
            _content.anchorMax = new Vector2(0.5f, 0.5f);
            _content.pivot = new Vector2(0.5f, 0f);
            _content.sizeDelta = new Vector2(ContentWidth, 0f);
            _contentGroup = contentGo.AddComponent<CanvasGroup>();

            BuildCreditsContent(resolvedFont, icon);

            _content.sizeDelta = new Vector2(ContentWidth, _cursor);
            _scrollStartY = -ReferenceHeight * 0.5f - _cursor - ScrollBottomGap;
            _scrollEndY = ReferenceHeight * 0.5f + ScrollTopGap;
            _scrollY = _scrollStartY;
            _content.anchoredPosition = new Vector2(0f, _scrollStartY);

            AddFilmEffects();
        }

        private void BuildCreditsContent(TMP_FontAsset font, Texture2D icon)
        {
            _cursor = 0f;

            AddIcon(icon, 200f, 26f);
            AddText(font, "《迷城双探》", 56f, TitleColor, 10f, characterSpacing: 8f);
            AddText(font, "第一案", 30f, RoleColor, 8f, characterSpacing: 22f);
            AddText(font, "暗夜下的杀人魔", 62f, TitleColor, 16f, characterSpacing: 4f);
            AddText(font, "结  束", 34f, BodyColor, 24f, characterSpacing: 18f);
            AddDivider(360f, 6f, 34f);
            AddText(font, "—— 制作人员 / CREDITS ——", 32f, RoleColor, 44f, characterSpacing: 6f);

            AddRole(font, "策  划", "dizzy", "（世界观设定、剧本案情与系统玩法设计）");
            AddRole(font, "程  序", "规心", "（游戏系统开发、交互逻辑与工程整合）");
            AddRole(font, "美  术", "穗岐  闲逛的骷髅  盐鸟", "（主美与场景道具 / 角色立绘与封面 / UI界面设计）");

            AddDivider(260f, 4f, 40f);
            AddText(font, "感谢您的试玩！", 42f, TitleColor, 26f, characterSpacing: 12f);
            AddText(font, "本作为试验性作品，目前仍在持续打磨与完善中，", 28f, BodyColor, 12f);
            AddText(font, "如您在游玩过程中发现任何问题或有任何建议，欢迎随时联系反馈：", 28f, BodyColor, 16f);
            AddText(font, "联系邮箱：1740720237@qq.com（穗岐）", 32f, NameColor, 44f);
            AddText(font, "《迷城双探》开发组 敬上", 34f, BodyColor, 240f, characterSpacing: 6f);
        }

        private void AddRole(TMP_FontAsset font, string role, string name, string description)
        {
            AddText(font, role, 30f, RoleColor, 12f, characterSpacing: 16f);
            AddText(font, name, 40f, NameColor, 8f, characterSpacing: 6f);
            AddText(font, description, 26f, BodyColor, 38f);
        }

        private void AddIcon(Texture2D icon, float size, float gapAfter)
        {
            if (icon == null)
            {
                return;
            }

            GameObject go = new GameObject("GameIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            go.transform.SetParent(_content, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(size, size);
            rect.anchoredPosition = new Vector2(0f, -_cursor);

            RawImage image = go.GetComponent<RawImage>();
            image.texture = icon;
            image.color = new Color(1f, 0.97f, 0.90f, 0.94f);
            image.raycastTarget = false;
            _cursor += size + gapAfter;
        }

        private void AddText(
            TMP_FontAsset font,
            string value,
            float fontSize,
            Color color,
            float gapAfter,
            float characterSpacing = 0f,
            float lineSpacing = 0f)
        {
            GameObject go = new GameObject("Line", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(_content, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);

            TextMeshProUGUI text = go.GetComponent<TextMeshProUGUI>();
            if (font != null)
            {
                text.font = font;
            }

            text.fontSize = fontSize;
            text.color = color;
            text.alignment = TextAlignmentOptions.Top;
            text.raycastTarget = false;
            text.richText = false;
            text.characterSpacing = characterSpacing;
            text.lineSpacing = lineSpacing;
            text.overflowMode = TextOverflowModes.Overflow;
            text.margin = Vector4.zero;
            text.text = value;
            text.ForceMeshUpdate();

            float width = ContentWidth - 60f;
            float height = text.GetPreferredValues(value, width, 0f).y;
            if (height < fontSize * 1.2f)
            {
                height = fontSize * 1.2f;
            }

            rect.sizeDelta = new Vector2(ContentWidth, Mathf.Ceil(height) + 6f);
            rect.anchoredPosition = new Vector2(0f, -_cursor);
            _cursor += rect.sizeDelta.y + gapAfter;
        }

        private void AddDivider(float width, float gapBefore, float gapAfter)
        {
            _cursor += gapBefore;

            GameObject go = new GameObject("Divider", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(_content, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(width, 1.5f);
            rect.anchoredPosition = new Vector2(0f, -_cursor);

            Image image = go.GetComponent<Image>();
            image.color = new Color(0.62f, 0.53f, 0.36f, 0.55f);
            image.raycastTarget = false;
            _cursor += 1.5f + gapAfter;
        }

        private void AddFilmEffects()
        {
            if (_filmStrength <= 0.01f)
            {
                return;
            }

            // 胶片颗粒：复用对白黑幕的 FilmNoise，不额外制作新素材。
            // 闪烁 / 偶尔划一下的停顿 / 轻微画面抖动都是代码驱动，同样不引入新贴图。
            GameObject grainGo = new GameObject("Grain", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            grainGo.transform.SetParent(transform, false);
            RectTransform grainRect = (RectTransform)grainGo.transform;
            grainRect.anchorMin = Vector2.zero;
            grainRect.anchorMax = Vector2.one;
            grainRect.offsetMin = Vector2.zero;
            grainRect.offsetMax = Vector2.zero;
            RawImage grain = grainGo.GetComponent<RawImage>();
            grain.raycastTarget = false;
            grainGo.AddComponent<FilmNoise>();
            grain.color = new Color(1f, 1f, 1f, 0.16f * Mathf.Clamp(_filmStrength, 0f, 2f));
        }

        private void Update()
        {
            if (!IsPlaying)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;

            if (_rootGroup != null)
            {
                if (_fadeElapsed < FadeInSeconds)
                {
                    _fadeElapsed += dt;
                    _rootGroup.alpha = Mathf.Clamp01(_fadeElapsed / FadeInSeconds);
                }
                else
                {
                    _rootGroup.alpha = 1f;
                }
            }

            UpdateFilm(dt);

            if (_finished)
            {
                _finishedHold += dt;
                if (!_finishedRaised && _finishedHold >= HoldAtEndSeconds)
                {
                    _finishedRaised = true;
                    Finished?.Invoke();
                }

                return;
            }

            if (_fadeElapsed < FadeInSeconds || _content == null)
            {
                return;
            }

            if (!_scrolling)
            {
                _holdElapsed += dt;
                if (_holdElapsed >= HoldAtStartSeconds)
                {
                    _scrolling = true;
                }

                return;
            }

            float speed = _scrollSpeed;
            TickFilmSlip(dt, ref speed);
            _scrollY += speed * dt;
            if (_scrollY >= _scrollEndY)
            {
                _scrollY = _scrollEndY;
            }

            float weaveX = (Mathf.PerlinNoise(Time.unscaledTime * 1.7f, 2.1f) - 0.5f) * 1.6f * _filmStrength;
            float weaveY = (Mathf.PerlinNoise(4.7f, Time.unscaledTime * 1.3f) - 0.5f) * 1.1f * _filmStrength;
            _content.anchoredPosition = new Vector2(weaveX, _scrollY + weaveY);

            if (_scrollY >= _scrollEndY)
            {
                _finished = true;
                _finishedHold = 0f;
                _content.gameObject.SetActive(false);
            }
        }

        private void UpdateFilm(float dt)
        {
            if (_filmStrength <= 0.01f)
            {
                return;
            }

            if (_contentGroup != null && _content != null && _content.gameObject.activeSelf)
            {
                float noise = Mathf.PerlinNoise(Time.unscaledTime * 6.5f, 3.3f);
                float alpha = 1f - (1f - noise) * 0.18f * Mathf.Clamp01(_filmStrength);

                _flickerTimer -= dt;
                if (_flickerTimer <= 0f)
                {
                    _flickerTimer = UnityEngine.Random.Range(0.3f, 2.4f);
                    if (UnityEngine.Random.value < 0.4f)
                    {
                        _dip = UnityEngine.Random.Range(0.05f, 0.16f) * Mathf.Clamp01(_filmStrength);
                        _dipLeft = 0.05f;
                    }
                }

                if (_dipLeft > 0f)
                {
                    _dipLeft -= dt;
                    alpha *= 1f - _dip;
                }

                _contentGroup.alpha = Mathf.Clamp01(alpha);
            }
        }

        private void TickFilmSlip(float dt, ref float speed)
        {
            _slipTimer -= dt;
            if (_slipTimer <= 0f)
            {
                _slipTimer = UnityEngine.Random.Range(1.4f, 3.4f);
                if (UnityEngine.Random.value < 0.45f && _filmStrength > 0.01f)
                {
                    _slipLeft = UnityEngine.Random.Range(0.04f, 0.14f);
                }
            }

            if (_slipLeft > 0f)
            {
                _slipLeft -= dt;
                speed *= 0.2f;
            }
        }
    }
}
