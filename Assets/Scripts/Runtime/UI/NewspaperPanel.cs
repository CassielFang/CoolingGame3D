using System.Text;
using CoolingGame.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 报纸：桌角的报纸物件点开后铺满屏幕。
    /// 版式按《斯威克邮报》1920×1080 头版模板在运行时重建：报头、角标、期号、标题、
    /// 左图右文与警局通告。数据仍来自 <see cref="NewspaperData"/>：Body 第一行是期号/日期，
    /// 第二行是副标题，其余是正文；Sections 的第 0/1 段同样是日期行与副标题，正文从第 2 段起。
    /// </summary>
    public sealed class NewspaperPanel : MonoBehaviour
    {
        [Header("Prefab 引用")]
        [SerializeField] private RectTransform root;
        [SerializeField] private TMP_Text title;
        [SerializeField] private TMP_Text body;

        private CoolingGame.Core.CaseSession _session;

        private TMPro.TMP_SpriteAsset _stainSprite;
        [SerializeField] private Button closeButton;

        [Header("字体")]
        [Tooltip("旧预制体字段，保留作后备字体引用。")]
        [SerializeField] private TMP_FontAsset font;
        [Tooltip("报头/主标题/副标题：香萃积雪宋。")]
        [SerializeField] private TMP_FontAsset serifFont;
        [Tooltip("日期行/图注/通告正文/角标：寒蝉 Con Regular。")]
        [SerializeField] private TMP_FontAsset bodyFont;
        [Tooltip("正文/通告标题/角标：寒蝉 Bold。")]
        [SerializeField] private TMP_FontAsset boldFont;

        [Header("字体大小")]
        [Tooltip("按 1920×1080 的纸面尺寸标定；运行时打开报纸时应用，Play 中修改这里可实时预览。")]
        [SerializeField] private NewspaperFontSizes fontSizes = new NewspaperFontSizes();

        [SerializeField, HideInInspector] private int layoutVersion = 0;

        private const int CurrentLayoutVersion = 2;
        private const float PaperWidth = 1920f;
        private const float PaperHeight = 1080f;

        [System.Serializable]
        public sealed class NewspaperFontSizes
        {
            [Header("报头")]
            [Tooltip("“斯威克邮报”报名")] public float masthead = 88f;
            [Tooltip("THE SWICK POST")] public float mastheadEn = 15f;
            [Tooltip("左上 EST. 1882 · SWICK")] public float issueTop = 14f;
            [Tooltip("左上 每日晨刊 · 便士版")] public float issueBottom = 15f;
            [Tooltip("右上 FRONT PAGE")] public float issueRightTop = 14f;
            [Tooltip("右上 头版特刊")] public float issueRightBottom = 20f;

            [Header("卷期与主标题")]
            [Tooltip("VOL. XIII ... / PRICE: ONE PENNY")] public float volume = 13f;
            [Tooltip("报纸大标题")] public float headline = 50f;
            [Tooltip("大标题放不下时的最小字号")] public float headlineMin = 28f;

            [Header("左栏")]
            [Tooltip("FIG. 1 图注")] public float caption = 13f;
            [Tooltip("治安通告标题")] public float noticeTitle = 20f;
            [Tooltip("治安通告正文")] public float noticeBody = 15f;

            [Header("右栏")]
            [Tooltip("红色日期行")] public float dateLine = 18f;
            [Tooltip("加粗副标题")] public float subhead = 30f;
            [Tooltip("正文")] public float article = 23f;
            [Tooltip("正文行距（TMP lineSpacing，字体大小的百分比附加量）")] public float articleLineSpacing = 8f;
            [Tooltip("正文段距（TMP paragraphSpacing，字体大小的百分比附加量）")] public float articleParagraphSpacing = 30f;
            [Tooltip("正文是否按文本框自动缩字；关闭时严格使用上面的字号")] public bool articleAutoSize = true;
            [Tooltip("自动缩字时的最小字号")] public float articleMin = 16f;
        }

        private static readonly Color Ink = new Color32(20, 19, 19, 255);
        private static readonly Color InkSoft = new Color32(90, 88, 86, 255);
        private static readonly Color Red = new Color32(140, 35, 35, 255);
        private static readonly Color NoticeInk = new Color32(42, 40, 39, 255);

        private RectTransform _paper;
        private TMP_Text _masthead;
        private TMP_Text _mastheadEn;
        private TMP_Text _issueLeftTop;
        private TMP_Text _issueLeftBottom;
        private TMP_Text _issueRightTop;
        private TMP_Text _issueRightBottom;
        private TMP_Text _volumeLeft;
        private TMP_Text _volumeRight;
        private TMP_Text _headline;
        private Image _illustration;
        private TMP_Text _caption;
        private TMP_Text _noticeTitle;
        private TMP_Text _noticeBody;
        private TMP_Text _dateLine;
        private TMP_Text _subhead;
        private TMP_Text _article;
        private TMP_FontAsset _serif;
        private TMP_FontAsset _body;
        private TMP_FontAsset _bold;

        private bool _built;

        public bool IsOpen => root != null && root.gameObject.activeSelf;

        public event System.Action Closed;

        private void Awake()
        {
            if (root == null)
            {
                root = transform.Find("Root") as RectTransform;
            }

            if (fontSizes == null || fontSizes.masthead <= 0f || layoutVersion < CurrentLayoutVersion)
            {
                // 旧预制体序列化了 1400×941 时期的字号；统一迁移到 1920×1080 模板默认值。
                fontSizes = new NewspaperFontSizes();
                layoutVersion = CurrentLayoutVersion;
            }

            if (font == null && title != null)
            {
                font = title.font;
            }

            ResolveFonts();

            if (closeButton != null)
            {
                closeButton.onClick.AddListener(Close);
            }

            // 点遮罩（报纸范围外）也能收起
            Transform backdrop = transform.Find("Root/Backdrop");
            if (backdrop != null)
            {
                backdrop.gameObject.SetActive(true);
                if (backdrop.TryGetComponent(out Image backdropImage))
                {
                    backdropImage.color = new Color(0f, 0f, 0f, 0.55f);
                }

                var backdropButton = backdrop.gameObject.GetComponent<Button>();
                if (backdropButton == null)
                {
                    backdropButton = backdrop.gameObject.AddComponent<Button>();
                }

                backdropButton.targetGraphic = backdrop.GetComponent<Image>();
                backdropButton.transition = Selectable.Transition.None;
                backdropButton.onClick.AddListener(Close);
            }

            if (Application.isPlaying)
            {
                Close();
            }
        }

        public void Open(NewspaperData data)
        {
            if (root == null || data == null)
            {
                return;
            }

            EnsureLayout();

            if (_built)
            {
                Apply(data);
            }
            else
            {
                // 旧预制体兜底：找不到 Paper 时退回原来的标题 + 正文。
                if (title != null) title.text = data.Title ?? "";
                if (body != null) body.text = data.Body ?? "";
            }

            root.gameObject.SetActive(true);
        }

        public void Close()
        {
            if (root != null)
            {
                root.gameObject.SetActive(false);
            }

            Closed?.Invoke();
        }

        // ------------------------------------------------------------------
        // 版式
        // ------------------------------------------------------------------

        private void ResolveFonts()
        {
            TMP_FontAsset fallback = font != null ? font : TMP_Settings.defaultFontAsset;
            _serif = serifFont != null ? serifFont : fallback;
            _body = bodyFont != null ? bodyFont : fallback;
            _bold = boldFont != null ? boldFont : fallback;
            if (_serif == null) _serif = TMP_Settings.defaultFontAsset;
            if (_body == null) _body = _serif;
            if (_bold == null) _bold = _body;
        }

        private void EnsureLayout()
        {
            if (_built)
            {
                return;
            }

            _paper = transform.Find("Root/Paper") as RectTransform;
            if (_paper == null)
            {
                return;
            }

            ResolveFonts();
            if (_serif == null)
            {
                return;
            }

            // 纸面本身挡住遮罩，只有右上角 X 或纸外区域会关闭。
            if (_paper.TryGetComponent(out Image paperImage))
            {
                paperImage.raycastTarget = true;
                Sprite background = Resources.Load<Sprite>("UI/Newspaper/Background");
                if (background != null)
                {
                    paperImage.sprite = background;
                    paperImage.color = Color.white;
                    paperImage.preserveAspect = true;
                }
            }

            _paper.anchorMin = new Vector2(0.5f, 0.5f);
            _paper.anchorMax = new Vector2(0.5f, 0.5f);
            _paper.pivot = new Vector2(0.5f, 0.5f);
            _paper.anchoredPosition = Vector2.zero;
            _paper.sizeDelta = new Vector2(PaperWidth, PaperHeight);

            // 旧预制体里的节点是 1400×941 时期的排版，全部停用并销毁后按新模板重建。
            for (int i = _paper.childCount - 1; i >= 0; i--)
            {
                GameObject child = _paper.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }

            Transform sideLabel = transform.Find("Root/SideLabel");
            if (sideLabel != null)
            {
                sideLabel.gameObject.SetActive(false);
                Destroy(sideLabel.gameObject);
            }

            BuildLayout();
            _built = true;
        }

        private void BuildLayout()
        {
            if (fontSizes == null || fontSizes.masthead <= 0f)
            {
                fontSizes = new NewspaperFontSizes();
            }

            _illustration = CreateImage(_paper, "Illustration", 305f, 446f, 641f, 407f, Color.white);

            // 参考图实测（1920×1080，左上原点）反推的框顶；Top 对齐时文字升部贴框顶。
            _masthead = CreateText(_paper, "Masthead", 430f, 182.5f, 1100f, 100f, _serif,
                fontSizes.masthead, Ink, TextAlignmentOptions.Top, 37f);
            _masthead.text = "斯威克邮报";

            _mastheadEn = CreateText(_paper, "MastheadEn", 430f, 281f, 1100f, 24f, _body,
                fontSizes.mastheadEn, InkSoft, TextAlignmentOptions.Top, 12f);
            _mastheadEn.text = "THE SWICK POST";

            _issueLeftTop = CreateText(_paper, "IssueLeftTop", 306f, 212f, 152f, 24f, _bold,
                fontSizes.issueTop, Ink, TextAlignmentOptions.Top);
            _issueLeftTop.text = "EST. 1882 · SWICK";

            _issueLeftBottom = CreateText(_paper, "IssueLeftBottom", 306f, 248f, 152f, 32f, _body,
                fontSizes.issueBottom, Ink, TextAlignmentOptions.Top);
            _issueLeftBottom.text = "每日晨刊 · 便士版";

            _issueRightTop = CreateText(_paper, "IssueRightTop", 1474f, 212f, 150f, 24f, _bold,
                fontSizes.issueRightTop, Red, TextAlignmentOptions.Top);
            _issueRightTop.text = "FRONT PAGE";

            _issueRightBottom = CreateText(_paper, "IssueRightBottom", 1474f, 248f, 150f, 34f, _body,
                fontSizes.issueRightBottom, Red, TextAlignmentOptions.Top);
            _issueRightBottom.text = "头版特刊";

            _volumeLeft = CreateText(_paper, "VolumeLeft", 316f, 315f, 420f, 22f, _body,
                fontSizes.volume, InkSoft, TextAlignmentOptions.TopLeft);
            _volumeLeft.text = "VOL. XIII  NO. 274   |   SWICK, ENGLAND";

            _volumeRight = CreateText(_paper, "VolumeRight", 1247f, 315f, 400f, 22f, _body,
                fontSizes.volume, InkSoft, TextAlignmentOptions.TopRight);
            _volumeRight.text = "PRICE: ONE PENNY";

            _headline = CreateText(_paper, "Headline", 305f, 360f, 1350f, 70f, _serif,
                fontSizes.headline, Ink, TextAlignmentOptions.Top);
            _headline.text = "";

            _caption = CreateText(_paper, "Caption", 315f, 860f, 641f, 22f, _body,
                fontSizes.caption, InkSoft, TextAlignmentOptions.TopLeft);
            _caption.text = "";

            _noticeTitle = CreateText(_paper, "NoticeTitle", 323f, 903f, 600f, 26f, _bold,
                fontSizes.noticeTitle, Red, TextAlignmentOptions.TopLeft);
            _noticeTitle.text = "斯威克东区警局治安通告 / POLICE NOTICE";

            _noticeBody = CreateText(_paper, "NoticeBody", 323f, 931f, 605f, 48f, _body,
                fontSizes.noticeBody, NoticeInk, TextAlignmentOptions.TopLeft);
            _noticeBody.text = "近期夜间浓雾频发，请各位市民尽量减少深夜独行砖瓦巷一带。\n如发现可疑人员或异常线索，请立即向东区警署莫里森警长报告。";
            _noticeBody.lineSpacing = 26f;

            _dateLine = CreateText(_paper, "DateLine", 1005f, 450f, 650f, 24f, _bold,
                fontSizes.dateLine, Red, TextAlignmentOptions.TopLeft);
            _dateLine.text = "";

            _subhead = CreateText(_paper, "Subhead", 1005f, 478f, 650f, 40f, _serif,
                fontSizes.subhead, Ink, TextAlignmentOptions.TopLeft);
            _subhead.text = "";

            _article = CreateText(_paper, "Article", 1005f, 522f, 650f, 462f, _bold,
                fontSizes.article, Ink, TextAlignmentOptions.TopLeft);
            _article.text = "";

            Sprite closeSprite = Resources.Load<Sprite>("UI/Newspaper/Close");
            Image closeImage = CreateImage(_paper, "Close", 1638f, 102f, 96f, 96f, Color.white);
            closeImage.sprite = closeSprite;
            closeImage.preserveAspect = true;
            closeImage.raycastTarget = true;
            var button = closeImage.gameObject.AddComponent<Button>();
            button.targetGraphic = closeImage;
            button.transition = Selectable.Transition.None;
            var navigation = button.navigation;
            navigation.mode = Navigation.Mode.None;
            button.navigation = navigation;
            button.onClick.AddListener(Close);
            closeButton = button;

            // 参考版式：左上角血迹压住角标与报头左缘，置于最上层但不拦截点击。
            Sprite bloodStain = Resources.Load<Sprite>("UI/Newspaper/Stain");
            if (bloodStain != null)
            {
                Image stainImage = CreateImage(_paper, "BloodStain", 188f, 50f, 432f, 453f, Color.white);
                stainImage.sprite = bloodStain;
                stainImage.preserveAspect = true;
                stainImage.raycastTarget = false;
            }

            ApplySizes();
        }

        private void ApplySizes()
        {
            if (_paper == null)
            {
                return;
            }

            if (fontSizes == null || fontSizes.masthead <= 0f)
            {
                fontSizes = new NewspaperFontSizes();
            }

            SetSize(_masthead, fontSizes.masthead);
            SetSize(_mastheadEn, fontSizes.mastheadEn);
            SetSize(_issueLeftTop, fontSizes.issueTop);
            SetSize(_issueLeftBottom, fontSizes.issueBottom, 11f);
            SetSize(_issueRightTop, fontSizes.issueRightTop);
            SetSize(_issueRightBottom, fontSizes.issueRightBottom);
            SetSize(_volumeLeft, fontSizes.volume);
            SetSize(_volumeRight, fontSizes.volume);
            SetSize(_caption, fontSizes.caption);
            SetSize(_noticeTitle, fontSizes.noticeTitle);
            SetSize(_noticeBody, fontSizes.noticeBody);
            SetSize(_dateLine, fontSizes.dateLine);
            SetSize(_subhead, fontSizes.subhead);

            if (_headline != null)
            {
                float max = Mathf.Max(1f, fontSizes.headline);
                float min = Mathf.Clamp(fontSizes.headlineMin, 1f, max);
                _headline.enableAutoSizing = true;
                _headline.fontSizeMin = min;
                _headline.fontSizeMax = max;
                _headline.fontSize = max;
            }

            if (_article != null)
            {
                float max = Mathf.Max(1f, fontSizes.article);
                float min = Mathf.Clamp(fontSizes.articleMin, 1f, max);
                _article.enableAutoSizing = fontSizes.articleAutoSize;
                _article.fontSizeMin = min;
                _article.fontSizeMax = max;
                _article.fontSize = max;
                _article.lineSpacing = fontSizes.articleLineSpacing;
                _article.paragraphSpacing = fontSizes.articleParagraphSpacing;
            }
        }

        private static void SetSize(TMP_Text text, float size, float autoSizeMin = 0f)
        {
            if (text == null)
            {
                return;
            }

            float max = Mathf.Max(1f, size);
            if (autoSizeMin > 0f && autoSizeMin < max)
            {
                text.enableAutoSizing = true;
                text.fontSizeMin = Mathf.Max(1f, autoSizeMin);
                text.fontSizeMax = max;
                text.fontSize = max;
            }
            else
            {
                text.enableAutoSizing = false;
                text.fontSize = max;
            }
        }

        private void OnValidate()
        {
            // Play 中在 Inspector 改字号时立即重排，方便试。
            if (!Application.isPlaying || !_built || _paper == null)
            {
                return;
            }

            ApplySizes();
        }

        // ------------------------------------------------------------------
        // 数据映射
        // ------------------------------------------------------------------

        private void Apply(NewspaperData data)
        {
            ApplySizes();

            string raw = data.Body ?? "";
            string[] lines = raw.Replace("\r", "").Split('\n');

            string issue = lines.Length > 0 ? lines[0].Trim() : "";
            string subhead = lines.Length > 1 ? lines[1].Trim() : "";
            string article = lines.Length > 2 ? string.Join("\n", lines, 2, lines.Length - 2).Trim() : "";

            if (data.Sections != null && data.Sections.Count > 0)
            {
                if (string.IsNullOrEmpty(issue) && data.Sections[0] != null)
                {
                    issue = (data.Sections[0].Text ?? "").Trim();
                }

                if (string.IsNullOrEmpty(subhead) && data.Sections.Count > 1 && data.Sections[1] != null)
                {
                    subhead = (data.Sections[1].Text ?? "").Trim();
                }

                // Sections[0] 是日期行、Sections[1] 是副标题，不能再拼进正文。
                if (data.Sections.Count > 2)
                {
                    var builder = new StringBuilder();
                    for (int i = 2; i < data.Sections.Count; i++)
                    {
                        NewspaperSectionData section = data.Sections[i];
                        if (section == null || string.IsNullOrEmpty(section.Text))
                        {
                            continue;
                        }

                        bool unlocked = string.IsNullOrEmpty(section.UnlockClueId)
                                        || (_session != null && _session.Notebook.Contains(section.UnlockClueId));

                        builder.AppendLine(unlocked ? section.Text : StainLine(section.Text.Length));
                    }

                    article = builder.ToString().Trim();
                }
            }

            if (_headline != null) _headline.text = WrapTitle(data.Title);
            if (_dateLine != null) _dateLine.text = string.IsNullOrEmpty(issue) ? "斯威克邮报" : issue;
            if (_subhead != null) _subhead.text = subhead;
            if (_caption != null) _caption.text = CaptionFor(data.Id);

            if (_illustration != null)
            {
                Sprite illustration = string.IsNullOrEmpty(data.Id)
                    ? null
                    : Resources.Load<Sprite>("UI/Newspaper/" + data.Id);
                if (illustration == null)
                {
                    illustration = Resources.Load<Sprite>("UI/Newspaper/N01");
                }

                _illustration.sprite = illustration;
                _illustration.enabled = illustration != null;
                _illustration.preserveAspect = false;
                _illustration.color = Color.white;
            }

            if (_article != null)
            {
                // 正文里的污渍用美术的污渍图（TMP 内嵌 sprite）
                if (_stainSprite == null)
                {
                    _stainSprite = Resources.Load<TMPro.TMP_SpriteAsset>("UI/StainSprite");
                }

                if (_stainSprite != null)
                {
                    _article.spriteAsset = _stainSprite;
                }

                _article.text = article;
            }
        }

        private static string CaptionFor(string id)
        {
            switch (id)
            {
                case "N01":
                    return "FIG. 1 — BRICK LANE, EAST SWICK IN THE NIGHT FOG";
                case "N02":
                    return "FIG. 2 — POLICE CORDON, EAST SWICK";
                case "N03":
                    return "FIG. 3 — EAST SWICK CHURCH, MOONLIT ALTAR";
                default:
                    return "";
            }
        }

        /// <summary>未解锁的段落显示成一片被污渍糊住的痕迹（用美术的污渍图）。</summary>
        private static string StainLine(int length)
        {
            int count = Mathf.Clamp(length / 2, 8, 42);
            return new string('▓', count);
        }

        /// <summary>绑定案件会话，用于判断报纸段落是否解锁。</summary>
        public void Bind(CoolingGame.Core.CaseSession session)
        {
            _session = session;
        }

        private static string WrapTitle(string value)
        {
            string text = (value ?? "").Trim();
            if (text.Length == 0)
            {
                return "";
            }

            if (text.StartsWith("《") && text.EndsWith("》"))
            {
                return text;
            }

            return "《" + text + "》";
        }

        // ------------------------------------------------------------------
        // 基础 UI 构造
        // ------------------------------------------------------------------

        private TextMeshProUGUI CreateText(Transform parent, string name,
            float x, float y, float width, float height, TMP_FontAsset textFont,
            float fontSize, Color color, TextAlignmentOptions alignment, float characterSpacing = 0f)
        {
            var go = new GameObject(name,
                typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);

            var text = go.GetComponent<TextMeshProUGUI>();
            text.font = textFont;
            text.fontSize = fontSize;
            text.color = UiColors.Desaturate(color);
            text.alignment = alignment;
            text.characterSpacing = characterSpacing;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        private static Image CreateImage(Transform parent, string name,
            float x, float y, float width, float height, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);

            var image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }
    }
}
