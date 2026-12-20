using System.Collections.Generic;

namespace CoolingGame.Core
{
    /// <summary>流程节点与门控。</summary>
    public sealed partial class CaseSession
    {
        private string _pendingCardGrantNodeId;

        /// <summary>进入节点时记下、但还没等到开场对白播完的待发牌。</summary>
        public bool HasPendingCardGrants => !string.IsNullOrEmpty(_pendingCardGrantNodeId);

        // ────────────────────────────────────────────────────────────────
        // 门控（纯查询，绝不改状态）
        // ────────────────────────────────────────────────────────────────

        public bool GateHolds(Gate gate)
        {
            if (gate == null)
            {
                return true;
            }

            switch (gate.Kind)
            {
                case GateKind.QuestionPageCompleted:
                {
                    QuestionPageModel page = QuestionBook.Find(gate.TargetId);
                    return page != null && page.IsFilled;
                }

                case GateKind.FlagSet:
                    return !string.IsNullOrEmpty(gate.TargetId) && _flags.Contains(gate.TargetId);

                case GateKind.ClueRecorded:
                    return Notebook.Contains(gate.TargetId);

                case GateKind.CardOnDesk:
                {
                    CardState card = GetCard(gate.TargetId);
                    return card != null && card.Zone != CardZone.Consumed;
                }

                case GateKind.CardInspected:
                    return !string.IsNullOrEmpty(gate.TargetId) && _inspectedCardIds.Contains(gate.TargetId);

                case GateKind.SceneIs:
                    return !string.IsNullOrEmpty(gate.TargetId) && gate.TargetId == _currentSceneId;

                case GateKind.SceneEntered:
                    return !string.IsNullOrEmpty(gate.TargetId) && _enteredSceneIds.Contains(gate.TargetId);

                case GateKind.ClueCount:
                    return Notebook.Count >= System.Math.Max(1, gate.Count);

                case GateKind.RecipePerformed:
                    // 只看「当前节点进入之后」是否成功执行过该配方（进入新节点时清空）。
                    return !string.IsNullOrEmpty(gate.TargetId) && _performedRecipeIds.Contains(gate.TargetId);

                default:
                    return false;
            }
        }

        public bool AllGatesHold(IReadOnlyList<Gate> gates)
        {
            if (gates == null)
            {
                return true;
            }

            foreach (Gate gate in gates)
            {
                if (!GateHolds(gate))
                {
                    return false;
                }
            }

            return true;
        }

        // ────────────────────────────────────────────────────────────────
        // 进入节点
        // ────────────────────────────────────────────────────────────────

        private bool EnterNode(FlowNodeData node)
        {
            if (node == null)
            {
                return false;
            }

            if (_enteredNodeIds.Contains(node.Id))
            {
                AddWarning("流程节点重复进入被忽略：" + node.Id);
                return false;
            }

            if (_enteringNode)
            {
                return false;
            }

            _enteringNode = true;
            try
            {
                // 上一个节点还有延迟发牌没被表现层释放：先补发，避免牌永久丢失。
                if (HasPendingCardGrants)
                {
                    AddWarning("进入 " + node.Id + " 前补发上一个节点尚未释放的延迟发牌：" + _pendingCardGrantNodeId);
                    FlushPendingCardGrants();
                }

                _enteredNodeIds.Add(node.Id);
                _currentNodeId = node.Id;

                // 0. 新节点重新开始记录「本节点内成功执行过的配方」：
                //    阶段 2 提前做掉的 R030 不能把 ST4 直接带过去，必须在 ST4 里重做一次。
                _performedRecipeIds.Clear();

                // 0.5 阶段随节点切换（VN01 播放前 = Stage1，播放后 = Stage2，结案 = None）
                if (node.CaseStage != _caseStage)
                {
                    _caseStage = node.CaseStage;
                    CaseStageChanged?.Invoke(_caseStage);
                }

                // 1. 清桌面
                if (node.ClearCards)
                {
                    ClearCards();
                }

                // 2. 切场景
                ApplyScene(node.SwitchToSceneId, null);

                // 3. 移除页（先删后加）
                foreach (string pageId in node.RemoveQuestionPageIds ?? new List<string>())
                {
                    if (!QuestionBook.Remove(pageId))
                    {
                        AddWarning("要移除的问题页不在场：" + pageId);
                    }
                }

                // 4. 加页 + 自动填充
                //    AddQuestionPagesToFront = true 时按给定顺序插到最前（第一页即成为 Primary）；
                //    否则追加到末尾。已经存在的页保持原位（幂等）。
                bool toFront = node.AddQuestionPagesToFront;
                int frontIndex = 0;
                foreach (string pageId in node.AddQuestionPageIds ?? new List<string>())
                {
                    if (toFront)
                    {
                        AddQuestionPage(pageId, frontIndex);
                        frontIndex++;
                    }
                    else
                    {
                        AddQuestionPage(pageId);
                    }
                }

                // 4.5 先清掉旧的非人物卡（地点 / 物品，含已收起与占位卡），人物卡保留。
                //     必须在发牌之前：本节点新发的 I12 / I13 也是物品卡，不能被误删。
                if (node.RemoveNonPersonCards)
                {
                    RemoveNonPersonCards();
                }

                // 5. 发牌（正面朝上）。标了 GrantCardsAfterEnterDialogue 的节点先跳过，
                //    等表现层把开场对白播完再调 ReleaseDeferredCardGrants()。
                if (node.GrantCardsAfterEnterDialogue
                    && !string.IsNullOrEmpty(node.EnterDialogueId)
                    && node.GrantCardIds != null
                    && node.GrantCardIds.Count > 0)
                {
                    _pendingCardGrantNodeId = node.Id;
                }
                else
                {
                    GrantNodeCards(node);
                }

                // 6. flag
                ApplyFlags(node.SetFlags, null);

                // 7. 进入剧情
                if (!string.IsNullOrEmpty(node.EnterDialogueId))
                {
                    DialogueRequested?.Invoke(node.EnterDialogueId);
                }

                // 8. 进入报纸
                TriggerNewspaper(node.EnterNewspaperId);

                // 9. 终局
                if (node.Kind == FlowNodeKind.Ending)
                {
                    _ended = true;
                }

                // 10. 通知表现层
                FlowNodeEntered?.Invoke(node);

                // 11. 让本轮新增 / 自动填充的页也能立刻判定（不重复推进流程）
                RunAfterMutation();
            }
            finally
            {
                _enteringNode = false;
            }

            return true;
        }

        private void GrantNodeCards(FlowNodeData node)
        {
            foreach (string cardId in node.GrantCardIds ?? new List<string>())
            {
                CardState state = AddCard(cardId, CardZone.Board, isFaceUp: true);
                if (state == null)
                {
                    continue;
                }

                RecordCardClue(state);
                CardArrived?.Invoke(state);
            }
        }

        /// <summary>把待发牌标记清掉并发牌，不推进流程。返回是否确实有待发牌。</summary>
        private bool FlushPendingCardGrants()
        {
            if (string.IsNullOrEmpty(_pendingCardGrantNodeId))
            {
                return false;
            }

            string nodeId = _pendingCardGrantNodeId;
            _pendingCardGrantNodeId = null;
            FlowNodeData node = _bundle.FindFlowNode(nodeId);
            if (node == null)
            {
                AddWarning("延迟发牌的流程节点不存在：" + nodeId);
                return false;
            }

            GrantNodeCards(node);
            return true;
        }

        /// <summary>
        /// 表现层确认该节点的开场对白已经播完（含同一批排队的后续对白）后调用。
        /// 发放被 GrantCardsAfterEnterDialogue 延迟的牌，并让本轮新牌触发一次流程条件检查。
        /// 幂等：没有待发牌时返回 false。
        /// </summary>
        public bool ReleaseDeferredCardGrants()
        {
            if (!FlushPendingCardGrants())
            {
                return false;
            }

            RunAfterMutation();
            return true;
        }

        // ────────────────────────────────────────────────────────────────
        // 推进
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// 门控满足就进入下一个节点，可能连锁进多个。幂等 + 重入保护 + 步数上限。
        /// </summary>
        public void EvaluateFlow()
        {
            if (_evaluatingFlow)
            {
                return;
            }

            _evaluatingFlow = true;
            try
            {
                int step = 0;
                while (step < MaxFlowSteps)
                {
                    step++;

                    FlowNodeData node = _bundle.FindFlowNode(_currentNodeId);
                    if (node == null)
                    {
                        break;
                    }

                    Gate gate = node.CompletedGate;
                    if (gate == null || !GateHolds(gate))
                    {
                        break;
                    }

                    // 条件满足：先播「离开前」的演出，再看下一节点能不能进
                    if (string.IsNullOrEmpty(node.NextNodeId))
                    {
                        TriggerNewspaper(node.CompletedNewspaperId);
                        if (!string.IsNullOrEmpty(node.CompletedDialogueId))
                        {
                            DialogueRequested?.Invoke(node.CompletedDialogueId);
                        }

                        if (node.Kind != FlowNodeKind.Ending)
                        {
                            AddWarning("节点 " + node.Id + " 没有 NextNodeId，被当作终局");
                        }

                        break;
                    }

                    FlowNodeData next = _bundle.FindFlowNode(node.NextNodeId);
                    if (next == null)
                    {
                        AddWarning("NextNodeId 指向不存在的节点：" + node.NextNodeId);
                        break;
                    }

                    if (!AllGatesHold(next.EnterGates))
                    {
                        break;
                    }

                    TriggerNewspaper(node.CompletedNewspaperId);
                    if (!string.IsNullOrEmpty(node.CompletedDialogueId))
                    {
                        DialogueRequested?.Invoke(node.CompletedDialogueId);
                    }

                    EnterNode(next);
                }

                if (step >= MaxFlowSteps)
                {
                    AddWarning("流程推进超过上限，疑似环");
                }
            }
            finally
            {
                _evaluatingFlow = false;
            }
        }
    }
}
