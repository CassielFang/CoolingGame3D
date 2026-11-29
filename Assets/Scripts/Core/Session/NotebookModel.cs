using System;
using System.Collections.Generic;

namespace CoolingGame.Core
{
    /// <summary>笔记本里的一条线索。</summary>
    public sealed class ClueEntry
    {
        public ClueEntry(ClueData definition, string sourceCardId, string sourceCardName)
        {
            Definition = definition;
            SourceCardId = sourceCardId;
            SourceCardName = sourceCardName;
            IsNew = true;
        }

        public ClueData Definition { get; }

        public string Id => Definition.Id;

        public string Text => Definition.Text;

        /// <summary>产出这条线索的行动主卡。</summary>
        public string SourceCardId { get; }

        public string SourceCardName { get; }

        /// <summary>还没被看过的新线索（UI 角标）。</summary>
        public bool IsNew { get; internal set; }

        /// <summary>玩家置顶（自己整理线索板用）。</summary>
        public bool IsPinned { get; internal set; }

        public IReadOnlyList<string> Keywords => Definition.Keywords;
    }

    /// <summary>
    /// 线索页。一条线索只入库一次；同一条线索被多条配方产出时保留第一次的来源。
    /// </summary>
    public sealed class NotebookModel
    {
        private readonly List<ClueEntry> _entries = new List<ClueEntry>();
        private readonly Dictionary<string, ClueEntry> _byId = new Dictionary<string, ClueEntry>(StringComparer.Ordinal);

        public event Action<ClueEntry> ClueAdded;
        public event Action<ClueEntry> ClueChanged;

        public IReadOnlyList<ClueEntry> Entries => _entries;

        public int Count => _entries.Count;

        public int NewCount
        {
            get
            {
                int count = 0;
                foreach (ClueEntry entry in _entries)
                {
                    if (entry.IsNew)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public bool Contains(string clueId)
        {
            return !string.IsNullOrEmpty(clueId) && _byId.ContainsKey(clueId);
        }

        public ClueEntry Find(string clueId)
        {
            return !string.IsNullOrEmpty(clueId) && _byId.TryGetValue(clueId, out ClueEntry entry)
                ? entry
                : null;
        }

        /// <summary>入库。已经在里面就返回 null（不覆盖来源，不发事件）。</summary>
        public ClueEntry AddClue(ClueData definition, string sourceCardId, string sourceCardName)
        {
            if (definition == null || string.IsNullOrEmpty(definition.Id))
            {
                return null;
            }

            if (_byId.ContainsKey(definition.Id))
            {
                return null;
            }

            var entry = new ClueEntry(definition, sourceCardId, sourceCardName);
            _byId[definition.Id] = entry;
            _entries.Add(entry);
            ClueAdded?.Invoke(entry);
            return entry;
        }

        public void MarkRead(string clueId)
        {
            ClueEntry entry = Find(clueId);
            if (entry == null || !entry.IsNew)
            {
                return;
            }

            entry.IsNew = false;
            ClueChanged?.Invoke(entry);
        }

        /// <summary>置顶 / 取消置顶。置顶的排在列表前面。</summary>
        public bool TogglePin(string clueId)
        {
            ClueEntry entry = Find(clueId);
            if (entry == null)
            {
                return false;
            }

            entry.IsPinned = !entry.IsPinned;
            _entries.Remove(entry);
            if (entry.IsPinned)
            {
                _entries.Insert(0, entry);
            }
            else
            {
                _entries.Add(entry);
            }

            ClueChanged?.Invoke(entry);
            return true;
        }

        /// <summary>按关键词过滤（线索正文 + 关键词）。空查询返回全部。</summary>
        public List<ClueEntry> Search(string keyword)
        {
            if (string.IsNullOrEmpty(keyword))
            {
                return new List<ClueEntry>(_entries);
            }

            var result = new List<ClueEntry>();
            foreach (ClueEntry entry in _entries)
            {
                bool hit = entry.Text != null && entry.Text.IndexOf(keyword, StringComparison.Ordinal) >= 0;
                if (!hit && entry.Keywords != null)
                {
                    foreach (string word in entry.Keywords)
                    {
                        if (!string.IsNullOrEmpty(word) && word.IndexOf(keyword, StringComparison.Ordinal) >= 0)
                        {
                            hit = true;
                            break;
                        }
                    }
                }

                if (hit)
                {
                    result.Add(entry);
                }
            }

            return result;
        }
    }
}
