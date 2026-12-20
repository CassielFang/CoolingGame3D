using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 结局滚动字幕：静态黑屏背景（复用对白黑屏的 chapterBackground）+ 代码驱动的轻微闪烁与抖动，
    /// 制作人员名单自下而上滚过。播完后停在背景上并触发 <see cref="Finished"/>，
    /// 由 TableInteraction 负责把右下角退出按钮显示出来。
    /// 结束后的画面会继续挡住桌面输入，直到退出游戏。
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
        // 黑白调（不再偏黄）；只有两处关键字用血红。
        private static readonly Color TitleColor = new Color(0.93f, 0.93f, 0.91f, 1f);
        private static readonly Color NameColor = new Color(0.88f, 0.88f, 0.86f, 1f);
        private static readonly Color BodyColor = new Color(0.70f, 0.70f, 0.68f, 1f);
        private static readonly Color RoleColor = new Color(0.52f, 0.52f, 0.50f, 1f);
        private static readonly Color BloodRedColor = new Color(0.75f, 0.09f, 0.10f, 1f);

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
            Texture2D icon,
            Sprite background,
            Texture2D[] decorTextures)
        {
            GameObject go = new GameObject("EndingCreditsOverlay");
            EndingCreditsOverlay overlay = go.AddComponent<EndingCreditsOverlay>();
            overlay.Build(font, scrollSpeed, filmStrength, icon, background, decorTextures);
            return overlay;
        }

        private void Build(
            TMP_FontAsset font,
            float scrollSpeed,
            float filmStrength,
            Texture2D icon,
            Sprite background,
            Texture2D[] decorTextures)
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

            // 背景：复用对白黑屏的章首背景；没有配图时才退回深色纯底。
            // 背景图同时吃掉所有点击，避免字幕播放期间点到底下的桌面。
            GameObject backdropGo = new GameObject(
                "Backdrop", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            backdropGo.transform.SetParent(transform, false);
            Image backdrop = backdropGo.GetComponent<Image>();
            if (background != null)
            {
                backdrop.sprite = background;
                backdrop.color = new Color(0.95f, 0.95f, 0.95f, 1f);
                backdrop.type = Image.Type.Simple;
                backdrop.preserveAspect = false;
            }
            else
            {
                backdrop.color = BackdropColor;
            }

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
            AddSideDecorations(decorTextures);

            _content.sizeDelta = new Vector2(ContentWidth, _cursor);
            _scrollStartY = -ReferenceHeight * 0.5f - _cursor - ScrollBottomGap;
            _scrollEndY = ReferenceHeight * 0.5f + ScrollTopGap;
            _scrollY = _scrollStartY;
            _content.anchoredPosition = new Vector2(0f, _scrollStartY);
        }

        private void BuildCreditsContent(TMP_FontAsset font, Texture2D icon)
        {
            _cursor = 0f;
            string bloodRed = "<color=#" + ColorUtility.ToHtmlStringRGB(BloodRedColor) + ">";

            AddIcon(icon, 200f, 26f);
            AddText(font, "《迷城双探》", 56f, TitleColor, 10f, characterSpacing: 8f);
            AddText(font, "第一案", 30f, RoleColor, 8f, characterSpacing: 22f);
            AddText(font, "暗夜下的" + bloodRed + "杀人魔</color>", 62f, TitleColor, 16f,
                characterSpacing: 4f, richText: true);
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
            // 落款和正文拉开距离，字号也放大一些，作为整张名单的收束。
            AddSpacing(54f);
            AddText(font, "正在" + bloodRed + "冷却</color>工作室 敬上", 48f, TitleColor, 240f,
                characterSpacing: 8f, richText: true);
        }

        private void AddSpacing(float height)
        {
            if (height > 0f)
            {
                _cursor += height;
            }
        }

        /// <summary>
        /// 滚动字幕左右两侧散落的游戏元素：胶片卡背、车票、裁布刀、信、文件夹。
        /// 每个元素的左右、纵向位置、离正文的距离、大小、角度都单独配置，
        /// 不按等距/左右交替排布，随字幕一起滚动。
        /// decorTextures 顺序：0 胶片卡背、1 车票、2 裁布刀、3 信、4 文件夹。
        /// </summary>
        private void AddSideDecorations(Texture2D[] decorTextures)
        {
            if (_content == null || decorTextures == null)
            {
                return;
            }

            Texture2D filmBack = decorTextures.Length > 0 ? decorTextures[0] : null;
            Texture2D ticket = decorTextures.Length > 1 ? decorTextures[1] : null;
            Texture2D cutter = decorTextures.Length > 2 ? decorTextures[2] : null;
            Texture2D letter = decorTextures.Length > 3 ? decorTextures[3] : null;
            Texture2D folder = decorTextures.Length > 4 ? decorTextures[4] : null;

            // side：-1 左 / +1 右；YFraction：占字幕内容高度的比例；Gap：离正文条外缘的距离；
            // Width：显示宽度（高度按贴图比例）；Alpha / Rotation：透明度与倾斜角度。
            Decor[] items =
            {
                new Decor(filmBack, -1f, 0.05f, 104f, 150f, 0.50f, -7f),
                new Decor(ticket, 1f, 0.20f, 138f, 252f, 0.52f, 5f),
                new Decor(cutter, 1f, 0.43f, 92f, 108f, 0.46f, 12f),
                new Decor(letter, -1f, 0.63f, 160f, 116f, 0.50f, -11f),
                new Decor(folder, -1f, 0.91f, 70f, 150f, 0.44f, 6f),
            };

            float lastY = Mathf.Max(240f, _cursor - 160f);
            for (int i = 0; i < items.Length; i++)
            {
                Decor item = items[i];
                if (item.Texture == null || item.Texture.width <= 0)
                {
                    continue;
                }

                float centerY = Mathf.Lerp(140f, lastY, Mathf.Clamp01(item.YFraction));
                AddSideDecoration(item, centerY);
            }
        }

        private void AddSideDecoration(Decor item, float centerY)
        {
            GameObject go = new GameObject(
                "SideElement", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            go.transform.SetParent(_content, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);

            float height = item.Width * (float)item.Texture.height / item.Texture.width;
            rect.sizeDelta = new Vector2(item.Width, height);
            // 放在字幕正文条（ContentWidth）的左右外侧，避免压到文字，同时仍在 1920 视口内。
            rect.anchoredPosition = new Vector2(item.Side * (ContentWidth * 0.5f + item.Gap), -centerY);
            rect.localRotation = Quaternion.Euler(0f, 0f, item.Rotation);

            RawImage image = go.GetComponent<RawImage>();
            image.texture = item.Texture;
            image.color = new Color(0.90f, 0.90f, 0.88f, item.Alpha);
            image.raycastTarget = false;
        }

        private readonly struct Decor
        {
            public Decor(
                Texture2D texture, float side, float yFraction, float gap, float width, float alpha, float rotation)
            {
                Texture = texture;
                Side = side;
                YFraction = yFraction;
                Gap = gap;
                Width = width;
                Alpha = alpha;
                Rotation = rotation;
            }

            public Texture2D Texture { get; }
            public float Side { get; }
            public float YFraction { get; }
            public float Gap { get; }
            public float Width { get; }
            public float Alpha { get; }
            public float Rotation { get; }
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
            image.color = new Color(0.93f, 0.93f, 0.91f, 0.94f);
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
            float lineSpacing = 0f,
            bool richText = false)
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
            text.richText = richText;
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
            image.color = new Color(0.58f, 0.58f, 0.56f, 0.55f);
            image.raycastTarget = false;
            _cursor += 1.5f + gapAfter;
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
