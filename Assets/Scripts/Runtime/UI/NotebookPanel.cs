using System;
using System.Collections.Generic;
using CoolingGame.Core;
using CoolingGame.Runtime.Art;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 笔记本：左页线索、右页问题页。
    ///
    /// 结构来自 Prefab（可拖可缩），这里只负责把数据铺成条目：
    /// - 线索拖到问题页槽位，或先点线索再点槽位；只有 AcceptedClueIds 匹配才填入；
    /// - 槽位点一下清空；
    /// - 底部左右箭头切换问题页。
    /// </summary>
    public sealed class NotebookPanel : MonoBehaviour
    {
        [Header("Prefab 引用")]
        [SerializeField] private RectTransform root;
        [SerializeField] private RectTransform clueList;
        [SerializeField] private RectTransform slotList;
        [SerializeField] private TMP_Text pageTitle;
        [SerializeField] private TMP_Text hint;
        [SerializeField] private Button closeButton;
        [SerializeField] private Button prevPageButton;
        [SerializeField] private Button nextPageButton;

        [Header("样式")]
        [SerializeField] private TMP_FontAsset font;
        [SerializeField] private float clueFontSize = 20f;
        [SerializeField] private float slotFontSize = 20f;
        [SerializeField] private Vector2 clueEntrySize = new Vector2(560f, 52f);
        [SerializeField] private Vector2 slotEntrySize = new Vector2(520f, 64f);
        [SerializeField] private Color ink = new Color(0f, 0f, 0f, 1f);
        [SerializeField] private Color inkDim = new Color(0f, 0f, 0f, 1f);
        [SerializeField] private Color selectedInk = new Color(0.45f, 0.08f, 0.03f, 1f);
        [SerializeField] private Color selectedTint = new Color(0.72f, 0.58f, 0.28f, 0.35f);

        [Header("线索卡片")]
        [SerializeField] private Color cluePlateColor = new Color(0.97f, 0.94f, 0.87f, 0.98f);
        [SerializeField] private Color cluePlateSelectedColor = new Color(1f, 0.9f, 0.7f, 1f);
        [SerializeField] private Color cluePlateShadowColor = new Color(0f, 0f, 0f, 0.2f);
        [SerializeField] private float clueHoverLift = 2f;
        [SerializeField] private float clueSelectedLift = 5f;

        [Header("线索归档")]
        [SerializeField] private ArtCatalog cardArtCatalog;
        [SerializeField] private float clueGroupWidth = 430f;
        [SerializeField] private float clueCardImageHeight = 240f;
        [SerializeField] private float clueGroupGap = 20f;
        [SerializeField] private Color clueGroupPlateColor = new Color(0.93f, 0.89f, 0.81f, 0.9f);
        [SerializeField] private Color clueCardPlaceholderColor = new Color(0.18f, 0.16f, 0.14f, 1f);

        private CaseSession _session;
        private int _pageIndex;
        private string _selectedClueId;
        private RectTransform _clueContent;
        private readonly List<Button> _clueButtons = new List<Button>();
        private readonly List<Button> _slotButtons = new List<Button>();
        private readonly List<GameObject> _clueGroupObjects = new List<GameObject>();

        public bool IsOpen => root != null && root.gameObject.activeSelf;

        public event Action Closed;

        private void Awake()
        {
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (prevPageButton != null) prevPageButton.onClick.AddListener(() => ChangePage(-1));
            if (nextPageButton != null) nextPageButton.onClick.AddListener(() => ChangePage(1));

            // 点遮罩（笔记本范围外）也能收起
            Transform backdrop = transform.Find("Root/Backdrop");
            Image backdropImage = backdrop != null ? backdrop.GetComponent<Image>() : null;
            if (backdrop != null && backdropImage != null)
            {
                var backdropButton = backdrop.gameObject.GetComponent<Button>();
                if (backdropButton == null)
                {
                    backdropButton = backdrop.gameObject.AddComponent<Button>();
                }

                backdropButton.targetGraphic = backdropImage;
                backdropButton.transition = Selectable.Transition.None;
                backdropButton.onClick.AddListener(Close);
            }

            // 点左页翻上一页、点右页翻下一页（比小按钮直观）
            Transform book = transform.Find("Root/Notebook");
            if (book != null && book.TryGetComponent(out Image bookImage))
            {
                var bookButton = book.gameObject.GetComponent<Button>();
                if (bookButton == null)
                {
                    bookButton = book.gameObject.AddComponent<Button>();
                }

                bookButton.targetGraphic = bookImage;
                bookButton.transition = Selectable.Transition.None;
                bookButton.onClick.AddListener(OnBookClicked);
            }

            if (Application.isPlaying)
            {
                // 编辑时这些是半透明的（免得挡住 Scene 视图），运行时恢复
                if (backdrop != null)
                {
                    backdrop.gameObject.SetActive(true);
                    if (backdropImage != null)
                    {
                        backdropImage.color = new Color(0f, 0f, 0f, 0.55f);
                    }
                }

                if (book != null)
                {
                    Image bookImage2 = book.GetComponent<Image>();
                    if (bookImage2 != null) bookImage2.color = Color.white;
                }

                Close();
            }
        }

        public void Bind(CaseSession session)
        {
            _session = session;
        }

        public void Open()
        {
            if (_session == null) return;

            if (root != null) root.gameObject.SetActive(true);
            _pageIndex = Mathf.Clamp(_pageIndex, 0, Mathf.Max(0, _session.QuestionBook.Count - 1));
            Rebuild();
        }

        public void Close()
        {
            if (root != null) root.gameObject.SetActive(false);
            _selectedClueId = null;
            Closed?.Invoke();
        }

        public void Toggle()
        {
            if (IsOpen)
            {
                Close();
            }
            else
            {
                Open();
            }
        }

        /// <summary>点左页翻上一页、点右页翻下一页。</summary>
        private void OnBookClicked()
        {
            if (_session == null || _session.QuestionBook.Count <= 1)
            {
                return;
            }

            var mouse = UnityEngine.InputSystem.Mouse.current;
            bool rightHalf = mouse != null && mouse.position.ReadValue().x > Screen.width * 0.5f;
            ChangePage(rightHalf ? 1 : -1);
        }

        private void ChangePage(int delta)
        {
            int count = _session != null ? _session.QuestionBook.Count : 0;
            if (count == 0)
            {
                return;
            }

            _pageIndex = (_pageIndex + delta + count) % count;
            Rebuild();
        }

        private void Rebuild()
        {
            RebuildClues();
            RebuildPage();
        }

        /// <summary>
        /// 线索多了放不下：给线索列表套一个竖向滚动。
        /// 首次调用时把 ClueList 改成 ScrollRect（Viewport + Content），之后只往 Content 里塞条目。
        /// </summary>
        private RectTransform EnsureClueContent()
        {
            if (clueList == null)
            {
                return null;
            }

            if (_clueContent != null)
            {
                return _clueContent;
            }

            var scroll = clueList.GetComponent<ScrollRect>();
            if (scroll == null)
            {
                scroll = clueList.gameObject.AddComponent<ScrollRect>();
                scroll.horizontal = false;
                scroll.vertical = true;
                scroll.movementType = ScrollRect.MovementType.Clamped;
                scroll.scrollSensitivity = 30f;

                var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
                var viewportRect = viewportGo.GetComponent<RectTransform>();
                viewportRect.SetParent(clueList, false);
                viewportRect.anchorMin = Vector2.zero;
                viewportRect.anchorMax = Vector2.one;
                viewportRect.offsetMin = Vector2.zero;
                viewportRect.offsetMax = Vector2.zero;

                var contentGo = new GameObject("Content", typeof(RectTransform));
                var contentRect = contentGo.GetComponent<RectTransform>();
                contentRect.SetParent(viewportRect, false);
                contentRect.anchorMin = new Vector2(0f, 1f);
                contentRect.anchorMax = new Vector2(1f, 1f);
                contentRect.pivot = new Vector2(0.5f, 1f);
                contentRect.anchoredPosition = Vector2.zero;
                contentRect.sizeDelta = Vector2.zero;

                scroll.viewport = viewportRect;
                scroll.content = contentRect;
                _clueContent = contentRect;
            }
            else
            {
                _clueContent = scroll.content;
            }

            return _clueContent;
        }

        private void RebuildClues()
        {
            ClearClueGroups();
            if (_session == null || clueList == null)
            {
                return;
            }

            RectTransform content = EnsureClueContent();
            if (content == null)
            {
                return;
            }

            List<ClueGroup> groups = BuildClueGroups();
            if (groups.Count == 0)
            {
                content.sizeDelta = new Vector2(content.sizeDelta.x, 0f);
                return;
            }

            float groupWidth = Mathf.Max(260f, clueGroupWidth);
            float gap = Mathf.Max(4f, clueGroupGap);
            float gridWidth = groupWidth * 2f + gap;
            float startX = -gridWidth * 0.5f;
            float[] columnHeights = { 10f, 10f };

            for (int i = 0; i < groups.Count; i++)
            {
                ClueGroup group = groups[i];
                int column = columnHeights[0] <= columnHeights[1] ? 0 : 1;
                float x = startX + column * (groupWidth + gap);
                float y = -columnHeights[column];

                float groupHeight = 10f + clueCardImageHeight + 6f + 28f + 8f
                                    + group.Entries.Count * (clueEntrySize.y + 4f) + 6f;

                CreateClueGroup(content, group, new Vector2(x, y), groupWidth, groupHeight);
                columnHeights[column] += groupHeight + gap;
            }

            content.sizeDelta = new Vector2(
                content.sizeDelta.x,
                Mathf.Max(columnHeights[0], columnHeights[1]) + 10f);

            if (clueList.TryGetComponent(out ScrollRect scrollRect))
            {
                scrollRect.verticalNormalizedPosition = 1f;
            }
        }

        private void ClearClueGroups()
        {
            foreach (Button button in _clueButtons)
            {
                if (button != null)
                {
                    Destroy(button.gameObject);
                }
            }
            _clueButtons.Clear();

            foreach (GameObject group in _clueGroupObjects)
            {
                if (group != null)
                {
                    Destroy(group);
                }
            }
            _clueGroupObjects.Clear();
        }

        private List<ClueGroup> BuildClueGroups()
        {
            var groups = new List<ClueGroup>();
            var byCard = new Dictionary<string, ClueGroup>(StringComparer.Ordinal);

            foreach (ClueEntry entry in _session.Notebook.Entries)
            {
                string cardId = string.IsNullOrEmpty(entry.SourceCardId) ? "" : entry.SourceCardId;
                if (!byCard.TryGetValue(cardId, out ClueGroup group))
                {
                    CardData card = FindCard(cardId);
                    group = new ClueGroup
                    {
                        CardId = cardId,
                        Card = card,
                        Title = card != null && !string.IsNullOrEmpty(card.DisplayName)
                            ? card.DisplayName
                            : (!string.IsNullOrEmpty(entry.SourceCardName) ? entry.SourceCardName : "其他线索")
                    };
                    byCard[cardId] = group;
                    groups.Add(group);
                }

                group.Entries.Add(entry);
            }

            groups.Sort((a, b) =>
            {
                int orderA = CardOrder(a.CardId);
                int orderB = CardOrder(b.CardId);
                if (orderA != orderB)
                {
                    return orderA.CompareTo(orderB);
                }

                return string.CompareOrdinal(a.Title, b.Title);
            });

            return groups;
        }

        private CardData FindCard(string cardId)
        {
            if (string.IsNullOrEmpty(cardId) || _session == null)
            {
                return null;
            }

            foreach (CardData card in _session.Bundle.Cards)
            {
                if (card != null && card.Id == cardId)
                {
                    return card;
                }
            }

            return null;
        }

        private int CardOrder(string cardId)
        {
            if (string.IsNullOrEmpty(cardId) || _session == null)
            {
                return int.MaxValue;
            }

            IReadOnlyList<CardData> cards = _session.Bundle.Cards;
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i] != null && cards[i].Id == cardId)
                {
                    return i;
                }
            }

            return int.MaxValue;
        }

        private void CreateClueGroup(
            RectTransform content, ClueGroup group, Vector2 position, float width, float height)
        {
            var go = new GameObject(
                "ClueGroup_" + (string.IsNullOrEmpty(group.CardId) ? "Other" : group.CardId),
                typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(content, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = position;

            var plate = go.AddComponent<Image>();
            plate.color = clueGroupPlateColor;
            plate.raycastTarget = false;

            var groupShadow = go.AddComponent<Shadow>();
            groupShadow.effectColor = new Color(0f, 0f, 0f, 0.16f);
            groupShadow.effectDistance = new Vector2(2f, -3f);
            groupShadow.useGraphicAlpha = true;

            _clueGroupObjects.Add(go);

            float innerWidth = width - 20f;
            float y = -10f;

            Texture2D face = group.Card != null && cardArtCatalog != null
                ? cardArtCatalog.FaceOf(group.Card.Id)
                : null;
            CreateCardFace(rect, face, new Vector2(10f, y), new Vector2(innerWidth, clueCardImageHeight));
            y -= clueCardImageHeight + 6f;

            string title = string.IsNullOrEmpty(group.Title) ? "其他线索" : group.Title;
            UIBuilder.Text(
                rect, "CardName", title, font, 20f, ink, TextAlignmentOptions.Left,
                new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(innerWidth, 28f), new Vector2(10f, y), bold: true);
            y -= 28f + 8f;

            for (int i = 0; i < group.Entries.Count; i++)
            {
                CreateClueEntry(
                    rect, group.Entries[i],
                    new Vector2(10f, y - i * (clueEntrySize.y + 4f)), innerWidth);
            }
        }

        private void CreateCardFace(Transform parent, Texture2D face, Vector2 position, Vector2 size)
        {
            var go = new GameObject(
                "CardFace", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            // 按贴图比例等比缩放并居中放进卡片槽位，避免把不同比例的卡面临摹/拉伸变形。
            Vector2 drawSize = CardVisualProfile.FitTextureSize(face, size.x, size.y);
            rect.sizeDelta = drawSize;
            rect.anchoredPosition = position + new Vector2(
                (size.x - drawSize.x) * 0.5f,
                -(size.y - drawSize.y) * 0.5f);

            var image = go.GetComponent<RawImage>();
            image.texture = face;
            image.color = face != null ? Color.white : clueCardPlaceholderColor;
            image.raycastTarget = false;

            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.25f);
            shadow.effectDistance = new Vector2(2f, -3f);
            shadow.useGraphicAlpha = true;
        }

        private Button CreateClueEntry(Transform parent, ClueEntry entry, Vector2 position, float width)
        {
            bool selected = entry.Id == _selectedClueId;
            Button button = UIBuilder.Button(
                parent, "Clue_" + entry.Id, entry.Text, font, clueFontSize,
                selected ? cluePlateSelectedColor : cluePlateColor,
                new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(width, clueEntrySize.y), position,
                labelColor: selected ? selectedInk : ink);

            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.05f, 1.02f, 0.96f, 1f);
            colors.pressedColor = new Color(0.92f, 0.88f, 0.8f, 1f);
            button.colors = colors;

            var shadow = button.gameObject.AddComponent<Shadow>();
            shadow.effectColor = cluePlateShadowColor;
            shadow.effectDistance = new Vector2(2f, -3f);
            shadow.useGraphicAlpha = true;

            var lift = button.gameObject.AddComponent<ClueEntryLift>();
            lift.Init(selected, clueHoverLift, clueSelectedLift);

            string clueId = entry.Id;
            var drag = button.gameObject.AddComponent<ClueEntryDrag>();
            drag.Init(clueId);

            button.onClick.AddListener(() => OnClueClicked(clueId));
            _clueButtons.Add(button);
            return button;
        }

        private void OnClueClicked(string clueId)
        {
            _selectedClueId = _selectedClueId == clueId ? null : clueId;
            if (hint != null)
            {
                hint.text = _selectedClueId != null
                    ? "把线索拖到右边的空里，或再点一个空。"
                    : "选一条线索，或直接把它拖到右边的空里。";
            }

            RebuildClues();
        }

        private void RebuildPage()
        {
            ClearRow(slotList, _slotButtons);
            if (_session == null || _session.QuestionBook.Count == 0)
            {
                if (pageTitle != null) pageTitle.text = "还没有问题页";
                return;
            }

            QuestionPageModel page = _session.QuestionBook.Pages[_pageIndex];
            if (pageTitle != null)
            {
                pageTitle.text = page.Title + "（" + (_pageIndex + 1) + "/" + _session.QuestionBook.Count + "）";
            }

            int index = 0;
            foreach (QuestionSlotState slot in page.Slots)
            {
                string filled = slot.HoldsClue
                    ? slot.PlacedClueId
                    : (string.IsNullOrEmpty(slot.PlacedCardId) ? "（空）" : slot.PlacedCardId);

                string label = slot.Definition.Label + "：" + filled;
                bool correct = QuestionPageModel.IsSlotCorrect(slot);

                Button button = UIBuilder.Button(
                    slotList, "Slot_" + slot.Id, label, font, slotFontSize,
                    Color.clear,
                    new Vector2(0f, 1f), new Vector2(0f, 1f),
                    slotEntrySize, new Vector2(0f, -index * (slotEntrySize.y + 4f)),
                    labelColor: correct ? new Color(0.25f, 0.4f, 0.2f, 1f) : ink);

                string slotId = slot.Id;
                button.onClick.AddListener(() => OnSlotClicked(page, slotId));

                var drop = button.gameObject.AddComponent<ClueDropSlot>();
                drop.Init(this, page.Id, slot.Id, button.GetComponentInChildren<TMP_Text>(true));

                _slotButtons.Add(button);
                index++;
            }

            if (hint != null && string.IsNullOrEmpty(_selectedClueId))
            {
                hint.text = "把线索拖到右边的空里，或先点线索再点空。";
            }
        }

        /// <summary>
        /// 线索拖到槽位时调用：只有该槽位接受这条线索才真正填入。
        /// 由 ClueDropSlot 在 IDropHandler 里调用。
        /// </summary>
        public bool HandleClueDrop(string pageId, string slotId, ClueEntryDrag drag)
        {
            if (_session == null || drag == null)
            {
                return false;
            }

            QuestionPageModel page = _session.QuestionBook.Find(pageId);
            QuestionSlotState slot = page != null ? page.FindSlot(slotId) : null;
            if (slot == null)
            {
                return false;
            }

            if (!QuestionPageModel.IsClueCorrect(slot, drag.ClueId))
            {
                if (hint != null) hint.text = "这条线索对不上这个空。";
                return false;
            }

            if (!_session.PlaceClueAnswer(pageId, slotId, drag.ClueId))
            {
                if (hint != null) hint.text = "这个空已经填过了。";
                return false;
            }

            drag.CancelDrag();
            _selectedClueId = null;
            Rebuild();
            if (hint != null) hint.text = "填上了。";
            return true;
        }

        private void OnSlotClicked(QuestionPageModel page, string slotId)
        {
            if (_session == null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(_selectedClueId))
            {
                QuestionSlotState slot = page != null ? page.FindSlot(slotId) : null;
                if (slot != null && QuestionPageModel.IsClueCorrect(slot, _selectedClueId))
                {
                    if (_session.PlaceClueAnswer(page.Id, slotId, _selectedClueId))
                    {
                        _selectedClueId = null;
                        Rebuild();
                    }
                    else if (hint != null)
                    {
                        hint.text = "这个空已经填过了。";
                    }
                }
                else if (hint != null)
                {
                    hint.text = "这条线索对不上这个空。";
                }

                return;
            }

            _session.ClearAnswer(page.Id, slotId);
            Rebuild();
        }

        private sealed class ClueGroup
        {
            public string CardId;
            public CardData Card;
            public string Title;
            public readonly List<ClueEntry> Entries = new List<ClueEntry>();
        }

        private static void ClearRow(RectTransform row, List<Button> cache)
        {
            foreach (Button button in cache)
            {
                if (button != null)
                {
                    Destroy(button.gameObject);
                }
            }

            cache.Clear();
        }
    }
}
