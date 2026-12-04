using CoolingGame.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 报纸：桌角的报纸物件点开后铺满屏幕。
    /// 版式在运行时按《斯威克邮报》头版模板重建：报头、期号、标题、左图右文、警局通告。
    /// 数据仍来自 <see cref="NewspaperData"/>：Body 第一行是期号/日期，第二行是副标题，其余是正文。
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
        [SerializeField] private TMP_FontAsset font;

        [Header("字体大小")]
        [Tooltip("按 1400×941 的纸面尺寸标定；运行时打开报纸时应用，Play 中修改这里可实时预览。")]
        [SerializeField] private NewspaperFontSizes fontSizes = new NewspaperFontSizes();

        [System.Serializable]
        public sealed class NewspaperFontSizes
        {
            [Header("报头")]
            [Tooltip("“斯威克邮报”报名")] public float masthead = 94f;
            [Tooltip("THE SWICK POST")] public float mastheadEn = 17f;
            [Tooltip("左上 EST. 1882 · SWICK")] public float issueTop = 14f;
            [Tooltip("左上 每日晨刊 · 便士版")] public float issueBottom = 18f;
            [Tooltip("右上 FRONT PAGE")] public float issueRightTop = 13f;
            [Tooltip("右上 头版特刊")] public float issueRightBottom = 21f;

            [Header("卷期与主标题")]
            [Tooltip("VOL. XIII ... / PRICE: ONE PENNY")] public float volume = 15f;
            [Tooltip("报纸大标题")] public float headline = 54f;
            [Tooltip("大标题放不下时的最小字号")] public float headlineMin = 30f;

            [Header("左栏")]
            [Tooltip("FIG. 1 图注")] public float caption = 13f;
            [Tooltip("治安通告标题")] public float noticeTitle = 14f;
            [Tooltip("治安通告正文")] public float noticeBody = 18f;

            [Header("右栏")]
            [Tooltip("红色日期行")] public float dateLine = 18f;
            [Tooltip("加粗副标题")] public float subhead = 36f;
            [Tooltip("正文")] public float article = 20f;
            [Tooltip("正文行距（TMP lineSpacing）")] public float articleLineSpacing = 10f;
            [Tooltip("正文段距（TMP paragraphSpacing）")] public float articleParagraphSpacing = 20f;
            [Tooltip("正文是否按文本框自动缩字；关闭时严格使用上面的字号")] public bool articleAutoSize = false;
            [Tooltip("自动缩字时的最小字号")] public float articleMin = 13f;

            [Header("左上悬浮小标")]
            [Tooltip("“维多利亚时代情报 ·《斯威克邮报》”")] public float sideTitle = 28f;
            [Tooltip("小标副标题")] public float sideSubtitle = 14f;
        }

        private static readonly Color Ink = new Color(0.102f, 0.090f, 0.075f, 1f);
        private static readonly Color InkSoft = new Color(0.227f, 0.208f, 0.176f, 1f);
        private static readonly Color Red = new Color(0.620f, 0.169f, 0.145f, 1f);
        private static readonly Color LabelText = new Color(0.910f, 0.878f, 0.816f, 1f);
        private static readonly Color LabelSub = new Color(0.690f, 0.660f, 0.600f, 1f);

        private RectTransform _paper;
        private TMP_Text _headline;
        private TMP_Text _dateLine;
        private TMP_Text _subhead;
        private TMP_Text _article;
        private Sprite _closeSprite;
        private bool _built;

        public bool IsOpen => root != null && root.gameObject.activeSelf;

        public event System.Action Closed;

        private void Awake()
        {
            if (fontSizes == null || fontSizes.masthead <= 0f)
            {
                fontSizes = new NewspaperFontSizes();
            }

            if (font == null && title != null)
            {
                font = title.font;
            }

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

            if (font == null && title != null)
            {
                font = title.font;
            }

            if (font == null)
            {
                font = TMP_Settings.defaultFontAsset;
            }

            if (font == null)
            {
                return;
            }

            // 纸面本身挡住遮罩，只有右上角 X 或纸外区域会关闭。
            if (_paper.TryGetComponent(out Image paperImage))
            {
                paperImage.raycastTarget = true;
            }

            // 预制体如果已经按新版式生成过，直接取引用。
            if (_paper.Find("Masthead") != null)
            {
                BindBuilt();
                _built = true;
                return;
            }

            // 旧预制体只有 Title / Body / 收起按钮，先停用再销毁，避免打开瞬间闪一下。
            for (int i = _paper.childCount - 1; i >= 0; i--)
            {
                GameObject child = _paper.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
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

            // 报头
            var masthead = CreateText(_paper, "Masthead",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -115f), new Vector2(0f, 140f), fontSizes.masthead, Ink, TextAlignmentOptions.Center);
            masthead.text = "斯威克邮报";
            masthead.characterSpacing = 14f;

            var mastheadEn = CreateText(_paper, "MastheadEn",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -230f), new Vector2(0f, 24f), fontSizes.mastheadEn, InkSoft, TextAlignmentOptions.Center);
            mastheadEn.text = "THE SWICK POST";
            mastheadEn.characterSpacing = 8f;

            // 左上角刊号框
            CreateText(_paper, "IssueLeftTop",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(116f, -163f), new Vector2(170f, 24f), fontSizes.issueTop, Ink, TextAlignmentOptions.TopLeft)
                .text = "EST. 1882 · SWICK";

            CreateText(_paper, "IssueLeftBottom",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(116f, -193f), new Vector2(170f, 26f), fontSizes.issueBottom, Ink, TextAlignmentOptions.TopLeft)
                .text = "每日晨刊 · 便士版";

            // 右上角头版框
            CreateText(_paper, "IssueRightTop",
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-76f, -163f), new Vector2(150f, 22f), fontSizes.issueRightTop, Red, TextAlignmentOptions.TopRight)
                .text = "FRONT PAGE";

            CreateText(_paper, "IssueRightBottom",
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-76f, -193f), new Vector2(150f, 28f), fontSizes.issueRightBottom, Red, TextAlignmentOptions.TopRight)
                .text = "头版特刊";

            // 卷期行
            CreateText(_paper, "VolumeLeft",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(102f, -262f), new Vector2(640f, 22f), fontSizes.volume, InkSoft, TextAlignmentOptions.TopLeft)
                .text = "VOL. XIII  NO. 274   |   SWICK, ENGLAND";

            CreateText(_paper, "VolumeRight",
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-76f, -262f), new Vector2(400f, 22f), fontSizes.volume, InkSoft, TextAlignmentOptions.TopRight)
                .text = "PRICE: ONE PENNY";

            // 主标题（数据驱动；字号与最小字号由 ApplySizes 应用）
            _headline = CreateText(_paper, "Headline",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -297f), new Vector2(0f, 70f), fontSizes.headline, Ink, TextAlignmentOptions.Center);

            // 左下图注 + 警局通告
            CreateText(_paper, "Caption",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(102f, -756f), new Vector2(640f, 22f), fontSizes.caption, new Color(0.27f, 0.25f, 0.22f, 1f), TextAlignmentOptions.TopLeft)
                .text = "FIG. 1 — BRICK LANE, EAST SWICK IN THE NIGHT FOG";

            CreateText(_paper, "NoticeTitle",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(118f, -795f), new Vector2(620f, 22f), fontSizes.noticeTitle, Red, TextAlignmentOptions.TopLeft)
                .text = "斯威克东区警局治安通告 / POLICE NOTICE";

            CreateText(_paper, "NoticeBody",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(118f, -815f), new Vector2(620f, 58f), fontSizes.noticeBody, Ink, TextAlignmentOptions.TopLeft)
                .text = "近期夜间浓雾频发，请各位市民尽量减少深夜独行砖瓦巷一带。\n如发现可疑人员或异常线索，请立即向东区警署莫里森警长报告。";

            // 右栏
            _dateLine = CreateText(_paper, "DateLine",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(790f, -390f), new Vector2(520f, 22f), fontSizes.dateLine, Red, TextAlignmentOptions.TopLeft);
            _dateLine.characterSpacing = 0.5f;

            _subhead = CreateText(_paper, "Subhead",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(790f, -416f), new Vector2(530f, 46f), fontSizes.subhead, Ink, TextAlignmentOptions.TopLeft);

            _article = CreateText(_paper, "Article",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(790f, -462f), new Vector2(530f, 468f), fontSizes.article, Ink, TextAlignmentOptions.TopLeft);

            // 屏幕左上角悬浮小标（在报纸外，始终压在纸面上）
            BuildSideLabel();

            // 圆形关闭按钮
            BuildCloseButton();

            ApplySizes();
        }

        private void BuildSideLabel()
        {
            if (root == null)
            {
                return;
            }

            var labelGo = new GameObject("SideLabel", typeof(RectTransform));
            var label = (RectTransform)labelGo.transform;
            label.SetParent(root, false);
            label.anchorMin = new Vector2(0f, 1f);
            label.anchorMax = new Vector2(0f, 1f);
            label.pivot = new Vector2(0f, 1f);
            label.anchoredPosition = new Vector2(36f, -16f);
            label.sizeDelta = new Vector2(560f, 86f);

            CreateImage(label, "RedBar",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(0f, -4f), new Vector2(4f, 46f), Red, null);

            var sideTitle = CreateText(label, "SideTitle",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(16f, 0f), new Vector2(540f, 34f), fontSizes.sideTitle, LabelText, TextAlignmentOptions.TopLeft);
            sideTitle.text = "维多利亚时代情报 ·《斯威克邮报》";
            sideTitle.characterSpacing = 1f;

            var sideSub = CreateText(label, "SideSub",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(16f, -36f), new Vector2(540f, 20f), fontSizes.sideSubtitle, LabelSub, TextAlignmentOptions.TopLeft);
            sideSub.text = "随探案进度实时更新舆论与社会暗线 · 还原1895年英伦风貌";
            sideSub.characterSpacing = 0.5f;
        }

        private void BuildCloseButton()
        {
            var go = new GameObject("Close",
                typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            var rect = (RectTransform)go.transform;
            rect.SetParent(_paper, false);
            rect.anchorMin = new Vector2(1f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(-28f, -88f);
            rect.sizeDelta = new Vector2(64f, 64f);

            var image = go.GetComponent<Image>();
            image.sprite = GetCloseSprite();
            image.color = Color.white;
            image.preserveAspect = true;
            image.raycastTarget = true;

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(Close);
        }

        private void BindBuilt()
        {
            _headline = FindText("Headline");
            _dateLine = FindText("DateLine");
            _subhead = FindText("Subhead");
            _article = FindText("Article");
            Transform close = _paper.Find("Close");
            if (close != null && close.TryGetComponent(out Button button))
            {
                button.onClick.AddListener(Close);
            }

            // 烘焙进预制体的 X 只有运行时生成的贴图，sprite 会丢；这里补回。
            if (close != null && close.TryGetComponent(out Image closeImage) && closeImage.sprite == null)
            {
                closeImage.sprite = GetCloseSprite();
                closeImage.color = Color.white;
                closeImage.preserveAspect = true;
            }

            ApplySizes();
        }

        private TMP_Text FindText(string name)
        {
            if (_paper == null)
            {
                return null;
            }

            Transform child = _paper.Find(name);
            return child != null ? child.GetComponent<TMP_Text>() : null;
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

            SetSize(FindText("Masthead"), fontSizes.masthead);
            SetSize(FindText("MastheadEn"), fontSizes.mastheadEn);
            SetSize(FindText("IssueLeftTop"), fontSizes.issueTop);
            SetSize(FindText("IssueLeftBottom"), fontSizes.issueBottom);
            SetSize(FindText("IssueRightTop"), fontSizes.issueRightTop);
            SetSize(FindText("IssueRightBottom"), fontSizes.issueRightBottom);
            SetSize(FindText("VolumeLeft"), fontSizes.volume);
            SetSize(FindText("VolumeRight"), fontSizes.volume);
            SetSize(FindText("Caption"), fontSizes.caption);
            SetSize(FindText("NoticeTitle"), fontSizes.noticeTitle);
            SetSize(FindText("NoticeBody"), fontSizes.noticeBody);
            SetSize(FindText("DateLine"), fontSizes.dateLine);

            TMP_Text headline = _headline != null ? _headline : FindText("Headline");
            if (headline != null)
            {
                headline.enableAutoSizing = true;
                headline.fontSizeMin = Mathf.Max(1f, fontSizes.headlineMin);
                headline.fontSizeMax = Mathf.Max(headline.fontSizeMin, fontSizes.headline);
                headline.fontSize = fontSizes.headline;
            }

            TMP_Text subhead = _subhead != null ? _subhead : FindText("Subhead");
            SetSize(subhead, fontSizes.subhead);

            TMP_Text article = _article != null ? _article : FindText("Article");
            if (article != null)
            {
                article.enableAutoSizing = fontSizes.articleAutoSize;
                article.fontSizeMin = Mathf.Max(1f, fontSizes.articleMin);
                article.fontSizeMax = Mathf.Max(article.fontSizeMin, fontSizes.article);
                article.fontSize = fontSizes.article;
                article.lineSpacing = fontSizes.articleLineSpacing;
                article.paragraphSpacing = fontSizes.articleParagraphSpacing;
            }

            SetSize(FindTextPath("Root/SideLabel/SideTitle"), fontSizes.sideTitle);
            SetSize(FindTextPath("Root/SideLabel/SideSub"), fontSizes.sideSubtitle);
        }

        private static void SetSize(TMP_Text text, float size)
        {
            if (text == null)
            {
                return;
            }

            text.enableAutoSizing = false;
            text.fontSize = Mathf.Max(1f, size);
        }

        private TMP_Text FindTextPath(string path)
        {
            Transform child = transform.Find(path);
            return child != null ? child.GetComponent<TMP_Text>() : null;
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

            // 有分段数据：未解锁的段落用污渍遮住（策划后续改 json 的 UnlockClueId 即可）
            if (data.Sections != null && data.Sections.Count > 0)
            {
                var builder = new System.Text.StringBuilder();
                foreach (NewspaperSectionData section in data.Sections)
                {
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

            if (_headline != null) _headline.text = WrapTitle(data.Title);
            if (_dateLine != null) _dateLine.text = string.IsNullOrEmpty(issue) ? "斯威克邮报" : issue;
            if (_subhead != null) _subhead.text = subhead;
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
            Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
            Vector2 position, Vector2 size, float fontSize, Color color, TextAlignmentOptions alignment)
        {
            var go = new GameObject(name,
                typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;

            var text = go.GetComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        private static Image CreateImage(Transform parent, string name,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
            Vector2 position, Vector2 size, Color color, Sprite sprite)
        {
            var go = new GameObject(name,
                typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;

            var image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private Sprite GetCloseSprite()
        {
            if (_closeSprite != null)
            {
                return _closeSprite;
            }

            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "NewspaperClose",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };

            var pixels = new Color32[size * size];
            var disk = new Color32(32, 30, 27, 255);
            var ring = new Color32(190, 184, 171, 255);
            var cross = new Color32(240, 236, 226, 255);
            var clear = new Color32(0, 0, 0, 0);
            const float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dy = y - half;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);

                    Color32 color = clear;
                    if (distance <= 58f)
                    {
                        color = disk;
                    }
                    else if (distance <= 61f)
                    {
                        color = ring;
                    }

                    bool onCross = (Mathf.Abs(dx - dy) <= 4.2f || Mathf.Abs(dx + dy) <= 4.2f)
                                   && Mathf.Abs(dx) <= 26f && Mathf.Abs(dy) <= 26f;
                    if (onCross)
                    {
                        color = cross;
                    }

                    pixels[y * size + x] = color;
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            _closeSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            _closeSprite.name = "NewspaperClose";
            return _closeSprite;
        }
    }
}