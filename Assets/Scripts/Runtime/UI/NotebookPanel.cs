using System;
using System.Collections.Generic;
using CoolingGame.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 笔记本：左页线索、右页问题页。
    ///
    /// 结构来自 Prefab（可拖可缩），这里只负责把数据铺成条目：
    /// - 线索条目点一下"选中"，再点问题页的槽位就填进去；
    /// - 槽位点一下清空；
    /// - 顶部左右箭头切换问题页。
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
        [SerializeField] private Color ink = new Color(0.12f, 0.1f, 0.08f, 1f);
        [SerializeField] private Color inkDim = new Color(0.42f, 0.39f, 0.35f, 1f);
        [SerializeField] private Color selectedInk = new Color(0.55f, 0.32f, 0.05f, 1f);
        [SerializeField] private Color selectedTint = new Color(0.72f, 0.58f, 0.28f, 0.35f);

        private CaseSession _session;
        private int _pageIndex;
        private string _selectedClueId;
        private RectTransform _clueContent;
        private readonly List<Button> _clueButtons = new List<Button>();
        private readonly List<Button> _slotButtons = new List<Button>();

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
            ClearRow(clueList, _clueButtons);
            if (_session == null || clueList == null)
            {
                return;
            }

            RectTransform content = EnsureClueContent();
            if (content == null)
            {
                return;
            }

            IReadOnlyList<ClueEntry> entries = _session.Notebook.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                ClueEntry entry = entries[i];
                string label = (string.IsNullOrEmpty(entry.SourceCardName) ? "" : entry.SourceCardName + " · ")
                               + entry.Text;

                Button button = UIBuilder.Button(
                    content, "Clue_" + entry.Id, label, font, clueFontSize,
                    Color.clear,
                    new Vector2(0f, 1f), new Vector2(0f, 1f),
                    clueEntrySize, new Vector2(0f, -i * (clueEntrySize.y + 4f)),
                    labelColor: entry.Id == _selectedClueId ? selectedInk : ink);

                string clueId = entry.Id;
                button.onClick.AddListener(() => OnClueClicked(clueId));
                _clueButtons.Add(button);
            }

            // 内容高度 = 条目总高，超出视口就滚动
            content.sizeDelta = new Vector2(
                content.sizeDelta.x,
                Mathf.Max(1, entries.Count) * (clueEntrySize.y + 4f));

            if (content.parent is RectTransform viewport
                && clueList.TryGetComponent(out ScrollRect scrollRect))
            {
                scrollRect.verticalNormalizedPosition = 1f;
            }
        }

        private void OnClueClicked(string clueId)
        {
            _selectedClueId = _selectedClueId == clueId ? null : clueId;
            if (hint != null)
            {
                hint.text = _selectedClueId != null ? "再点一个问题格，把它填进去。" : "选一条线索。";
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
                _slotButtons.Add(button);
                index++;
            }

            if (hint != null && string.IsNullOrEmpty(_selectedClueId))
            {
                hint.text = "选一条线索，再点格子。";
            }
        }

        private void OnSlotClicked(QuestionPageModel page, string slotId)
        {
            if (_session == null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(_selectedClueId))
            {
                if (_session.PlaceClueAnswer(page.Id, slotId, _selectedClueId))
                {
                    _selectedClueId = null;
                }
            }
            else
            {
                _session.ClearAnswer(page.Id, slotId);
            }

            Rebuild();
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
