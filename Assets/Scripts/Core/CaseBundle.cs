using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CoolingGame.Core
{
    public enum IssueSeverity
    {
        Error,
        Warning,
    }

    /// <summary>一条内容校验问题。Code 与《数据契约.md》§7 的码表对应。</summary>
    public sealed class ContentIssue
    {
        public IssueSeverity Severity;
        public string Code;
        public string Where;
        public string Message;

        public override string ToString()
        {
            return "[" + (Severity == IssueSeverity.Error ? "错误" : "警告") + "] " + Code
                   + (string.IsNullOrEmpty(Where) ? "" : " @" + Where) + " — " + Message;
        }
    }

    /// <summary>
    /// 一个案件的全部静态数据，由 Chapter1 目录下 9 个 JSON 组装而成。
    /// 表现层只读这张表；规则判定在 CaseSession。本类不认识 Unity。
    /// </summary>
    public sealed class CaseBundle
    {
        public CaseMeta Case = new CaseMeta();
        public List<CardData> Cards = new List<CardData>();
        public List<ClueData> Clues = new List<ClueData>();
        public List<SceneData> Scenes = new List<SceneData>();
        public List<DetectiveData> Detectives = new List<DetectiveData>();
        public List<DialogueScript> Dialogues = new List<DialogueScript>();
        public List<NewspaperData> Newspapers = new List<NewspaperData>();
        public List<RecipeData> Recipes = new List<RecipeData>();
        public List<QuestionPageData> QuestionPages = new List<QuestionPageData>();
        public FlowData Flow = new FlowData();

        private Dictionary<string, CardData> _cardIndex;
        private Dictionary<string, ClueData> _clueIndex;
        private Dictionary<string, SceneData> _sceneIndex;
        private Dictionary<string, DetectiveData> _detectiveIndex;
        private Dictionary<string, DialogueScript> _dialogueIndex;
        private Dictionary<string, NewspaperData> _newspaperIndex;
        private Dictionary<string, RecipeData> _recipeIndex;
        private Dictionary<string, QuestionPageData> _pageIndex;
        private Dictionary<string, FlowNodeData> _flowIndex;

        /// <summary>丢掉所有索引。数据在加载后不应再改，改了要调它。</summary>
        public void Invalidate()
        {
            _cardIndex = null;
            _clueIndex = null;
            _sceneIndex = null;
            _detectiveIndex = null;
            _dialogueIndex = null;
            _newspaperIndex = null;
            _recipeIndex = null;
            _pageIndex = null;
            _flowIndex = null;
        }

        public CardData FindCard(string id)
        {
            return Find(_cardIndex ??= Build(Cards, c => c.Id), id);
        }

        public ClueData FindClue(string id)
        {
            return Find(_clueIndex ??= Build(Clues, c => c.Id), id);
        }

        public SceneData FindScene(string id)
        {
            return Find(_sceneIndex ??= Build(Scenes, s => s.Id), id);
        }

        public DetectiveData FindDetective(string id)
        {
            return Find(_detectiveIndex ??= Build(Detectives, d => d.Id), id);
        }

        public DialogueScript FindDialogue(string id)
        {
            return Find(_dialogueIndex ??= Build(Dialogues, d => d.Id), id);
        }

        public NewspaperData FindNewspaper(string id)
        {
            return Find(_newspaperIndex ??= Build(Newspapers, n => n.Id), id);
        }

        public RecipeData FindRecipe(string id)
        {
            return Find(_recipeIndex ??= Build(Recipes, r => r.Id), id);
        }

        public QuestionPageData FindQuestionPage(string id)
        {
            return Find(_pageIndex ??= Build(QuestionPages, p => p.Id), id);
        }

        public FlowNodeData FindFlowNode(string id)
        {
            return Find(_flowIndex ??= Build(Flow != null ? Flow.Nodes : null, n => n.Id), id);
        }

        /// <summary>
        /// 卡 / 场景 / 办案人的显示名统一从这里取（契约 §3.0：一条事实只存一份）。
        /// 场景与办案人自己表里不存 DisplayName。
        /// </summary>
        public string DisplayNameOf(string cardId)
        {
            CardData card = FindCard(cardId);
            return card != null ? card.DisplayName : cardId;
        }

        /// <summary>某条线索的所有来源配方（可能多条）。</summary>
        public List<RecipeData> RecipesProducingClue(string clueId)
        {
            var result = new List<RecipeData>();
            foreach (RecipeData recipe in Recipes)
            {
                if (recipe != null && recipe.OutputClueIds != null && recipe.OutputClueIds.Contains(clueId))
                {
                    result.Add(recipe);
                }
            }

            return result;
        }

        private static Dictionary<string, T> Build<T>(List<T> list, Func<T, string> key)
        {
            var map = new Dictionary<string, T>(StringComparer.Ordinal);
            if (list == null)
            {
                return map;
            }

            foreach (T item in list)
            {
                if (item == null)
                {
                    continue;
                }

                string id = key(item);
                if (!string.IsNullOrEmpty(id) && !map.ContainsKey(id))
                {
                    map[id] = item;
                }
            }

            return map;
        }

        private static T Find<T>(Dictionary<string, T> map, string id) where T : class
        {
            if (string.IsNullOrEmpty(id) || map == null)
            {
                return null;
            }

            return map.TryGetValue(id, out T value) ? value : null;
        }

        // ────────────────────────────────────────────────────────────────
        // 校验（契约 §7）。与 Python 侧 validate_bundle() 同语义。
        // ────────────────────────────────────────────────────────────────

        // 允许 ST 后缀：同一张卡在不同阶段需要拆成不同 ID 时用（例如 I00 与 I00ST3 卡面相同）
        private static readonly Regex CardIdPattern =
            new Regex(@"^(S\d{2}|I\d{2}|MP\d{2}|P\d{2}|SP\d{2})(ST\d+)?$", RegexOptions.Compiled);

        private static readonly Regex ClueIdPattern = new Regex(@"^C\d{2}$", RegexOptions.Compiled);
        private static readonly Regex PageIdPattern = new Regex(@"^Q\d{2}$", RegexOptions.Compiled);
        private static readonly Regex DialogueIdPattern = new Regex(@"^VN\d{2}$", RegexOptions.Compiled);
        private static readonly Regex NewspaperIdPattern = new Regex(@"^N\d{2}$", RegexOptions.Compiled);
        private static readonly Regex StageIdPattern = new Regex(@"^ST\d+$", RegexOptions.Compiled);
        private static readonly Regex RecipeIdPattern = new Regex(@"^R\d{3}$", RegexOptions.Compiled);

        /// <summary>跑全部静态校验。错误会阻断保存，警告只提示。</summary>
        public List<ContentIssue> Validate()
        {
            Invalidate();
            var issues = new List<ContentIssue>();

            CheckIds(issues);
            CheckReferences(issues);
            CheckRecipes(issues);
            CheckQuestionPages(issues);
            CheckFlow(issues);
            CheckWarnings(issues);

            return issues;
        }

        /// <summary>只跑错误级校验，有错误就抛，消息里带全部问题。</summary>
        public void ValidateOrThrow()
        {
            List<ContentIssue> issues = Validate();
            var errors = issues.FindAll(i => i.Severity == IssueSeverity.Error);
            if (errors.Count == 0)
            {
                return;
            }

            var sb = new System.Text.StringBuilder();
            sb.Append("案件数据有 ").Append(errors.Count).Append(" 个错误：");
            foreach (ContentIssue issue in errors)
            {
                sb.Append('\n').Append(issue);
            }

            throw new InvalidOperationException(sb.ToString());
        }

        public bool HasErrors(List<ContentIssue> issues)
        {
            return issues.Exists(i => i.Severity == IssueSeverity.Error);
        }

        private void CheckIds(List<ContentIssue> issues)
        {
            DuplicateIds(Cards, c => c.Id, "cards", issues);
            DuplicateIds(Clues, c => c.Id, "clues", issues);
            DuplicateIds(Scenes, s => s.Id, "scenes", issues);
            DuplicateIds(Detectives, d => d.Id, "detectives", issues);
            DuplicateIds(Dialogues, d => d.Id, "dialogues", issues);
            DuplicateIds(Newspapers, n => n.Id, "newspapers", issues);
            DuplicateIds(Recipes, r => r.Id, "recipes", issues);
            DuplicateIds(QuestionPages, p => p.Id, "questionPages", issues);
            DuplicateIds(Flow != null ? Flow.Nodes : null, n => n.Id, "flow", issues);

            foreach (CardData card in Cards)
            {
                if (card == null)
                {
                    continue;
                }

                if (!CardIdPattern.IsMatch(card.Id ?? ""))
                {
                    issues.Add(Error("id-format", "cards/" + card.Id, "卡牌 ID 不符合前缀规则（S/I/MP/P/SP + 两位数字，可带 ST 阶段后缀）"));
                }
            }

            foreach (ClueData clue in Clues)
            {
                if (clue != null && !ClueIdPattern.IsMatch(clue.Id ?? ""))
                {
                    issues.Add(Error("id-format", "clues/" + clue.Id, "线索 ID 必须是 C + 两位数字"));
                }
            }

            foreach (QuestionPageData page in QuestionPages)
            {
                if (page != null && !PageIdPattern.IsMatch(page.Id ?? ""))
                {
                    issues.Add(Error("id-format", "questionPages/" + page.Id, "问题页 ID 必须是 Q + 两位数字"));
                }
            }

            foreach (DialogueScript dialogue in Dialogues)
            {
                if (dialogue != null && !DialogueIdPattern.IsMatch(dialogue.Id ?? ""))
                {
                    issues.Add(Error("id-format", "dialogues/" + dialogue.Id, "剧情 ID 必须是 VN + 两位数字"));
                }
            }

            foreach (NewspaperData newspaper in Newspapers)
            {
                if (newspaper != null && !NewspaperIdPattern.IsMatch(newspaper.Id ?? ""))
                {
                    issues.Add(Error("id-format", "newspapers/" + newspaper.Id, "报纸 ID 必须是 N + 两位数字"));
                }
            }

            foreach (RecipeData recipe in Recipes)
            {
                if (recipe != null && !RecipeIdPattern.IsMatch(recipe.Id ?? ""))
                {
                    issues.Add(Error("id-format", "recipes/" + recipe.Id, "配方 ID 必须是 R + 三位数字"));
                }
            }

            if (Flow != null && Flow.Nodes != null)
            {
                foreach (FlowNodeData node in Flow.Nodes)
                {
                    if (node != null && !StageIdPattern.IsMatch(node.Id ?? ""))
                    {
                        issues.Add(Error("id-format", "flow/" + node.Id, "阶段节点 ID 必须是 ST + 数字"));
                    }
                }
            }
        }

        private static void DuplicateIds<T>(List<T> list, Func<T, string> key, string table, List<ContentIssue> issues)
        {
            if (list == null)
            {
                return;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (T item in list)
            {
                if (item == null)
                {
                    continue;
                }

                string id = key(item);
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                if (!seen.Add(id))
                {
                    issues.Add(new ContentIssue
                    {
                        Severity = IssueSeverity.Error,
                        Code = "duplicate-id",
                        Where = table + "/" + id,
                        Message = "同一张表里 ID 重复",
                    });
                }
            }
        }

        private void CheckReferences(List<ContentIssue> issues)
        {
            CaseMeta meta = Case;
            if (meta != null)
            {
                RefsCards(issues, "case/StartingCardIds", meta.StartingCardIds);
                RefScene(issues, "case/StartSceneId", meta.StartSceneId);
                RefDetective(issues, "case/StartingDetectiveId", meta.StartingDetectiveId);
                RefPage(issues, "case/FinalQuestionPageId", meta.FinalQuestionPageId);
                RefDialogue(issues, "case/OpeningDialogueId", meta.OpeningDialogueId);
                RefDialogue(issues, "case/ClosingDialogueId", meta.ClosingDialogueId);
            }

            foreach (CardData card in Cards)
            {
                if (card != null)
                {
                    RefClue(issues, "cards/" + card.Id, card.ClueId);
                }
            }

            foreach (QuestionPageData page in QuestionPages)
            {
                if (page == null)
                {
                    continue;
                }

                string where = "questionPages/" + page.Id;
                RefsClues(issues, where + "/RequiredClueIds", page.RequiredClueIds);
                RefDialogue(issues, where + "/CompletedDialogueId", page.CompletedDialogueId);

                if (page.Slots == null)
                {
                    continue;
                }

                var slotIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (QuestionSlotData slot in page.Slots)
                {
                    if (slot == null)
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(slot.Id))
                    {
                        issues.Add(Error("missing-field", where, "槽位缺少 Id"));
                    }
                    else if (!slotIds.Add(slot.Id))
                    {
                        issues.Add(Error("duplicate-id", where + "/" + slot.Id, "同一页内槽位 Id 重复"));
                    }

                    RefsCards(issues, where + "/Slots/" + slot.Id + "/AcceptedCardIds", slot.AcceptedCardIds);
                    RefsClues(issues, where + "/Slots/" + slot.Id + "/AcceptedClueIds", slot.AcceptedClueIds);
                    RefCard(issues, where + "/Slots/" + slot.Id + "/AutoFilledCardId", slot.AutoFilledCardId);
                }
            }

            foreach (RecipeData recipe in Recipes)
            {
                if (recipe == null)
                {
                    continue;
                }

                string where = "recipes/" + recipe.Id;
                RefCard(issues, where + "/PrimaryCardId", recipe.PrimaryCardId);
                RefsCards(issues, where + "/RequiredContextCardIds", recipe.RequiredContextCardIds);
                RefsCards(issues, where + "/OutputCardIds", recipe.OutputCardIds);
                RefsClues(issues, where + "/OutputClueIds", recipe.OutputClueIds);
                RefsCards(issues, where + "/ConsumedCardIds", recipe.ConsumedCardIds);
                RefScene(issues, where + "/OutputSceneId", recipe.OutputSceneId);
                RefScene(issues, where + "/RequiredSceneId", recipe.RequiredSceneId);

                // 「导入配方时必须存在」：没填阶段 = 永远无法使用，按错误处理
                if (recipe.RequiredCaseStage == CaseStage.None)
                {
                    issues.Add(Error("recipe-stage", where + "/RequiredCaseStage",
                        "配方没有填 RequiredCaseStage，空值等于永远无法使用"));
                }
                RefDetective(issues, where + "/RequiredDetectiveId", recipe.RequiredDetectiveId);
                RefsPages(issues, where + "/OutputQuestionPageIds", recipe.OutputQuestionPageIds);
                RefNewspaper(issues, where + "/OutputNewspaperId", recipe.OutputNewspaperId);
                RefsDialogues(issues, where + "/ShowDialogueIds", recipe.ShowDialogueIds);
            }

            if (Flow != null && Flow.Nodes != null)
            {
                foreach (FlowNodeData node in Flow.Nodes)
                {
                    if (node == null)
                    {
                        continue;
                    }

                    string where = "flow/" + node.Id;
                    RefsCards(issues, where + "/GrantCardIds", node.GrantCardIds);
                    RefsPages(issues, where + "/AddQuestionPageIds", node.AddQuestionPageIds);
                    RefsPages(issues, where + "/RemoveQuestionPageIds", node.RemoveQuestionPageIds);
                    RefScene(issues, where + "/SwitchToSceneId", node.SwitchToSceneId);
                    RefDialogue(issues, where + "/EnterDialogueId", node.EnterDialogueId);
                    RefDialogue(issues, where + "/CompletedDialogueId", node.CompletedDialogueId);
                    RefNewspaper(issues, where + "/EnterNewspaperId", node.EnterNewspaperId);
                    RefNewspaper(issues, where + "/CompletedNewspaperId", node.CompletedNewspaperId);
                    RefFlowNode(issues, where + "/NextNodeId", node.NextNodeId);

                    CheckGates(issues, where + "/EnterGates", node.EnterGates);
                    if (node.CompletedGate != null)
                    {
                        CheckGates(issues, where + "/CompletedGate", new List<Gate> { node.CompletedGate });
                    }
                }
            }
        }

        private void CheckRecipes(List<ContentIssue> issues)
        {
            foreach (RecipeData recipe in Recipes)
            {
                if (recipe == null || recipe.RequiredContextCardIds == null)
                {
                    continue;
                }

                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (string cardId in recipe.RequiredContextCardIds)
                {
                    if (!seen.Add(cardId))
                    {
                        issues.Add(Error("recipe-dup-context", "recipes/" + recipe.Id,
                            "附加卡里有重复：" + cardId));
                    }
                }

                if (!string.IsNullOrEmpty(recipe.PrimaryCardId) && seen.Contains(recipe.PrimaryCardId))
                {
                    issues.Add(Error("recipe-dup-context", "recipes/" + recipe.Id,
                        "附加卡里出现了主卡自己：" + recipe.PrimaryCardId));
                }
            }
        }

        private void CheckQuestionPages(List<ContentIssue> issues)
        {
            foreach (QuestionPageData page in QuestionPages)
            {
                if (page == null)
                {
                    continue;
                }

                if (page.RequiredClueCount < 0)
                {
                    issues.Add(Error("gate-count", "questionPages/" + page.Id, "RequiredClueCount 不能为负"));
                }
            }
        }

        private void CheckFlow(List<ContentIssue> issues)
        {
            if (Flow == null || Flow.Nodes == null || Flow.Nodes.Count == 0)
            {
                return;
            }

            if (string.IsNullOrEmpty(Flow.StartNodeId) || FindFlowNode(Flow.StartNodeId) == null)
            {
                issues.Add(Error("flow-start", "flow/StartNodeId", "起始节点不存在"));
            }

            foreach (FlowNodeData node in Flow.Nodes)
            {
                if (node == null || node.Kind != FlowNodeKind.Stage)
                {
                    continue;
                }

                if (string.IsNullOrEmpty(node.NextNodeId))
                {
                    issues.Add(Warning("stage-without-next", "flow/" + node.Id,
                        "阶段节点没配 NextNodeId（会被当成终局，若是有意为之请把 Kind 设为 Ending）"));
                }
            }

            // 环检测 + 可达性 + 死路
            var state = new Dictionary<string, int>(StringComparer.Ordinal); // 0 未访问 / 1 栈上 / 2 完成
            var reachable = new HashSet<string>(StringComparer.Ordinal);
            bool hasCycle = false;
            bool hasEnding = false;

            void Walk(string nodeId)
            {
                if (string.IsNullOrEmpty(nodeId) || !state.ContainsKey(nodeId))
                {
                    return;
                }

                if (state[nodeId] == 1)
                {
                    hasCycle = true;
                    return;
                }

                if (state[nodeId] == 2)
                {
                    return;
                }

                state[nodeId] = 1;
                reachable.Add(nodeId);

                FlowNodeData node = FindFlowNode(nodeId);
                if (node != null)
                {
                    if (node.Kind == FlowNodeKind.Ending)
                    {
                        hasEnding = true;
                    }

                    Walk(node.NextNodeId);

                    // EnterGates 里不会直接指向节点，只有 NextNodeId 构成边；
                    // 但为了发现"配了节点却没人引用"，这里只沿 NextNodeId 走。
                }

                state[nodeId] = 2;
            }

            foreach (FlowNodeData node in Flow.Nodes)
            {
                if (node != null)
                {
                    state[node.Id] = 0;
                }
            }

            Walk(Flow.StartNodeId);

            if (hasCycle)
            {
                issues.Add(Error("flow-cycle", "flow", "流程出现环"));
            }

            if (!hasEnding)
            {
                issues.Add(Error("flow-deadend", "flow", "从起点走不到任何终局"));
            }

            foreach (FlowNodeData node in Flow.Nodes)
            {
                if (node != null && !reachable.Contains(node.Id))
                {
                    issues.Add(Warning("flow-unreachable", "flow/" + node.Id, "节点从起点不可达"));
                }
            }
        }

        private void CheckWarnings(List<ContentIssue> issues)
        {
            if (Recipes.Count == 0)
            {
                issues.Add(Warning("no-recipes", "recipes", "案件没有任何配方"));
            }

            // 卡永远不出现在桌上
            var tableCards = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in Case?.StartingCardIds ?? new List<string>())
            {
                tableCards.Add(id);
            }

            foreach (RecipeData recipe in Recipes)
            {
                foreach (string id in recipe.OutputCardIds ?? new List<string>())
                {
                    tableCards.Add(id);
                }
            }

            if (Flow?.Nodes != null)
            {
                foreach (FlowNodeData node in Flow.Nodes)
                {
                    foreach (string id in node?.GrantCardIds ?? new List<string>())
                    {
                        tableCards.Add(id);
                    }
                }
            }

            // 问题页「自动填入」的卡不需要在桌上（Q05 的两个死者格就是自动填 P04/P05）
            foreach (QuestionPageData page in QuestionPages)
            {
                foreach (QuestionSlotData slot in page?.Slots ?? new List<QuestionSlotData>())
                {
                    if (slot != null && !string.IsNullOrEmpty(slot.AutoFilledCardId))
                    {
                        tableCards.Add(slot.AutoFilledCardId);
                    }
                }
            }

            foreach (CardData card in Cards)
            {
                // 地点卡可能只是场景的表示，不当成"永远上不了桌"（与 Python 侧 validate_bundle 一致）
                if (card != null && !tableCards.Contains(card.Id) && card.Category != CardCategory.Location)
                {
                    issues.Add(Warning("card-unreachable", "cards/" + card.Id,
                        "卡牌「" + card.DisplayName + "」永远不会出现在桌上（不在开局手牌、发牌、配方产出里）"));
                }
            }

            // 线索孤儿
            foreach (ClueData clue in Clues)
            {
                if (clue != null && RecipesProducingClue(clue.Id).Count == 0
                    && (caseCardHasClue(clue.Id) == false))
                {
                    issues.Add(Warning("clue-orphan", "clues/" + clue.Id, "线索没有任何配方产出"));
                }
            }

            // 剧情未引用
            var usedDialogues = new HashSet<string>(StringComparer.Ordinal);
            foreach (RecipeData recipe in Recipes)
            {
                foreach (string id in recipe.ShowDialogueIds ?? new List<string>())
                {
                    usedDialogues.Add(id);
                }
            }

            if (Flow?.Nodes != null)
            {
                foreach (FlowNodeData node in Flow.Nodes)
                {
                    if (node == null)
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(node.EnterDialogueId))
                    {
                        usedDialogues.Add(node.EnterDialogueId);
                    }

                    if (!string.IsNullOrEmpty(node.CompletedDialogueId))
                    {
                        usedDialogues.Add(node.CompletedDialogueId);
                    }
                }
            }

            if (!string.IsNullOrEmpty(Case?.OpeningDialogueId))
            {
                usedDialogues.Add(Case.OpeningDialogueId);
            }

            if (!string.IsNullOrEmpty(Case?.ClosingDialogueId))
            {
                usedDialogues.Add(Case.ClosingDialogueId);
            }

            foreach (QuestionPageData page in QuestionPages)
            {
                if (page != null && !string.IsNullOrEmpty(page.CompletedDialogueId))
                {
                    usedDialogues.Add(page.CompletedDialogueId);
                }
            }

            foreach (DialogueScript dialogue in Dialogues)
            {
                if (dialogue != null && !usedDialogues.Contains(dialogue.Id))
                {
                    issues.Add(Warning("dialogue-unused", "dialogues/" + dialogue.Id, "剧情没有被任何配方或节点引用"));
                }
            }

            // 报纸未引用
            var usedNewspapers = new HashSet<string>(StringComparer.Ordinal);
            foreach (RecipeData recipe in Recipes)
            {
                if (!string.IsNullOrEmpty(recipe.OutputNewspaperId))
                {
                    usedNewspapers.Add(recipe.OutputNewspaperId);
                }
            }

            if (Flow?.Nodes != null)
            {
                foreach (FlowNodeData node in Flow.Nodes)
                {
                    if (node == null)
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(node.EnterNewspaperId))
                    {
                        usedNewspapers.Add(node.EnterNewspaperId);
                    }

                    if (!string.IsNullOrEmpty(node.CompletedNewspaperId))
                    {
                        usedNewspapers.Add(node.CompletedNewspaperId);
                    }
                }
            }

            foreach (NewspaperData newspaper in Newspapers)
            {
                if (newspaper != null && !usedNewspapers.Contains(newspaper.Id))
                {
                    issues.Add(Warning("newspaper-unused", "newspapers/" + newspaper.Id, "报纸没有被任何节点引用"));
                }
            }

            // 问题页未添加
            var usedPages = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(Case?.FinalQuestionPageId))
            {
                usedPages.Add(Case.FinalQuestionPageId);
            }

            if (Flow?.Nodes != null)
            {
                foreach (FlowNodeData node in Flow.Nodes)
                {
                    foreach (string id in node?.AddQuestionPageIds ?? new List<string>())
                    {
                        usedPages.Add(id);
                    }
                }
            }

            foreach (RecipeData recipe in Recipes)
            {
                foreach (string id in recipe.OutputQuestionPageIds ?? new List<string>())
                {
                    usedPages.Add(id);
                }
            }

            foreach (QuestionPageData page in QuestionPages)
            {
                if (page != null && !usedPages.Contains(page.Id))
                {
                    issues.Add(Warning("page-unused", "questionPages/" + page.Id, "问题页没有被任何阶段添加"));
                }
            }

            // 门控在等一个永远不会被设置的 flag
            var setFlags = new HashSet<string>(StringComparer.Ordinal);
            foreach (RecipeData recipe in Recipes)
            {
                foreach (string flag in recipe.SetFlags ?? new List<string>())
                {
                    setFlags.Add(flag);
                }
            }

            if (Flow?.Nodes != null)
            {
                foreach (FlowNodeData node in Flow.Nodes)
                {
                    foreach (string flag in node?.SetFlags ?? new List<string>())
                    {
                        setFlags.Add(flag);
                    }
                }
            }

            foreach (Gate gate in AllGates())
            {
                if (gate == null || gate.Kind != GateKind.FlagSet)
                {
                    continue;
                }

                if (!setFlags.Contains(gate.TargetId ?? ""))
                {
                    issues.Add(Warning("dangling-flag", "flow", "门控在等一个永远不会设置的 flag：" + gate.TargetId));
                }
            }
        }

        private bool caseCardHasClue(string clueId)
        {
            foreach (CardData card in Cards)
            {
                if (card != null && card.ClueId == clueId)
                {
                    return true;
                }
            }

            return false;
        }

        private IEnumerable<Gate> AllGates()
        {
            if (Flow?.Nodes == null)
            {
                yield break;
            }

            foreach (FlowNodeData node in Flow.Nodes)
            {
                if (node == null)
                {
                    continue;
                }

                if (node.EnterGates != null)
                {
                    foreach (Gate gate in node.EnterGates)
                    {
                        yield return gate;
                    }
                }

                if (node.CompletedGate != null)
                {
                    yield return node.CompletedGate;
                }
            }
        }

        private void CheckGates(List<ContentIssue> issues, string where, List<Gate> gates)
        {
            if (gates == null)
            {
                return;
            }

            foreach (Gate gate in gates)
            {
                if (gate == null)
                {
                    continue;
                }

                string gwhere = where + "/" + gate.Kind;
                switch (gate.Kind)
                {
                    case GateKind.QuestionPageCompleted:
                        if (FindQuestionPage(gate.TargetId) == null)
                        {
                            issues.Add(Error("gate-target", gwhere, "目标问题页不存在：" + gate.TargetId));
                        }

                        break;
                    case GateKind.ClueRecorded:
                        if (FindClue(gate.TargetId) == null)
                        {
                            issues.Add(Error("gate-target", gwhere, "目标线索不存在：" + gate.TargetId));
                        }

                        break;
                    case GateKind.CardOnDesk:
                    case GateKind.CardInspected:
                        if (FindCard(gate.TargetId) == null)
                        {
                            issues.Add(Error("gate-target", gwhere, "目标卡不存在：" + gate.TargetId));
                        }

                        break;
                    case GateKind.SceneIs:
                    case GateKind.SceneEntered:
                        if (FindScene(gate.TargetId) == null)
                        {
                            issues.Add(Error("gate-target", gwhere, "目标场景不存在：" + gate.TargetId));
                        }

                        break;
                    case GateKind.FlagSet:
                        if (string.IsNullOrEmpty(gate.TargetId))
                        {
                            issues.Add(Error("gate-target", gwhere, "FlagSet 缺少 TargetId"));
                        }

                        break;
                    case GateKind.ClueCount:
                        if (gate.Count < 1)
                        {
                            issues.Add(Error("gate-count", gwhere, "ClueCount 的 Count 必须 ≥ 1"));
                        }

                        break;
                    case GateKind.RecipePerformed:
                        if (FindRecipe(gate.TargetId) == null)
                        {
                            issues.Add(Error("gate-target", gwhere, "目标配方不存在：" + gate.TargetId));
                        }

                        break;
                }
            }
        }

        private void RefCard(List<ContentIssue> issues, string where, string id)
        {
            if (!string.IsNullOrEmpty(id) && FindCard(id) == null)
            {
                issues.Add(Error("missing-ref", where, "卡牌不存在：" + id));
            }
        }

        private void RefsCards(List<ContentIssue> issues, string where, List<string> ids)
        {
            if (ids == null)
            {
                return;
            }

            foreach (string id in ids)
            {
                RefCard(issues, where, id);
            }
        }

        private void RefClue(List<ContentIssue> issues, string where, string id)
        {
            if (!string.IsNullOrEmpty(id) && FindClue(id) == null)
            {
                issues.Add(Error("missing-ref", where, "线索不存在：" + id));
            }
        }

        private void RefsClues(List<ContentIssue> issues, string where, List<string> ids)
        {
            if (ids == null)
            {
                return;
            }

            foreach (string id in ids)
            {
                RefClue(issues, where, id);
            }
        }

        private void RefScene(List<ContentIssue> issues, string where, string id)
        {
            if (!string.IsNullOrEmpty(id) && FindScene(id) == null)
            {
                issues.Add(Error("missing-ref", where, "场景不存在：" + id));
            }
        }

        private void RefDetective(List<ContentIssue> issues, string where, string id)
        {
            if (!string.IsNullOrEmpty(id) && FindDetective(id) == null)
            {
                issues.Add(Error("missing-ref", where, "办案人不存在：" + id));
            }
        }

        private void RefPage(List<ContentIssue> issues, string where, string id)
        {
            if (!string.IsNullOrEmpty(id) && FindQuestionPage(id) == null)
            {
                issues.Add(Error("missing-ref", where, "问题页不存在：" + id));
            }
        }

        private void RefsPages(List<ContentIssue> issues, string where, List<string> ids)
        {
            if (ids == null)
            {
                return;
            }

            foreach (string id in ids)
            {
                RefPage(issues, where, id);
            }
        }

        private void RefDialogue(List<ContentIssue> issues, string where, string id)
        {
            if (!string.IsNullOrEmpty(id) && FindDialogue(id) == null)
            {
                issues.Add(Error("missing-ref", where, "剧情不存在：" + id));
            }
        }

        private void RefsDialogues(List<ContentIssue> issues, string where, List<string> ids)
        {
            if (ids == null)
            {
                return;
            }

            foreach (string id in ids)
            {
                RefDialogue(issues, where, id);
            }
        }

        private void RefNewspaper(List<ContentIssue> issues, string where, string id)
        {
            if (!string.IsNullOrEmpty(id) && FindNewspaper(id) == null)
            {
                issues.Add(Error("missing-ref", where, "报纸不存在：" + id));
            }
        }

        private void RefFlowNode(List<ContentIssue> issues, string where, string id)
        {
            if (!string.IsNullOrEmpty(id) && FindFlowNode(id) == null)
            {
                issues.Add(Error("missing-ref", where, "流程节点不存在：" + id));
            }
        }

        private static ContentIssue Error(string code, string where, string message)
        {
            return new ContentIssue
            {
                Severity = IssueSeverity.Error,
                Code = code,
                Where = where,
                Message = message,
            };
        }

        private static ContentIssue Warning(string code, string where, string message)
        {
            return new ContentIssue
            {
                Severity = IssueSeverity.Warning,
                Code = code,
                Where = where,
                Message = message,
            };
        }
    }
}
