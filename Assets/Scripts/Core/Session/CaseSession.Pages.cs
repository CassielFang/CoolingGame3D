using System.Collections.Generic;

namespace CoolingGame.Core
{
    /// <summary>问题页 API 与收尾流水线。</summary>
    public sealed partial class CaseSession
    {
        private int _afterMutationDepth;

        // ────────────────────────────────────────────────────────────────
        // 答题
        // ────────────────────────────────────────────────────────────────

        /// <summary>把一张卡放进槽。不校验对错——放错是玩家的合法状态。</summary>
        public bool PlaceAnswer(string pageId, string slotId, string cardId)
        {
            QuestionPageModel page = QuestionBook.Find(pageId);
            if (page == null)
            {
                return false;
            }

            CardState card = GetCard(cardId);
            if (card == null || !card.IsUsable)
            {
                return false;
            }

            QuestionSlotState slot = page.FindSlot(slotId);
            if (slot == null)
            {
                return false;
            }

            if (!slot.HoldsClue && slot.PlacedCardId == cardId)
            {
                return false;
            }

            page.PlaceCard(slotId, cardId);
            RunAfterMutation();
            return true;
        }

        /// <summary>把一条已入本的线索放进槽。</summary>
        public bool PlaceClueAnswer(string pageId, string slotId, string clueId)
        {
            QuestionPageModel page = QuestionBook.Find(pageId);
            if (page == null || string.IsNullOrEmpty(clueId) || !Notebook.Contains(clueId))
            {
                return false;
            }

            QuestionSlotState slot = page.FindSlot(slotId);
            if (slot == null)
            {
                return false;
            }

            if (slot.HoldsClue && slot.PlacedClueId == clueId)
            {
                return false;
            }

            page.PlaceClue(slotId, clueId);
            RunAfterMutation();
            return true;
        }

        public bool ClearAnswer(string pageId, string slotId)
        {
            QuestionPageModel page = QuestionBook.Find(pageId);
            if (page == null)
            {
                return false;
            }

            QuestionSlotState slot = page.FindSlot(slotId);
            if (slot == null || !slot.IsFilled)
            {
                return false;
            }

            page.ClearSlot(slotId);
            RunAfterMutation();
            return true;
        }

        /// <summary>按正确答案自动填满全部页（调试 / 自动测试用）。</summary>
        public bool SolveAutomatically()
        {
            foreach (QuestionPageModel page in QuestionBook.Pages)
            {
                foreach (QuestionSlotState slot in page.Slots)
                {
                    QuestionSlotData def = slot.Definition;
                    if (def == null || slot.IsFilled)
                    {
                        continue;
                    }

                    foreach (string cardId in def.AcceptedCardIds ?? new List<string>())
                    {
                        if (GetCard(cardId) != null)
                        {
                            page.PlaceCard(slot.Id, cardId);
                            break;
                        }
                    }

                    if (slot.IsFilled)
                    {
                        continue;
                    }

                    foreach (string clueId in def.AcceptedClueIds ?? new List<string>())
                    {
                        if (Notebook.Contains(clueId))
                        {
                            page.PlaceClue(slot.Id, clueId);
                            break;
                        }
                    }
                }
            }

            RunAfterMutation();
            return IsCaseFilled;
        }

        // ────────────────────────────────────────────────────────────────
        // 收尾流水线
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// 每次状态变化后同步跑一次：线索前置 → 页完成边沿 → 结案边沿 → 流程推进。
        /// 幂等；可重入（嵌套调用只做页检查，不重复推进流程）。
        /// </summary>
        private void RunAfterMutation()
        {
            if (_afterMutationDepth > 0)
            {
                return;
            }

            _afterMutationDepth++;
            try
            {
                SyncClueRequirements();
                CheckPageCompletionEdges();
                SyncFinalPageState();
                if (!_evaluatingFlow)
                {
                    EvaluateFlow();
                }
            }
            finally
            {
                _afterMutationDepth--;
            }
        }

        private void SyncClueRequirements()
        {
            int clueCount = Notebook.Count;
            foreach (QuestionPageModel page in QuestionBook.Pages)
            {
                QuestionPageData def = page.Definition;
                if (def == null)
                {
                    page.SetRequiredCluesMet(true);
                    continue;
                }

                bool met = true;
                if (def.RequiredClueCount > 0 && clueCount < def.RequiredClueCount)
                {
                    met = false;
                }

                if (met && def.RequiredClueIds != null)
                {
                    foreach (string clueId in def.RequiredClueIds)
                    {
                        if (!Notebook.Contains(clueId))
                        {
                            met = false;
                            break;
                        }
                    }
                }

                page.SetRequiredCluesMet(met);
            }
        }

        private void CheckPageCompletionEdges()
        {
            // 快照：阶段可能移除页
            var snapshot = new List<QuestionPageModel>(QuestionBook.Pages);
            foreach (QuestionPageModel page in snapshot)
            {
                if (!QuestionBook.Contains(page.Id))
                {
                    continue;
                }

                if (!page.IsFilled)
                {
                    _completedPageIds.Remove(page.Id);
                    continue;
                }

                if (!_completedPageIds.Add(page.Id))
                {
                    continue;
                }

                QuestionPageCompleted?.Invoke(page.Id, page.IsCorrect);

                if (!string.IsNullOrEmpty(page.Definition.CompletedDialogueId))
                {
                    DialogueRequested?.Invoke(page.Definition.CompletedDialogueId);
                }
            }
        }

        private void SyncFinalPageState()
        {
            QuestionPageModel final = FinalPage;
            bool filled = final != null && final.IsFilled;

            if (filled && !_finalPageWasFilled)
            {
                _finalPageWasFilled = true;
                CaseFilled?.Invoke(final.IsCorrect);

                if (final.IsCorrect
                    && !string.IsNullOrEmpty(_bundle.Case.ClosingDialogueId)
                    && !FlowHasEndingNode())
                {
                    DialogueRequested?.Invoke(_bundle.Case.ClosingDialogueId);
                }
            }
            else if (!filled)
            {
                _finalPageWasFilled = false;
            }
        }

        private bool FlowHasEndingNode()
        {
            if (_bundle.Flow == null || _bundle.Flow.Nodes == null)
            {
                return false;
            }

            foreach (FlowNodeData node in _bundle.Flow.Nodes)
            {
                if (node != null && node.Kind == FlowNodeKind.Ending)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>加问题页（幂等）+ 自动填充 + 事件。insertIndex ≥ 0 时插到该位置（用于插到最前）。</summary>
        private bool AddQuestionPage(string pageId, int insertIndex = -1)
        {
            QuestionPageData def = _bundle.FindQuestionPage(pageId);
            if (def == null)
            {
                AddWarning("问题页不存在：" + pageId);
                return false;
            }

            bool existed = QuestionBook.Contains(pageId);
            QuestionPageModel page = insertIndex >= 0 ? QuestionBook.AddAt(def, insertIndex) : QuestionBook.Add(def);
            if (page == null)
            {
                return false;
            }

            page.AutoFill(id => _bundle.FindCard(id) != null);

            // 新页的线索前置必须立刻算一次。
            // 否则 RequiredCluesMet 还是构造时的默认 true，
            // 而「进度页」（没有格子，只靠线索门槛，比如 Q04）的 IsFilled 只看这个标志，
            // 会导致一进阶段就被判定完成、整个 ST2 被跳过。
            SyncClueRequirements();

            return !existed;
        }
    }
}
