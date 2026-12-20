using System;
using System.Collections.Generic;

namespace CoolingGame.Core
{
    /// <summary>
    /// 一局案件的全部运行时状态：牌桌、场景、流程节点、笔记本、问题页、flag、时间。
    /// 规则全部由数据驱动；表现层只读这里的 API，不写规则。
    ///
    /// 3D 版与旧版的区别：
    /// - 构造只准备起始状态，进入流程节点在 <see cref="Start"/> 里，订阅者不会错过事件；
    /// - 阶段推进由 flow.json 的门控驱动（<see cref="EvaluateFlow"/>），没有 AdvanceStage；
    /// - 任何状态变化之后都跑一次收尾流水线（页完成 → 结案 → 流程推进）。
    /// </summary>
    public sealed partial class CaseSession
    {
        public const int MaxFlowSteps = 64;

        /// <summary>警察局：非跨场景的牌只在这里出现。</summary>
        public const string HomeSceneId = "S00";

        private readonly CaseBundle _bundle;

        private readonly Dictionary<string, CardState> _cards = new Dictionary<string, CardState>(StringComparer.Ordinal);
        private readonly List<CardState> _orderedCards = new List<CardState>();
        private readonly HashSet<string> _flags = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> _warnings = new List<string>();
        private readonly HashSet<string> _completedPageIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _enteredNodeIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _enteredSceneIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _inspectedCardIds = new HashSet<string>(StringComparer.Ordinal);

        private readonly HashSet<string> _shownNewspaperIds = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>最近一次触发过的报纸 ID；跳进度回放后用来恢复提示与阅读目标。</summary>
        private string _lastNewspaperId;

        /// <summary>
        /// 当前流程节点进入之后成功执行过的配方 ID（RecipePerformed 门控用）。
        /// 每次进入新节点清空：阶段 2 提前做掉的 R030 不能把 ST4 直接带过去。
        /// </summary>
        private readonly HashSet<string> _performedRecipeIds = new HashSet<string>(StringComparer.Ordinal);

        private string _currentNodeId;
        private string _currentSceneId;
        private CaseStage _caseStage = CaseStage.None;
        private string _activeDetectiveId;
        private bool _started;
        private bool _ended;
        private bool _enteringNode;
        private bool _evaluatingFlow;
        private bool _finalPageWasFilled;

        public CaseSession(CaseBundle bundle)
        {
            _bundle = bundle ?? throw new ArgumentNullException(nameof(bundle));

            // 「配方是否用过」是每局独立的运行时状态，挂在 RecipeData 上不可能由 JSON 带入；
            // bundle 可能被复用（缓存 / 测试），所以开局统一清零，保证新一局全部是未使用。
            foreach (RecipeData recipe in _bundle.Recipes)
            {
                if (recipe != null)
                {
                    recipe.HasBeenUsed = false;
                }
            }

            Notebook = new NotebookModel();
            QuestionBook = new QuestionBookModel();
            QuestionBook.PageAdded += page =>
            {
                page.Changed += OnPageChanged;
                QuestionPageAdded?.Invoke(page);
            };
            QuestionBook.PageRemoved += page =>
            {
                page.Changed -= OnPageChanged;
                _completedPageIds.Remove(page.Id);
                QuestionPageRemoved?.Invoke(page);
            };

            _currentSceneId = _bundle.Case.StartSceneId;

            if (_bundle.Detectives != null && _bundle.Detectives.Count > 0)
            {
                string starting = _bundle.Case.StartingDetectiveId;
                if (string.IsNullOrEmpty(starting) || _bundle.FindDetective(starting) == null)
                {
                    starting = _bundle.Detectives[0] != null ? _bundle.Detectives[0].Id : null;
                }

                _activeDetectiveId = starting;
            }

            // 开局手牌：正面朝上，自带的线索立刻入本（构造期，没有订阅者）
            foreach (string cardId in _bundle.Case.StartingCardIds ?? new List<string>())
            {
                CardState state = AddCard(cardId, CardZone.Hand, isFaceUp: true);
                if (state != null)
                {
                    RecordCardClue(state);
                }
            }
        }

        // ────────────────────────────────────────────────────────────────
        // 事件
        // ────────────────────────────────────────────────────────────────

        public event Action GameStarted;
        public event Action<CardState> CardArrived;

        /// <summary>桌面清空（ClearCards 节点）：表现层应销毁全部卡的视图。</summary>
        public event Action CardsCleared;

        /// <summary>
        /// 只移除了部分卡（RemoveNonPersonCards 节点）：参数是被移除卡的 ID（按原桌面顺序）。
        /// 表现层不能清空全部，只销毁这些卡的视图。
        /// </summary>
        public event Action<IReadOnlyList<string>> CardsRemoved;

        public event Action<CardState> CardRevealed;
        public event Action<string> CardInspected;
        public event Action<ClueEntry> ClueRecorded;
        public event Action<string> FlagSet;
        public event Action<int> TimeChanged;
        public event Action<ActionResult> ActionResolved;
        public event Action<DetectiveData> DetectiveChanged;
        public event Action<string> SceneChanged;
        public event Action<FlowNodeData> FlowNodeEntered;
        public event Action<CaseStage> CaseStageChanged;
        public event Action<string> NewspaperTriggered;
        public event Action<string> DialogueRequested;
        public event Action<string, bool> QuestionPageCompleted;
        public event Action<QuestionPageModel> QuestionPageAdded;
        public event Action<QuestionPageModel> QuestionPageRemoved;
        public event Action<bool> CaseFilled;

        // ────────────────────────────────────────────────────────────────
        // 数据与派生
        // ────────────────────────────────────────────────────────────────

        public CaseBundle Bundle => _bundle;

        public CaseMeta Case => _bundle.Case;

        public NotebookModel Notebook { get; }

        public QuestionBookModel QuestionBook { get; }

        public QuestionPageModel QuestionPage => QuestionBook.Primary;

        public int TimeSpent { get; private set; }

        public int TimeBudget => _bundle.Case.TimeBudget;

        public string CurrentSceneId => _currentSceneId;

        public string CurrentNodeId => _currentNodeId;

        /// <summary>
        /// 当前案件阶段。进入流程节点时切换（VN01 播放前 = Stage1，播放后 = Stage2，结案 = None）。
        /// 配方只有 RequiredCaseStage 与之相等才可用。
        /// </summary>
        public CaseStage CurrentCaseStage => _caseStage;

        public string ActiveDetectiveId => _activeDetectiveId;

        public DetectiveData ActiveDetective => _bundle.FindDetective(_activeDetectiveId);

        public IReadOnlyList<CardState> Cards => _orderedCards;

        public IReadOnlyList<string> DataWarnings => _warnings;

        public bool IsStarted => _started;

        public bool IsEnded => _ended;

        /// <summary>最近一次触发过的报纸 ID（没有则为 null）。</summary>
        public string LastNewspaperId => _lastNewspaperId;

        /// <summary>结案页（先看最终的，再退到最后一个在册页）。</summary>
        public QuestionPageModel FinalPage
        {
            get
            {
                string id = _bundle.Case.FinalQuestionPageId;
                if (!string.IsNullOrEmpty(id))
                {
                    return QuestionBook.Find(id);
                }

                return QuestionBook.Last;
            }
        }

        public bool IsCaseFilled
        {
            get
            {
                QuestionPageModel page = FinalPage;
                return page != null && page.IsFilled;
            }
        }

        public bool IsCaseSolved
        {
            get
            {
                QuestionPageModel page = FinalPage;
                return page != null && page.IsFilled && page.IsCorrect;
            }
        }

        // ────────────────────────────────────────────────────────────────
        // 启动
        // ────────────────────────────────────────────────────────────────

        /// <summary>进入起点节点。必须先 new → 订阅事件 → Start。</summary>
        public bool Start()
        {
            if (_started)
            {
                return false;
            }

            _started = true;

            FlowNodeData node = _bundle.FindFlowNode(_bundle.Flow != null ? _bundle.Flow.StartNodeId : null);
            if (node != null)
            {
                EnterNode(node);
            }
            else
            {
                AddWarning("没有找到起始流程节点");
            }

            if (!string.IsNullOrEmpty(_bundle.Case.OpeningDialogueId))
            {
                DialogueRequested?.Invoke(_bundle.Case.OpeningDialogueId);
            }

            GameStarted?.Invoke();
            return true;
        }

        public bool SetDetective(string detectiveId)
        {
            if (string.IsNullOrEmpty(detectiveId) || detectiveId == _activeDetectiveId)
            {
                return false;
            }

            DetectiveData detective = _bundle.FindDetective(detectiveId);
            if (detective == null)
            {
                AddWarning("没有这个办案人：" + detectiveId);
                return false;
            }

            _activeDetectiveId = detectiveId;
            DetectiveChanged?.Invoke(detective);
            RunAfterMutation();
            return true;
        }

        /// <summary>
        /// 清空当前办案人选择。玩法层要求“先点办案人，再点主卡”，
        /// 每次行动结束后都要重新点办案人卡，所以这里允许回到未选择状态。
        /// </summary>
        public void ClearDetective()
        {
            if (string.IsNullOrEmpty(_activeDetectiveId))
            {
                return;
            }

            _activeDetectiveId = null;
            DetectiveChanged?.Invoke(null);
            RunAfterMutation();
        }

        // ────────────────────────────────────────────────────────────────
        // 查询
        // ────────────────────────────────────────────────────────────────

        public CardState GetCard(string cardId)
        {
            return !string.IsNullOrEmpty(cardId) && _cards.TryGetValue(cardId, out CardState state)
                ? state
                : null;
        }

        public bool HasFlag(string flag)
        {
            return !string.IsNullOrEmpty(flag) && _flags.Contains(flag);
        }

        public List<CardState> GetUsableCards(CardZone? zone = null)
        {
            var result = new List<CardState>();
            foreach (CardState card in _orderedCards)
            {
                if (!card.IsUsable)
                {
                    continue;
                }

                if (zone.HasValue && card.Zone != zone.Value)
                {
                    continue;
                }

                result.Add(card);
            }

            return result;
        }

        public List<CardState> GetFaceDownCards()
        {
            var result = new List<CardState>();
            foreach (CardState card in _orderedCards)
            {
                if (!card.IsFaceUp && card.Zone != CardZone.Consumed)
                {
                    result.Add(card);
                }
            }

            return result;
        }

        /// <summary>这张卡现在能做什么。顺序固定 Investigate / Talk / Go。</summary>
        public List<ActionOption> GetActions(string cardId)
        {
            var options = new List<ActionOption>();
            CardState card = GetCard(cardId);
            if (card == null || !card.IsUsable)
            {
                return options;
            }

            foreach (ActionKind action in new[] { ActionKind.Investigate, ActionKind.Talk, ActionKind.Go })
            {
                List<RecipeData> recipes = Candidates(card.Definition, action);
                if (recipes.Count == 0)
                {
                    continue;
                }

                int slotCount = 0;
                int minSlotCount = int.MaxValue;
                bool anyAvailable = false;
                bool anyBlocked = false;
                bool anyOtherDetective = false;

                foreach (RecipeData recipe in recipes)
                {
                    int slots = recipe.RequiredContextCardIds?.Count ?? 0;

                    if (!MatchesDetective(recipe))
                    {
                        anyOtherDetective = true;
                        continue;
                    }

                    if (AllFlagsSet(recipe.RequiredFlags))
                    {
                        anyAvailable = true;
                        // 上下限都只统计当前办案人已解锁的配方，避免显示别人的证据槽。
                        slotCount = Math.Max(slotCount, slots);
                        minSlotCount = Math.Min(minSlotCount, slots);
                    }
                    else
                    {
                        anyBlocked = true;
                    }
                }

                if (minSlotCount == int.MaxValue)
                {
                    minSlotCount = slotCount;
                }

                UnavailableReason reason = anyAvailable
                    ? UnavailableReason.None
                    : anyBlocked
                        ? UnavailableReason.MissingPrerequisite
                        : anyOtherDetective
                            ? UnavailableReason.WrongDetective
                            : UnavailableReason.Unknown;

                options.Add(new ActionOption(action, slotCount, minSlotCount, anyAvailable, reason));
            }

            return options;
        }

        /// <summary>
        /// 这组"主卡 + 行动 + 附加卡"到底有没有对应配方（只判能不能配上，不看是否执行过）。
        /// 确认键亮不亮、拖进卡槽的牌对不对，都问它。
        /// </summary>
        public bool HasRecipeFor(string primaryCardId, ActionKind action, IReadOnlyList<string> contextCardIds)
        {
            CardState primary = GetCard(primaryCardId);
            if (IsEnded || primary == null || !primary.IsUsable)
            {
                return false;
            }

            return TryResolveContext(primary, contextCardIds, out var context)
                && Select(primary.Definition, action, context) != null;
        }

        // 拖入预检和实际执行共用，避免背面朝上或已消耗的证据先被收走、确认时才报错。
        private bool TryResolveContext(CardState primary, IReadOnlyList<string> ids, out List<CardState> context)
        {
            context = new List<CardState>(ids?.Count ?? 0);
            if (ids == null) return true;
            foreach (string id in ids)
            {
                if (string.IsNullOrEmpty(id) || id == primary.Id) return false;
                CardState extra = GetCard(id);
                if (extra == null || !extra.IsUsable || context.Contains(extra)) return false;
                context.Add(extra);
            }
            return true;
        }

        // ────────────────────────────────────────────────────────────────
        // 行动
        // ────────────────────────────────────────────────────────────────

        public ActionResult Perform(
            string primaryCardId, ActionKind action, IReadOnlyList<string> contextCardIds = null)
        {
            // 1. 终局后禁止再行动。
            //    不能按 IsCaseFilled 拦：Q05 填满后要先进 ST4（移除旧非人物卡、揭示新卡、等待调查 I13），
            //    真正结案是 ST5 把 IsEnded 置真；按 IsCaseFilled 拦会让 ST4 的 R030 永远做不了。
            if (IsEnded)
            {
                return Fail(ActionFailure.CaseClosed, "案件已经有了结论，无法再行动。");
            }

            // 2. 主卡
            CardState primary = GetCard(primaryCardId);
            if (primary == null || !primary.IsUsable)
            {
                return Fail(ActionFailure.UnknownCard, "这张卡现在无法使用。");
            }

            // 3. 附加卡：空 / 重复 / 自己 / 不存在 / 不可用
            if (!TryResolveContext(primary, contextCardIds, out var context))
            {
                return Fail(ActionFailure.InvalidContextCard, "这个组合里有一张卡用不了。");
            }

            // 4. 选配方
            List<RecipeData> all = Candidates(primary.Definition, action);
            RecipeData best = Select(primary.Definition, action, context);
            if (best == null)
            {
                return ClassifyFailure(all, action, context);
            }

            // 5. 时间
            int cost = Math.Max(0, best.TimeCost);
            if (TimeBudget >= 0 && TimeSpent + cost > TimeBudget)
            {
                return Fail(ActionFailure.NotEnoughTime, "时间来不及了。");
            }

            // ★ 到这里为止没有任何状态改动
            var result = new ActionResult
            {
                PrimaryCardId = primaryCardId,
                Action = action,
                Success = true,
                RecipeId = best.Id,
                OutputNewspaperId = best.OutputNewspaperId,
                TimeCost = cost,
            };

            best.HasBeenUsed = true;

            // 记下「当前节点进入之后成功执行过的配方」，供 RecipePerformed 门控判断。
            // 空产出 / 耗尽主卡的配方同样算成功（R030 空产出、R025 耗尽 I00 都要记录）；
            // 失败路径在上面的校验里都已提前 return，不会误记。
            _performedRecipeIds.Add(best.Id);

            if (best.ShowDialogueIds != null)
            {
                result.ShowDialogueIds.AddRange(best.ShowDialogueIds);
            }

            // 7. 时间
            if (cost > 0)
            {
                TimeSpent += cost;
                TimeChanged?.Invoke(TimeSpent);
            }

            // 8. 报纸
            TriggerNewspaper(best.OutputNewspaperId);

            // 9. flag
            ApplyFlags(best.SetFlags, result);

            // 10. 切场景
            ApplyScene(best.OutputSceneId, result);

            // 11. 线索（来源记行动主卡）
            foreach (string clueId in best.OutputClueIds ?? new List<string>())
            {
                ClueData clue = _bundle.FindClue(clueId);
                if (clue == null)
                {
                    AddWarning("配方 " + best.Id + " 产出了不存在的线索：" + clueId);
                    continue;
                }

                ClueEntry entry = Notebook.AddClue(clue, primary.Id, primary.Definition.DisplayName);
                if (entry != null)
                {
                    result.NewClues.Add(entry);
                    ClueRecorded?.Invoke(entry);
                }
            }

            // 12. 产卡（普通卡背面朝上；地点卡直接正面展示）
            foreach (string cardId in best.OutputCardIds ?? new List<string>())
            {
                CardData cardDefinition = _bundle.FindCard(cardId);
                bool faceUp = cardDefinition != null && cardDefinition.Category == CardCategory.Location;
                CardState arrived = AddCard(cardId, CardZone.Board, isFaceUp: faceUp);
                if (arrived == null)
                {
                    continue;
                }

                result.ArrivedCards.Add(arrived);
                CardArrived?.Invoke(arrived);
            }

            // 13. 解锁问题页
            foreach (string pageId in best.OutputQuestionPageIds ?? new List<string>())
            {
                AddQuestionPage(pageId);
            }

            // 14. 消耗卡（主卡 / 附加卡都行）
            ConsumeCards(best, primary, context, result);

            // 15. 提示
            result.Message = BuildSuccessMessage(result);

            // 16. 通知
            ActionResolved?.Invoke(result);

            // 17. 收尾：页完成 → 结案 → 流程推进
            RunAfterMutation();

            return result;
        }

        public bool Reveal(string cardId)
        {
            CardState card = GetCard(cardId);
            if (card == null || card.IsFaceUp || card.Zone == CardZone.Consumed)
            {
                return false;
            }

            card.IsFaceUp = true;
            card.IsNew = false;
            RecordCardClue(card);
            CardRevealed?.Invoke(card);
            RunAfterMutation();
            return true;
        }

        public int RevealAllNew()
        {
            var pending = new List<CardState>(GetFaceDownCards());
            int count = 0;
            foreach (CardState card in pending)
            {
                if (Reveal(card.Id))
                {
                    count++;
                }
            }

            return count;
        }

        public bool Inspect(string cardId)
        {
            CardState card = GetCard(cardId);
            if (card == null || !card.IsFaceUp || card.Zone == CardZone.Consumed)
            {
                return false;
            }

            if (!_inspectedCardIds.Add(cardId))
            {
                return false;
            }

            CardInspected?.Invoke(cardId);
            RunAfterMutation();
            return true;
        }

        public bool MoveCardToZone(string cardId, CardZone zone)
        {
            CardState card = GetCard(cardId);
            if (card == null || card.Zone == zone || card.Zone == CardZone.Consumed)
            {
                return false;
            }

            card.Zone = zone;
            RunAfterMutation();
            return true;
        }

        // ────────────────────────────────────────────────────────────────
        // 配方匹配
        // ────────────────────────────────────────────────────────────────

        private List<RecipeData> Candidates(CardData primary, ActionKind action)
        {
            var result = new List<RecipeData>();
            foreach (RecipeData recipe in _bundle.Recipes)
            {
                if (recipe == null || recipe.Action != action || !MatchesPrimary(recipe, primary))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(recipe.RequiredSceneId) && recipe.RequiredSceneId != _currentSceneId)
                {
                    continue;
                }

                // 阶段不合 = 这条配方此刻不存在；没填阶段（None）永远不可用
                if (recipe.RequiredCaseStage == CaseStage.None || recipe.RequiredCaseStage != _caseStage)
                {
                    continue;
                }

                result.Add(recipe);
            }

            return result;
        }

        private static bool MatchesPrimary(RecipeData recipe, CardData card)
        {
            if (card == null)
            {
                return false;
            }

            return string.IsNullOrEmpty(recipe.PrimaryCardId) || recipe.PrimaryCardId == card.Id;
        }

        private RecipeData Select(CardData primary, ActionKind action, List<CardState> context)
        {
            List<RecipeData> all = Candidates(primary, action);
            RecipeData best = null;
            int bestScore = int.MinValue;

            foreach (RecipeData recipe in all)
            {
                if (!MatchesDetective(recipe))
                {
                    continue;
                }

                List<string> required = recipe.RequiredContextCardIds ?? new List<string>();
                if (required.Count != context.Count)
                {
                    continue;
                }

                if (!SetEquals(required, context))
                {
                    continue;
                }

                if (!AllFlagsSet(recipe.RequiredFlags))
                {
                    continue;
                }

                int score = recipe.Specificity;

                // 同样匹配的配方里，优先选还没执行过的。
                // 否则「交谈 P02」这类同一张卡的多条配方会永远选第一条（R020），
                // 后面的 R028（产出 I13）永远轮不到，ST2 就卡死了。
                if (!recipe.HasBeenUsed)
                {
                    score += 100;
                }

                if (best == null || score > bestScore)
                {
                    best = recipe;
                    bestScore = score;
                }
            }

            return best;
        }

        private ActionResult ClassifyFailure(List<RecipeData> all, ActionKind action, List<CardState> context)
        {
            if (all.Count == 0)
            {
                return Fail(ActionFailure.NoMatchingRecipe, "这样似乎行不通。");
            }

            bool wrongDetective = false;
            bool flagBlocked = false;

            foreach (RecipeData recipe in all)
            {
                List<string> required = recipe.RequiredContextCardIds ?? new List<string>();
                if (required.Count != context.Count || !SetEquals(required, context))
                {
                    continue;
                }

                if (!MatchesDetective(recipe))
                {
                    wrongDetective = true;
                }
                else if (!AllFlagsSet(recipe.RequiredFlags))
                {
                    flagBlocked = true;
                }
            }

            if (flagBlocked)
            {
                return Fail(ActionFailure.BlockedByFlags, "现在还查不到这一步，得先弄清楚别的事情。");
            }

            if (wrongDetective)
            {
                return Fail(ActionFailure.WrongDetective, "这件事得换个办案人来做。");
            }

            return Fail(ActionFailure.MissingContextCards, "这个组合还缺一张卡，或者放错了卡。");
        }

        private static bool SetEquals(List<string> required, List<CardState> context)
        {
            var remaining = new HashSet<string>(required, StringComparer.Ordinal);
            foreach (CardState card in context)
            {
                if (!remaining.Remove(card.Id))
                {
                    return false;
                }
            }

            return remaining.Count == 0;
        }

        private bool MatchesDetective(RecipeData recipe)
        {
            return string.IsNullOrEmpty(recipe.RequiredDetectiveId)
                   || recipe.RequiredDetectiveId == _activeDetectiveId;
        }

        private bool AllFlagsSet(List<string> flags)
        {
            if (flags == null)
            {
                return true;
            }

            foreach (string flag in flags)
            {
                if (!string.IsNullOrEmpty(flag) && !_flags.Contains(flag))
                {
                    return false;
                }
            }

            return true;
        }

        // ────────────────────────────────────────────────────────────────
        // 状态变更小工具
        // ────────────────────────────────────────────────────────────────

        private CardState AddCard(string cardId, CardZone zone, bool isFaceUp)
        {
            if (string.IsNullOrEmpty(cardId))
            {
                return null;
            }

            if (_cards.TryGetValue(cardId, out CardState existing))
            {
                // 幂等：已经拥有且还在场就不再发一次（ST1 和 case.json 都发 I00）。
                if (existing.Zone != CardZone.Consumed)
                {
                    return null;
                }

                // 已经收起 / 消耗的旧卡被重新发放（例如 P02 在 ST3 切回警局时被收起，
                // ST4 又要求它重新出现）：视为在当前场景重新放回桌面，清掉收起标记；
                // 返回状态让调用方照常触发 CardArrived，表现层复用已有视图重新显形。
                // 本节点新发的 I12/I13 在 RemoveNonPersonCards 之后才 AddCard，不会走到这里。
                existing.Zone = zone;
                existing.IsFaceUp = isFaceUp;
                existing.IsNew = !isFaceUp;
                existing.IsParked = false;
                existing.AcquiredSceneId = _currentSceneId;
                return existing;
            }

            CardData definition = _bundle.FindCard(cardId);
            if (definition == null)
            {
                AddWarning("卡牌定义不存在：" + cardId);
                return null;
            }

            var state = new CardState(definition, zone, isFaceUp)
            {
                IsNew = !isFaceUp,
                AcquiredSceneId = _currentSceneId,
            };
            _cards[cardId] = state;
            _orderedCards.Add(state);
            return state;
        }

        private void RecordCardClue(CardState card)
        {
            if (card == null || string.IsNullOrEmpty(card.Definition.ClueId))
            {
                return;
            }

            ClueData clue = _bundle.FindClue(card.Definition.ClueId);
            if (clue == null)
            {
                AddWarning("卡牌「" + card.Id + "」引用了不存在的线索：" + card.Definition.ClueId);
                return;
            }

            ClueEntry entry = Notebook.AddClue(clue, card.Id, card.Definition.DisplayName);
            if (entry != null)
            {
                ClueRecorded?.Invoke(entry);
            }
        }

        private void ApplyFlags(List<string> flags, ActionResult result)
        {
            if (flags == null)
            {
                return;
            }

            foreach (string flag in flags)
            {
                if (string.IsNullOrEmpty(flag) || !_flags.Add(flag))
                {
                    continue;
                }

                result?.NewFlags.Add(flag);
                FlagSet?.Invoke(flag);
            }
        }

        private void ApplyScene(string sceneId, ActionResult result)
        {
            if (string.IsNullOrEmpty(sceneId) || sceneId == _currentSceneId)
            {
                return;
            }

            _currentSceneId = sceneId;
            _enteredSceneIds.Add(sceneId);

            // 案卷留在警局：切去别的地点时，非跨场景的牌先收起；
            // 回到 S00（警察局）再原样放回桌面。
            ParkOrRestoreCards(sceneId);

            if (result != null)
            {
                result.SceneId = sceneId;
            }

            SceneChanged?.Invoke(sceneId);
        }

        private void ParkOrRestoreCards(string sceneId)
        {
            bool home = sceneId == HomeSceneId;

            foreach (CardState card in _cards.Values)
            {
                if (card.Definition.CrossScene)
                {
                    continue;
                }

                // 地点牌和别的牌一样遵守「不跨场景」：在哪个场景拿到就属于哪个场景。
                // （车票在用掉后由配方的被消耗卡牌 ID 收走，不靠地点牌特判隐藏。）

                // 这张卡属于当前场景吗（在警局拿的属于警局，在现场拿的属于那个现场）
                bool belongsHere = card.AcquiredSceneId == sceneId
                                   || (home && string.IsNullOrEmpty(card.AcquiredSceneId));

                if (belongsHere)
                {
                    // 回到它的场景 → 放回桌面
                    if (card.IsParked)
                    {
                        card.IsParked = false;
                        card.Zone = CardZone.Board;
                    }
                }
                else if (card.Zone == CardZone.Board || card.Zone == CardZone.Hand)
                {
                    // 不属于这里 → 收起，回到它自己的场景再出现
                    card.IsParked = true;
                    card.Zone = CardZone.Consumed;
                }
            }
        }

        private void TriggerNewspaper(string newspaperId)
        {
            if (string.IsNullOrEmpty(newspaperId) || !_shownNewspaperIds.Add(newspaperId))
            {
                return;
            }

            _lastNewspaperId = newspaperId;

            if (_bundle.FindNewspaper(newspaperId) == null)
            {
                // 数据里没有这张报纸：静默跳过
                return;
            }

            NewspaperTriggered?.Invoke(newspaperId);
        }

        private void ConsumeCards(RecipeData recipe, CardState primary, List<CardState> context, ActionResult result)
        {
            // 新字段：任意卡（含主卡）
            if (recipe.ConsumedCardIds != null)
            {
                foreach (string cardId in recipe.ConsumedCardIds)
                {
                    CardState card = GetCard(cardId);
                    // 被收起（停放）的牌 Zone 也是 Consumed，但它是可还原的寄存牌，不是已消耗的牌。
                    if (card == null || (card.Zone == CardZone.Consumed && !card.IsParked))
                    {
                        continue;
                    }

                    // 消耗掉的牌不能再被换场时的 ParkOrRestoreCards 当成「寄存在别处的牌」还原。
                    card.Zone = CardZone.Consumed;
                    card.IsParked = false;
                    card.IsNew = false;
                    result.ConsumedCardIds.Add(card.Id);
                }
            }

            // 旧字段：吃掉附加卡
            if (recipe.ConsumeContextCards)
            {
                foreach (CardState card in context)
                {
                    if (card.Zone == CardZone.Consumed && !card.IsParked)
                    {
                        continue;
                    }

                    card.Zone = CardZone.Consumed;
                    card.IsParked = false;
                    card.IsNew = false;
                    result.ConsumedCardIds.Add(card.Id);
                }
            }
        }

        private void ClearCards()
        {
            if (_cards.Count == 0)
            {
                return;
            }

            _cards.Clear();
            _orderedCards.Clear();
            CardsCleared?.Invoke();
        }

        /// <summary>
        /// 移除当前会话里所有非人物卡（地点 / 物品，含已收起的旧卡与占位卡）。
        /// 人物卡与 _orderedCards 的相对顺序保持不变；被移除卡的 ID 通过 CardsRemoved 通知表现层。
        /// </summary>
        private void RemoveNonPersonCards()
        {
            var removedIds = new List<string>();
            for (int i = _orderedCards.Count - 1; i >= 0; i--)
            {
                CardState card = _orderedCards[i];
                if (card == null || card.Definition == null || card.Definition.Category == CardCategory.Person)
                {
                    continue;
                }

                _orderedCards.RemoveAt(i);
                _cards.Remove(card.Id);
                card.Zone = CardZone.Consumed;
                card.IsParked = false;
                removedIds.Add(card.Id);
            }

            if (removedIds.Count == 0)
            {
                return;
            }

            removedIds.Reverse(); // 按原桌面顺序通知
            CardsRemoved?.Invoke(removedIds);
        }

        /// <summary>
        /// 移除当前会话里所有被收起的卡（别的场景拿到的非跨场景卡）。
        /// 用于剧情换场景时把现场卡彻底清掉；跨场景卡不受影响。
        /// </summary>
        private void RemoveParkedCards()
        {
            var removedIds = new List<string>();
            for (int i = _orderedCards.Count - 1; i >= 0; i--)
            {
                CardState card = _orderedCards[i];
                if (card == null || !card.IsParked)
                {
                    continue;
                }

                _orderedCards.RemoveAt(i);
                _cards.Remove(card.Id);
                card.Zone = CardZone.Consumed;
                card.IsParked = false;
                removedIds.Add(card.Id);
            }

            if (removedIds.Count == 0)
            {
                return;
            }

            removedIds.Reverse();
            CardsRemoved?.Invoke(removedIds);
        }

        private void AddWarning(string message)
        {
            if (!string.IsNullOrEmpty(message) && !_warnings.Contains(message))
            {
                _warnings.Add(message);
            }
        }

        private static ActionResult Fail(ActionFailure failure, string message)
        {
            return ActionResult.Fail(failure, message);
        }

        private static string BuildSuccessMessage(ActionResult result)
        {
            if (result.NewClues.Count > 0 && result.ArrivedCards.Count > 0)
            {
                return "行动有了结果。";
            }

            if (result.NewClues.Count > 0)
            {
                return "发现了新的线索。";
            }

            if (result.ArrivedCards.Count > 0)
            {
                return "多了几张新卡。";
            }

            return "这次行动没有新的发现。";
        }

        private void OnPageChanged()
        {
            // 页内部变化（玩家填答案）也要走收尾流水线
        }
    }
}
