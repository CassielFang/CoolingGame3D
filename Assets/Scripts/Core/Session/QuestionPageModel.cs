using System;
using System.Collections.Generic;

namespace CoolingGame.Core
{
    /// <summary>问题页上的一个格子。</summary>
    public sealed class QuestionSlotState
    {
        public QuestionSlotState(QuestionSlotData definition)
        {
            Definition = definition;
        }

        public QuestionSlotData Definition { get; }

        public string Id => Definition?.Id ?? "";

        public string PlacedCardId { get; internal set; }

        public string PlacedClueId { get; internal set; }

        /// <summary>这一格是数据自动填的（玩家没操作）。</summary>
        public bool IsAutoFilled { get; internal set; }

        public bool HoldsClue => !string.IsNullOrEmpty(PlacedClueId);

        public bool IsFilled => !string.IsNullOrEmpty(PlacedCardId) || !string.IsNullOrEmpty(PlacedClueId);

        /// <summary>显示的文本：线索优先，其次卡 ID（表现层自己换成卡名）。</summary>
        public string DisplayId => HoldsClue ? PlacedClueId : PlacedCardId;

        internal void PlaceCard(string cardId)
        {
            PlacedCardId = cardId;
            PlacedClueId = null;
            IsAutoFilled = false;
        }

        internal void PlaceClue(string clueId)
        {
            PlacedClueId = clueId;
            PlacedCardId = null;
            IsAutoFilled = false;
        }

        internal void Clear()
        {
            PlacedCardId = null;
            PlacedClueId = null;
            IsAutoFilled = false;
        }
    }

    /// <summary>
    /// 一张问题页。填满是进度，填对是结论——两者分离。
    /// </summary>
    public sealed class QuestionPageModel
    {
        private readonly List<QuestionSlotState> _slots = new List<QuestionSlotState>();

        public QuestionPageModel(QuestionPageData definition)
        {
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));

            if (definition.Slots != null)
            {
                foreach (QuestionSlotData slot in definition.Slots)
                {
                    if (slot != null)
                    {
                        _slots.Add(new QuestionSlotState(slot));
                    }
                }
            }
        }

        public event Action Changed;

        public QuestionPageData Definition { get; }

        public string Id => Definition.Id;

        public string Title => Definition.Title;

        public IReadOnlyList<QuestionSlotState> Slots => _slots;

        /// <summary>线索前置是否满足。由 CaseSession 在收尾流水线里同步。</summary>
        public bool RequiredCluesMet { get; private set; } = true;

        /// <summary>进度页：没有格子，只看线索要求。</summary>
        public bool IsProgressPage => _slots.Count == 0;

        public int FilledCount
        {
            get
            {
                int count = 0;
                foreach (QuestionSlotState slot in _slots)
                {
                    if (slot.IsFilled)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public bool IsFilled =>
            RequiredCluesMet && (IsProgressPage ? true : FilledCount == _slots.Count);

        public bool IsCorrect
        {
            get
            {
                if (!IsFilled)
                {
                    return false;
                }

                foreach (QuestionSlotState slot in _slots)
                {
                    if (!IsSlotCorrect(slot))
                    {
                        return false;
                    }
                }

                return !IsProgressPage;
            }
        }

        public QuestionSlotState FindSlot(string slotId)
        {
            if (string.IsNullOrEmpty(slotId))
            {
                return null;
            }

            foreach (QuestionSlotState slot in _slots)
            {
                if (slot.Id == slotId)
                {
                    return slot;
                }
            }

            return null;
        }

        /// <summary>
        /// 槽位判定。注意：卡与线索互斥，放了线索就只查 AcceptedClueIds。
        /// 数据自动填的答案也算对（第一章 Q05 的两个死者格）。
        /// </summary>
        public static bool IsSlotCorrect(QuestionSlotState slot)
        {
            if (slot == null || slot.Definition == null)
            {
                return false;
            }

            if (slot.HoldsClue)
            {
                return IsClueCorrect(slot, slot.PlacedClueId);
            }

            return IsCardCorrect(slot, slot.PlacedCardId);
        }

        public static bool IsClueCorrect(QuestionSlotState slot, string clueId)
        {
            if (string.IsNullOrEmpty(clueId))
            {
                return false;
            }

            QuestionSlotData def = slot.Definition;
            if (def.AcceptAnyClue)
            {
                return true;
            }

            return def.AcceptedClueIds != null && def.AcceptedClueIds.Contains(clueId);
        }

        public static bool IsCardCorrect(QuestionSlotState slot, string cardId)
        {
            if (string.IsNullOrEmpty(cardId))
            {
                return false;
            }

            QuestionSlotData def = slot.Definition;
            if (def.AcceptAnyCard)
            {
                return true;
            }

            // 数据自己填进来的答案视为已被认可（Q05 的死者格只有 AutoFilledCardId）
            if (slot.IsAutoFilled && !string.IsNullOrEmpty(def.AutoFilledCardId)
                && def.AutoFilledCardId == cardId)
            {
                return true;
            }

            return def.AcceptedCardIds != null && def.AcceptedCardIds.Contains(cardId);
        }

        internal void PlaceCard(string slotId, string cardId)
        {
            QuestionSlotState slot = FindSlot(slotId);
            if (slot == null)
            {
                return;
            }

            slot.PlaceCard(cardId);
            Changed?.Invoke();
        }

        internal void PlaceClue(string slotId, string clueId)
        {
            QuestionSlotState slot = FindSlot(slotId);
            if (slot == null)
            {
                return;
            }

            slot.PlaceClue(clueId);
            Changed?.Invoke();
        }

        internal void ClearSlot(string slotId)
        {
            QuestionSlotState slot = FindSlot(slotId);
            if (slot == null || !slot.IsFilled)
            {
                return;
            }

            slot.Clear();
            Changed?.Invoke();
        }

        /// <summary>自动填充（加页时调用一次）。已经填了的格子不覆盖。</summary>
        public int AutoFill(Func<string, bool> cardExists)
        {
            int filled = 0;
            foreach (QuestionSlotState slot in _slots)
            {
                string autoId = slot.Definition?.AutoFilledCardId;
                if (string.IsNullOrEmpty(autoId) || slot.IsFilled)
                {
                    continue;
                }

                if (cardExists != null && !cardExists(autoId))
                {
                    continue;
                }

                slot.PlacedCardId = autoId;
                slot.PlacedClueId = null;
                slot.IsAutoFilled = true;
                filled++;
            }

            if (filled > 0)
            {
                Changed?.Invoke();
            }

            return filled;
        }

        internal void SetRequiredCluesMet(bool met)
        {
            if (RequiredCluesMet == met)
            {
                return;
            }

            RequiredCluesMet = met;
            Changed?.Invoke();
        }
    }

    /// <summary>当前在场的全部问题页。</summary>
    public sealed class QuestionBookModel
    {
        private readonly List<QuestionPageModel> _pages = new List<QuestionPageModel>();

        public event Action<QuestionPageModel> PageAdded;
        public event Action<QuestionPageModel> PageRemoved;

        public IReadOnlyList<QuestionPageModel> Pages => _pages;

        public int Count => _pages.Count;

        public QuestionPageModel Primary => _pages.Count > 0 ? _pages[0] : null;

        public QuestionPageModel Last => _pages.Count > 0 ? _pages[_pages.Count - 1] : null;

        public bool Contains(string pageId)
        {
            return Find(pageId) != null;
        }

        public QuestionPageModel Find(string pageId)
        {
            if (string.IsNullOrEmpty(pageId))
            {
                return null;
            }

            foreach (QuestionPageModel page in _pages)
            {
                if (page.Id == pageId)
                {
                    return page;
                }
            }

            return null;
        }

        /// <summary>加页（追加到末尾）。已经存在就返回已有页（幂等）。</summary>
        public QuestionPageModel Add(QuestionPageData definition)
        {
            return AddAt(definition, _pages.Count);
        }

        /// <summary>
        /// 在指定位置加页。已经存在就返回已有页、不移动位置（幂等）。
        /// index 越界会被夹到 [0, Count]；用于把新页插到问题本最前。
        /// </summary>
        public QuestionPageModel AddAt(QuestionPageData definition, int index)
        {
            if (definition == null)
            {
                return null;
            }

            QuestionPageModel existing = Find(definition.Id);
            if (existing != null)
            {
                return existing;
            }

            var page = new QuestionPageModel(definition);
            if (index < 0)
            {
                index = 0;
            }

            if (index > _pages.Count)
            {
                index = _pages.Count;
            }

            _pages.Insert(index, page);
            PageAdded?.Invoke(page);
            return page;
        }

        public bool Remove(string pageId)
        {
            QuestionPageModel page = Find(pageId);
            if (page == null)
            {
                return false;
            }

            _pages.Remove(page);
            PageRemoved?.Invoke(page);
            return true;
        }
    }
}
