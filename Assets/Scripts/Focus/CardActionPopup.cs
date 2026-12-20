using CoolingGame.Runtime.Presentation;
using CoolingGame.Runtime.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace FocusTest
{
    /// <summary>
    /// 把"点卡之后出现的操作条"从屏幕底部挪到被点卡牌旁边，并且可以整体关掉它的文字。
    ///
    /// 位置规则：
    ///   默认   —— 整个面板落在卡牌矩形之外的下方，面板右边与卡牌右边对齐；
    ///   兜底   —— 下方会掉出屏幕底边时，改到卡牌矩形的正上方，仍然与卡牌右边对齐。
    /// 位置由卡牌的屏幕包围盒算出，卡牌悬停抬起 / 翻面时会跟着走。
    ///
    /// 另外它负责卡牌另一侧的"卡槽"：当前行动需要附加卡时露出来，
    /// 卡牌在左半屏就摆在卡右侧、在右半屏就摆在卡左侧，拖进来的牌原地消失（收进槽里）。
    ///
    /// 挂在 ActionPanelUI 预制体的根节点上（和 ActionPanel 同一个物体）。
    /// TableInteraction 通过 ICardPopup 接口调用它，不需要在场景里连线。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CardActionPopup : MonoBehaviour, ICardPopup
    {
        [Header("引用（留空自动查找）")]
        [Tooltip("操作条本体，留空 = 自动找子节点 Panel")]
        [SerializeField] private RectTransform panelRoot;

        [Tooltip("留空 = Camera.main")]
        [SerializeField] private Camera viewCamera;

        [Header("位置")]
        [Tooltip("面板与卡牌之间的间距（画布单位，1920 宽参考）")]
        [SerializeField] private float gap = 14f;

        [Tooltip("面板离屏幕边缘的最小留白（画布单位）")]
        [SerializeField] private float screenMargin = 12f;

        [Header("文字开关（勾上 = 关掉）")]
        [Tooltip("关掉左上角的卡名")]
        [SerializeField] private bool hideTitle = true;

        [Tooltip("关掉行动按钮上的字样：调查 / 交谈 / 前往")]
        [SerializeField] private bool hideActionLabels = true;

        [Tooltip("关掉提示行和错误说明")]
        [SerializeField] private bool hideHints = true;

        [Header("可点区域")]
        [Tooltip("勾上 = 点击范围就是按钮图案本身；取消 = 回到旧的透明按钮行（点哪儿都算）")]
        [SerializeField] private bool iconIsTheButton = true;

        [Header("卡槽")]
        [Tooltip("卡槽底图，留空 = 只有一块半透明色块")]
        [SerializeField] private Sprite slotSprite;

        [Tooltip("卡槽里那张卡的名字用的字体，留空 = 跟面板标题同一个字体")]
        [SerializeField] private TMP_FontAsset slotFont;

        [Tooltip("卡槽与卡牌之间的间距（画布单位）")]
        [SerializeField] private float slotGap = 10f;

        [Tooltip("空着的时候卡槽的底色")]
        [SerializeField] private Color slotIdleColor = new Color(0.55f, 0.55f, 0.58f, 0.75f);

        [Tooltip("有卡牌拖到卡槽上方时的底色")]
        [SerializeField] private Color slotHoverColor = new Color(1f, 0.87f, 0.55f, 1f);

        [Tooltip("卡槽里已经有卡时的底色")]
        [SerializeField] private Color slotFilledColor = new Color(0.88f, 0.76f, 0.5f, 1f);

        [Tooltip("卡槽里卡名文字的大小")]
        [SerializeField] private float slotFontSize = 22f;

        private ActionPanel _panel;
        private Transform _card;

        private TMP_Text _title;
        private TMP_Text _hint;
        private TMP_Text _message;
        private RectTransform _buttonRow;
        private Image _panelImage;
        private TMP_Text[] _labels = System.Array.Empty<TMP_Text>();
        private Image[] _buttonGraphics = System.Array.Empty<Image>();

        private RectTransform _slotRoot;
        private Image _slotImage;
        private Button _slotButton;
        private TMP_Text _slotLabel;

        private bool _slotVisible;
        private bool _slotFilled;
        private bool _slotHover;
        private string _slotCardName;

        public event System.Action SlotRemoveRequested;

        private void OnEnable()
        {
            EnsureRefs();
            EnsureSlot();
        }

        // ── ICardPopup ──────────────────────────────────────────────────

        /// <summary>点中一张卡、面板刚显示时由 TableInteraction 调过来。</summary>
        public void ShowFor(Transform card)
        {
            _card = card;
            if (gameObject.activeInHierarchy && !gameObject.activeSelf)
            {
                gameObject.SetActive(true);
            }

            EnsureRefs();
            EnsureSlot();
            RefreshLabels();
            ApplyTextVisibility();
            ApplyHitArea();
            Reposition();
        }

        /// <summary>取消选中：卡槽收起（面板的显隐由 ActionPanel 自己管）。</summary>
        public void Hide()
        {
            _card = null;
            SetSlot(false, false, null);
        }

        /// <summary>确认键两态：真正改颜色和可点性的是 ActionPanel（面板图就是按钮）。</summary>
        public void SetConfirmState(bool lit)
        {
            if (_panel == null)
            {
                _panel = GetComponent<ActionPanel>();
            }

            if (_panel != null)
            {
                _panel.SetConfirmState(lit);
            }
        }

        public void SetSlot(bool visible, bool filled, string cardName)
        {
            EnsureSlot();

            _slotFilled = filled;
            _slotCardName = cardName;

            if (_slotRoot == null)
            {
                return;
            }

            _slotVisible = visible;

            if (_slotRoot.gameObject.activeSelf != visible)
            {
                _slotRoot.gameObject.SetActive(visible);
            }

            if (!visible)
            {
                _slotHover = false;
                return;
            }

            if (_slotLabel != null)
            {
                string text = filled && !string.IsNullOrEmpty(cardName) ? cardName : string.Empty;
                if (_slotLabel.text != text)
                {
                    _slotLabel.text = text;
                }
            }

            RefreshSlotTint();
        }

        public void SetSlotHover(bool hover)
        {
            if (_slotHover == hover)
            {
                return;
            }

            _slotHover = hover;
            RefreshSlotTint();
        }

        public bool SlotContainsScreenPoint(Vector2 screenPoint)
        {
            if (_slotRoot == null || !_slotRoot.gameObject.activeInHierarchy)
            {
                return false;
            }

            Canvas canvas = _slotRoot.GetComponentInParent<Canvas>();
            Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;

            return RectTransformUtility.RectangleContainsScreenPoint(_slotRoot, screenPoint, camera);
        }

        // ── 每帧 ────────────────────────────────────────────────────────

        private void LateUpdate()
        {
            EnsureRefs();
            if (panelRoot == null || !panelRoot.gameObject.activeInHierarchy)
            {
                return;
            }

            // 按钮行每次 Show 都会重建，字号/颜色也由 ActionPanel 改，所以每帧兜一遍
            RefreshLabels();
            ApplyTextVisibility();
            ApplyHitArea();
            Reposition();
        }

        // ── 位置 ────────────────────────────────────────────────────────

        private void Reposition()
        {
            if (_card == null || panelRoot == null)
            {
                return;
            }

            var parent = panelRoot.parent as RectTransform;
            if (parent == null)
            {
                return;
            }

            Camera cam = viewCamera != null ? viewCamera : Camera.main;
            if (cam == null)
            {
                return;
            }

            if (!TryGetCardScreenBounds(cam, _card, out Vector2 screenMin, out Vector2 screenMax))
            {
                return;
            }

            // 屏幕坐标 → 画布本地坐标（Overlay 画布，相机传 null）
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screenMin, null, out Vector2 cardMin)
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screenMax, null, out Vector2 cardMax))
            {
                return;
            }

            Rect area = parent.rect;

            // 面板：卡牌矩形之外的下方（放不下就翻到正上方），右边与卡牌右边对齐
            PlacePanel(area, cardMin, cardMax);

            // 卡槽：卡牌的另一侧，纵向与卡牌居中对齐
            PlaceSlot(area, cardMin, cardMax);
        }

        private void PlacePanel(Rect area, Vector2 cardMin, Vector2 cardMax)
        {
            Vector2 size = panelRoot.sizeDelta;
            Vector3 scale = panelRoot.localScale;
            float width = Mathf.Abs(size.x * scale.x);
            float height = Mathf.Abs(size.y * scale.y);

            // 右边与卡牌右边对齐，再夹进屏幕
            float left = cardMax.x - width;
            left = Mathf.Min(left, area.xMax - screenMargin - width);
            left = Mathf.Max(left, area.xMin + screenMargin);

            // 默认挂在卡牌下方：面板上边缘压到卡牌下边缘之下 gap，整个面板落在卡牌矩形之外。
            // （bottom 是面板下边缘，所以要再减掉面板高度，否则面板会从卡牌底边往上长、压进卡牌里。）
            float bottom = cardMin.y - gap - height;
            if (bottom < area.yMin + screenMargin)
            {
                // 下方放不下：翻到卡牌正上方，面板下边缘贴着卡牌上边缘
                bottom = cardMax.y + gap;
            }

            bottom = Mathf.Clamp(bottom, area.yMin + screenMargin, area.yMax - screenMargin - height);

            // 统一成左下角定位，锚点和轴心都归零，之后只改 anchoredPosition
            NormalizeAnchors(panelRoot);

            var target = new Vector2(left - area.xMin, bottom - area.yMin);
            if ((panelRoot.anchoredPosition - target).sqrMagnitude > 0.01f)
            {
                panelRoot.anchoredPosition = target;
            }
        }

        /// <summary>
        /// 卡槽摆在卡牌的另一侧：卡牌中心在左半屏 → 槽在卡右侧，反之在左侧。
        /// 槽的大小跟卡牌在屏幕上占的矩形一样，看起来就是"一张卡的位置"。
        /// </summary>
        private void PlaceSlot(Rect area, Vector2 cardMin, Vector2 cardMax)
        {
            if (_slotRoot == null || !_slotRoot.gameObject.activeSelf)
            {
                return;
            }

            float height = Mathf.Max(60f, cardMax.y - cardMin.y);
            float width = Mathf.Max(40f, cardMax.x - cardMin.x);

            // 有底图就按底图比例，免得卡框被拉扁
            if (slotSprite != null && slotSprite.rect.height > 0f)
            {
                width = height * (slotSprite.rect.width / slotSprite.rect.height);
            }

            float centerX = (cardMin.x + cardMax.x) * 0.5f;
            float left = centerX < area.center.x
                ? cardMax.x + slotGap
                : cardMin.x - slotGap - width;

            left = Mathf.Min(left, area.xMax - screenMargin - width);
            left = Mathf.Max(left, area.xMin + screenMargin);

            float bottom = (cardMin.y + cardMax.y) * 0.5f - (height * 0.5f);
            bottom = Mathf.Clamp(bottom, area.yMin + screenMargin, area.yMax - screenMargin - height);

            _slotRoot.sizeDelta = new Vector2(width, height);

            NormalizeAnchors(_slotRoot);

            var target = new Vector2(left - area.xMin, bottom - area.yMin);
            if ((_slotRoot.anchoredPosition - target).sqrMagnitude > 0.01f)
            {
                _slotRoot.anchoredPosition = target;
            }
        }

        private static void NormalizeAnchors(RectTransform rect)
        {
            if (rect.anchorMin != Vector2.zero || rect.anchorMax != Vector2.zero)
            {
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.zero;
            }

            if (rect.pivot != Vector2.zero)
            {
                rect.pivot = Vector2.zero;
            }
        }

        /// <summary>卡牌在屏幕上的包围盒（八个角投影，取并集）。</summary>
        private static bool TryGetCardScreenBounds(Camera cam, Transform card, out Vector2 min, out Vector2 max)
        {
            min = Vector2.zero;
            max = Vector2.zero;

            Renderer[] renderers = card.GetComponentsInChildren<Renderer>();
            bool found = false;

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || !renderer.enabled)
                {
                    continue;
                }

                Bounds bounds = renderer.bounds;
                Vector3 center = bounds.center;
                Vector3 extents = bounds.extents;

                for (int corner = 0; corner < 8; corner++)
                {
                    var point = new Vector3(
                        center.x + ((corner & 1) == 0 ? -extents.x : extents.x),
                        center.y + ((corner & 2) == 0 ? -extents.y : extents.y),
                        center.z + ((corner & 4) == 0 ? -extents.z : extents.z));

                    Vector3 screen = cam.WorldToScreenPoint(point);
                    if (screen.z <= 0f)
                    {
                        continue;
                    }

                    var current = new Vector2(screen.x, screen.y);
                    if (!found)
                    {
                        min = current;
                        max = current;
                        found = true;
                    }
                    else
                    {
                        min = Vector2.Min(min, current);
                        max = Vector2.Max(max, current);
                    }
                }
            }

            return found;
        }

        // ── 卡槽 ────────────────────────────────────────────────────────

        private void EnsureSlot()
        {
            if (_slotRoot != null || panelRoot == null)
            {
                return;
            }

            var parent = panelRoot.parent as RectTransform;
            if (parent == null)
            {
                return;
            }

            var go = new GameObject("CardSlot", typeof(RectTransform));
            _slotRoot = go.GetComponent<RectTransform>();
            _slotRoot.SetParent(parent, false);
            NormalizeAnchors(_slotRoot);

            _slotImage = go.AddComponent<Image>();
            _slotImage.sprite = slotSprite;
            _slotImage.type = Image.Type.Simple;
            _slotImage.preserveAspect = false;
            _slotImage.raycastTarget = true;
            _slotImage.color = slotIdleColor;

            // 点一下已填的卡槽 = 把那张卡退回去
            _slotButton = go.AddComponent<Button>();
            _slotButton.transition = Selectable.Transition.None;
            _slotButton.targetGraphic = null;
            _slotButton.onClick.AddListener(OnSlotClicked);

            var labelGo = new GameObject("Label", typeof(RectTransform));
            var labelRect = labelGo.GetComponent<RectTransform>();
            labelRect.SetParent(_slotRoot, false);
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(10f, 10f);
            labelRect.offsetMax = new Vector2(-10f, -10f);

            _slotLabel = labelGo.AddComponent<TextMeshProUGUI>();
            _slotLabel.font = slotFont != null
                ? slotFont
                : (_title != null ? _title.font : null);
            _slotLabel.fontSize = slotFontSize;
            _slotLabel.color = UiColors.Desaturate(new Color(0.93f, 0.78f, 0.42f, 1f));
            _slotLabel.alignment = TextAlignmentOptions.Center;
            _slotLabel.raycastTarget = false;
            _slotLabel.text = string.Empty;

            go.SetActive(false);
        }

        private void OnSlotClicked()
        {
            if (!_slotFilled)
            {
                return;
            }

            SlotRemoveRequested?.Invoke();
        }

        private void RefreshSlotTint()
        {
            if (_slotImage == null)
            {
                return;
            }

            Color color = _slotHover
                ? slotHoverColor
                : _slotFilled
                    ? slotFilledColor
                    : slotIdleColor;

            if (_slotImage.color != color)
            {
                _slotImage.color = color;
            }
        }

        // ── 文字 ────────────────────────────────────────────────────────

        private void EnsureRefs()
        {
            if (panelRoot == null)
            {
                panelRoot = transform.Find("Panel") as RectTransform;
            }

            if (panelRoot == null)
            {
                return;
            }

            if (_title == null)
            {
                _title = FindText(panelRoot, "Title");
            }

            if (_hint == null)
            {
                _hint = FindText(panelRoot, "Hint");
            }

            if (_message == null)
            {
                _message = FindText(panelRoot, "Message");
            }

            if (_buttonRow == null)
            {
                _buttonRow = panelRoot.Find("Buttons") as RectTransform;
            }
        }

        private static TMP_Text FindText(RectTransform parent, string childName)
        {
            Transform child = parent.Find(childName);
            return child != null ? child.GetComponent<TMP_Text>() : null;
        }

        private void RefreshLabels()
        {
            if (_buttonRow == null)
            {
                return;
            }

            int count = _buttonRow.childCount;
            bool rebuild = _labels.Length != count;

            if (!rebuild)
            {
                for (int i = 0; i < _labels.Length; i++)
                {
                    if (_labels[i] == null)
                    {
                        rebuild = true;
                        break;
                    }
                }
            }

            if (!rebuild)
            {
                return;
            }

            var found = new System.Collections.Generic.List<TMP_Text>(count);
            var graphics = new System.Collections.Generic.List<Image>(count);
            for (int i = 0; i < count; i++)
            {
                Transform child = _buttonRow.GetChild(i);

                Image background = child.GetComponent<Image>();
                if (background != null)
                {
                    graphics.Add(background);
                }

                Transform label = child.Find("Label");
                if (label == null)
                {
                    continue;
                }

                TMP_Text text = label.GetComponent<TMP_Text>();
                if (text != null)
                {
                    found.Add(text);
                }
            }

            _labels = found.ToArray();
            _buttonGraphics = graphics.ToArray();
        }

        /// <summary>
        /// 只关 TMP 的渲染开关、不关 GameObject：
        /// ActionPanel 还会用 GetComponentInChildren 找这些文字改字号/颜色，关掉物体就找不到了。
        /// </summary>
        private void ApplyTextVisibility()
        {
            SetTextVisible(_title, !hideTitle);
            SetTextVisible(_hint, !hideHints);
            SetTextVisible(_message, !hideHints);

            for (int i = 0; i < _labels.Length; i++)
            {
                SetTextVisible(_labels[i], !hideActionLabels);
            }
        }

        private static void SetTextVisible(TMP_Text text, bool visible)
        {
            if (text == null || text.enabled == visible)
            {
                return;
            }

            text.enabled = visible;
        }

        // ── 可点区域 ────────────────────────────────────────────────────

        /// <summary>
        /// 文字一关，行动按钮就成了看不见的透明块，整块都能点，比看得见的图案大一圈。
        /// 所以只有一个行动时把点击权收到图案本身（Panel 的 Image）上，
        /// 行动按钮的 Image 关掉 raycast —— 可点范围 = 看得见的按钮图案。
        /// 真出现多个行动时反过来：图案让位、各自按钮接管，否则分不出点的是哪个。
        /// </summary>
        private void ApplyHitArea()
        {
            if (panelRoot == null)
            {
                return;
            }

            if (_panelImage == null)
            {
                _panelImage = panelRoot.GetComponent<Image>();
            }

            bool rowOwnsClicks = !iconIsTheButton || _buttonGraphics.Length > 1;
            SetRaycast(_panelImage, !rowOwnsClicks);

            for (int i = 0; i < _buttonGraphics.Length; i++)
            {
                Image background = _buttonGraphics[i];
                if (background == null)
                {
                    continue;
                }

                SetRaycast(background, rowOwnsClicks);

                Button button = background.GetComponent<Button>();
                if (button != null)
                {
                    Graphic target = rowOwnsClicks ? background : null;
                    if (button.targetGraphic != target)
                    {
                        button.targetGraphic = target;
                    }
                }
            }
        }

        private static void SetRaycast(Graphic graphic, bool on)
        {
            if (graphic != null && graphic.raycastTarget != on)
            {
                graphic.raycastTarget = on;
            }
        }
    }
}
