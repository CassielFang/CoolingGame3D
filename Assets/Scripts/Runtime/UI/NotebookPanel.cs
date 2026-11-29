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
        [SerializeField] private Color ink = new Color(0.16f, 0.14f, 0.11f, 1f);
        [SerializeField] private Color inkDim = new Color(0.42f, 0.39f, 0.35f, 1f);
        [SerializeField] private Color selectedTint = new Color(0.72f, 0.58f, 0.28f, 0.35f);

        private CaseSession _session;
        private int _pageIndex;
        private string _selectedClueId;
        private readonly List<Button> _clueButtons = new List<Button>();
        private readonly List<Button> _slotButtons = new List<Button>();

        public bool IsOpen => root != null && root.gameObject.activeSelf;

        public event Action Closed;

        private void Awake()
        {
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (prevPageButton != null) prevPageButton.onClick.AddListener(() => ChangePage(-1));
            if (nextPageButton != null) nextPageButton.onClick.AddListener(() => ChangePage(1));

            if (Application.isPlaying)
            {
                // 编辑时这些是半透明的（免得挡住 Scene 视图），运行时恢复
                Transform backdrop = transform.Find("Root/Backdrop");
                if (backdrop != null)
                {
                    backdrop.gameObject.SetActive(true);
                    if (backdrop.TryGetComponent(out Image backdropImage))
                    {
                        backdropImage.color = new Color(0f, 0f, 0f, 0.55f);
                    }
                }

                Transform book = transform.Find("Root/Notebook");
                if (book != null && book.TryGetComponent(out Image bookImage))
                {
                    bookImage.color = Color.white;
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

        private void RebuildClues()
        {
            ClearRow(clueList, _clueButtons);
            if (_session == null || clueList == null)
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
                    clueList, "Clue_" + entry.Id, label, font, clueFontSize,
                    Color.clear,
                    new Vector2(0f, 1f), new Vector2(0f, 1f),
                    clueEntrySize, new Vector2(0f, -i * (clueEntrySize.y + 4f)),
                    labelColor: entry.Id == _selectedClueId ? ink : inkDim);

                string clueId = entry.Id;
                button.onClick.AddListener(() => OnClueClicked(clueId));
                _clueButtons.Add(button);
            }

            if (clueList.GetComponent<RectTransform>() != null)
            {
                clueList.sizeDelta = new Vector2(clueList.sizeDelta.x,
                    Mathf.Max(1, entries.Count) * (clueEntrySize.y + 4f));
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
