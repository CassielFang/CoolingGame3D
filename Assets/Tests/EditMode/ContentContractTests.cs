using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using CoolingGame.Core;
using CoolingGame.Runtime.Data;
using NUnit.Framework;
using UnityEngine;

namespace CoolingGame.Tests
{
    /// <summary>
    /// 契约测试（《数据契约.md》§9.3）：把 Assets/Resources/Cases 下每个案件全部加载，
    /// 断言能解析、必填非空、枚举合法、ID 唯一、引用可解析。
    /// 这是 Python 侧写坏数据时唯一的防线。
    /// </summary>
    public class ContentContractTests
    {
        private const string Chapter1Relative = "Resources/Cases/Chapter1";

        private static string Chapter1Directory =>
            Path.Combine(Application.dataPath, Chapter1Relative);

        private static CaseBundle LoadChapter1()
        {
            return CaseJsonLoader.LoadFromDirectory(Chapter1Directory);
        }

        [Test]
        public void Chapter1_ParsesWithoutException()
        {
            CaseBundle bundle = LoadChapter1();

            Assert.IsNotNull(bundle.Case);
            Assert.AreEqual("chapter1", bundle.Case.Id);
            Assert.IsFalse(string.IsNullOrEmpty(bundle.Case.Title));
        }

        [Test]
        public void Chapter1_HasAllContentTables()
        {
            CaseBundle bundle = LoadChapter1();

            Assert.Greater(bundle.Cards.Count, 20, "卡牌数量异常，可能 JSON 没解析出来");
            Assert.Greater(bundle.Clues.Count, 20, "线索数量异常");
            Assert.Greater(bundle.Recipes.Count, 20, "配方数量异常");
            Assert.AreEqual(5, bundle.Scenes.Count, "第一章有 5 个场景");
            Assert.AreEqual(2, bundle.Detectives.Count, "第一章有 2 个办案人");
            Assert.AreEqual(5, bundle.QuestionPages.Count, "第一章有 5 张问题页");
            Assert.AreEqual(3, bundle.Newspapers.Count, "第一章有 3 篇报纸");
            Assert.Greater(bundle.Dialogues.Count, 20, "剧情段数量异常");
            Assert.IsNotNull(bundle.Flow);
            Assert.AreNotEqual(0, bundle.Flow.Nodes.Count, "flow.json 没有节点");
        }

        [Test]
        public void Chapter1_ContractValidationHasNoErrors()
        {
            CaseBundle bundle = LoadChapter1();
            List<ContentIssue> issues = bundle.Validate();

            var errors = issues.FindAll(i => i.Severity == IssueSeverity.Error);
            var warnings = issues.FindAll(i => i.Severity == IssueSeverity.Warning);

            foreach (ContentIssue warning in warnings)
            {
                Debug.LogWarning("[契约警告] " + warning);
            }

            if (errors.Count > 0)
            {
                var report = string.Join("\n", errors.ConvertAll(e => e.ToString()));
                Assert.Fail("案件数据有 " + errors.Count + " 个契约错误：\n" + report);
            }
        }

        [Test]
        public void Chapter1_EveryIdIsUniquePerTable()
        {
            CaseBundle bundle = LoadChapter1();
            List<ContentIssue> issues = bundle.Validate();
            List<ContentIssue> duplicates = issues.FindAll(i => i.Code == "duplicate-id");

            Assert.IsEmpty(duplicates, "存在重复 ID：\n" + string.Join("\n", duplicates.ConvertAll(d => d.ToString())));
        }

        [Test]
        public void Chapter1_EveryReferenceResolves()
        {
            CaseBundle bundle = LoadChapter1();
            List<ContentIssue> issues = bundle.Validate();
            List<ContentIssue> missing = issues.FindAll(i => i.Code == "missing-ref");

            Assert.IsEmpty(missing, "存在悬空引用：\n" + string.Join("\n", missing.ConvertAll(d => d.ToString())));
        }

        [Test]
        public void Chapter1_EnumsParseFromStrings()
        {
            CaseBundle bundle = LoadChapter1();

            // 三种 Action 都要出现（第一章 Investigate / Talk / Go 都有）
            var actions = new HashSet<ActionKind>();
            foreach (RecipeData recipe in bundle.Recipes)
            {
                actions.Add(recipe.Action);
            }

            CollectionAssert.IsSubsetOf(
                new[] { ActionKind.Investigate, ActionKind.Talk, ActionKind.Go },
                actions);
        }

        [Test]
        public void Chapter1_GatesParseFromStrings()
        {
            CaseBundle bundle = LoadChapter1();
            FlowNodeData start = bundle.FindFlowNode(bundle.Flow.StartNodeId);

            Assert.IsNotNull(start, "起点节点不存在");
            Assert.AreEqual(FlowNodeKind.Stage, start.Kind);
            Assert.IsNotNull(start.CompletedGate);
            Assert.AreEqual(GateKind.QuestionPageCompleted, start.CompletedGate.Kind);
            Assert.IsFalse(string.IsNullOrEmpty(start.CompletedGate.TargetId));
        }

        [Test]
        public void Chapter1_StartingStateResolves()
        {
            CaseBundle bundle = LoadChapter1();

            Assert.IsNotNull(bundle.FindScene(bundle.Case.StartSceneId), "开局场景查不到");
            Assert.IsNotNull(bundle.FindDetective(bundle.Case.StartingDetectiveId), "开局办案人查不到");
            Assert.IsNotNull(bundle.FindQuestionPage(bundle.Case.FinalQuestionPageId), "结案页查不到");

            foreach (string cardId in bundle.Case.StartingCardIds)
            {
                Assert.IsNotNull(bundle.FindCard(cardId), "开局卡查不到：" + cardId);
            }
        }

        [Test]
        public void Chapter1_QuestionPagesHaveAddressableSlots()
        {
            CaseBundle bundle = LoadChapter1();

            foreach (QuestionPageData page in bundle.QuestionPages)
            {
                if (page.Slots == null)
                {
                    continue;
                }

                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (QuestionSlotData slot in page.Slots)
                {
                    Assert.IsFalse(string.IsNullOrEmpty(slot.Id), page.Id + " 有槽位缺 Id");
                    Assert.IsTrue(seen.Add(slot.Id), page.Id + " 槽位 Id 重复：" + slot.Id);
                    Assert.IsFalse(
                        slot.AcceptedCardIds.Count == 0
                        && slot.AcceptedClueIds.Count == 0
                        && !slot.AcceptAnyCard
                        && !slot.AcceptAnyClue
                        && string.IsNullOrEmpty(slot.AutoFilledCardId),
                        page.Id + "/" + slot.Id + " 没有任何可接受的输入");
                }
            }
        }

        [Test]
        public void Chapter1_NewFlowFieldsAndGatesParse()
        {
            CaseBundle bundle = LoadChapter1();

            FlowNodeData st2 = bundle.FindFlowNode("ST2");
            FlowNodeData st3 = bundle.FindFlowNode("ST3");
            FlowNodeData st4 = bundle.FindFlowNode("ST4");
            FlowNodeData st5 = bundle.FindFlowNode("ST5");
            Assert.IsNotNull(st2, "ST2 不存在");
            Assert.IsNotNull(st3, "ST3 不存在");
            Assert.IsNotNull(st4, "ST4 不存在");
            Assert.IsNotNull(st5, "ST5 不存在");

            // ST2：清桌 + 发 4 张 + Q04 插到最前 + 移除 Q03 + 进门 VN27 + 完成 VN02/N03
            Assert.IsTrue(st2.ClearCards, "ST2 要清桌");
            CollectionAssert.AreEqual(new[] { "MP01", "MP02", "I10", "S04" }, st2.GrantCardIds);
            Assert.IsTrue(st2.GrantCardsAfterEnterDialogue, "ST2 的四张牌要等开场对白 VN27 播完再发");
            Assert.IsFalse(st3.GrantCardsAfterEnterDialogue, "ST3 仍是进入即发牌");
            Assert.IsTrue(st2.AddQuestionPagesToFront, "ST2 的 Q04 必须插到问题本最前");
            CollectionAssert.AreEqual(new[] { "Q04" }, st2.AddQuestionPageIds);
            CollectionAssert.AreEqual(new[] { "Q03" }, st2.RemoveQuestionPageIds);
            Assert.AreEqual("VN27", st2.EnterDialogueId);
            Assert.AreEqual(GateKind.QuestionPageCompleted, st2.CompletedGate.Kind);
            Assert.AreEqual("Q04", st2.CompletedGate.TargetId);
            Assert.AreEqual("VN02", st2.CompletedDialogueId);
            Assert.AreEqual("N03", st2.CompletedNewspaperId);
            Assert.AreEqual("ST3", st2.NextNodeId);

            // ST3：切回 S00、清桌并重发 MP01/MP02/I00、Q05 追加到末尾、移除 Q01/Q02/Q04
            Assert.AreEqual("S00", st3.SwitchToSceneId);
            Assert.IsTrue(st3.ClearCards, "ST3 清桌");
            Assert.IsFalse(st3.AddQuestionPagesToFront, "ST3 的 Q05 追加在末尾");
            CollectionAssert.AreEqual(new[] { "MP01", "MP02", "I00" }, st3.GrantCardIds);
            CollectionAssert.AreEqual(new[] { "Q05" }, st3.AddQuestionPageIds);
            CollectionAssert.AreEqual(new[] { "Q01", "Q02", "Q04" }, st3.RemoveQuestionPageIds);
            Assert.AreEqual(GateKind.QuestionPageCompleted, st3.CompletedGate.Kind);
            Assert.AreEqual("Q05", st3.CompletedGate.TargetId);
            Assert.IsNull(st3.CompletedDialogueId);
            Assert.IsNull(st3.CompletedNewspaperId);
            Assert.AreEqual("ST4", st3.NextNodeId);

            // ST4：先移除旧非人物卡、再发 P08/I12/I13/P02；门控 RecipePerformed R030
            Assert.IsTrue(st4.RemoveNonPersonCards, "ST4 必须先移除旧的非人物卡");
            Assert.IsFalse(st4.ClearCards, "ST4 不能用 ClearCards（会连人物卡一起清掉）");
            CollectionAssert.AreEqual(new[] { "P08", "I12", "I13", "P02" }, st4.GrantCardIds);
            Assert.IsNotNull(st4.CompletedGate);
            Assert.AreEqual(GateKind.RecipePerformed, st4.CompletedGate.Kind);
            Assert.AreEqual("R030", st4.CompletedGate.TargetId);
            Assert.IsNull(st4.CompletedDialogueId);
            Assert.IsNull(st4.CompletedNewspaperId);
            Assert.AreEqual("ST5", st4.NextNodeId);

            // ST5：Ending、清桌、VN26
            Assert.AreEqual(FlowNodeKind.Ending, st5.Kind);
            Assert.AreEqual(CaseStage.None, st5.CaseStage);
            Assert.IsTrue(st5.ClearCards);
            Assert.AreEqual("VN26", st5.EnterDialogueId);
            Assert.IsNull(st5.CompletedGate);
            Assert.IsNull(st5.NextNodeId);

            // 新卡 / 配方契约
            CardData i12 = bundle.FindCard("I12");
            CardData i13 = bundle.FindCard("I13");
            Assert.IsNotNull(i12, "I12 画师的短刀 应已导入");
            Assert.AreEqual(CardCategory.Item, i12.Category);
            Assert.IsFalse(i12.CrossScene);
            Assert.IsNotNull(i13, "I13 染血的衣服 应已导入");
            Assert.AreEqual(CardCategory.Item, i13.Category);
            Assert.IsFalse(i13.CrossScene);

            Assert.IsNotNull(bundle.FindRecipe("R020"));
            CollectionAssert.Contains(bundle.FindRecipe("R020").OutputCardIds, "I12");
            CollectionAssert.Contains(bundle.FindRecipe("R028").OutputCardIds, "I13");
            CollectionAssert.Contains(bundle.FindRecipe("R029").OutputCardIds, "I13");
            CollectionAssert.Contains(bundle.FindRecipe("R002").ShowDialogueIds, "VN04");
            CollectionAssert.Contains(bundle.FindRecipe("R003").ShowDialogueIds, "VN05");

            RecipeData r030 = bundle.FindRecipe("R030");
            Assert.IsNotNull(r030, "R030 不存在");
            Assert.AreEqual(ActionKind.Investigate, r030.Action);
            Assert.AreEqual("I13", r030.PrimaryCardId, "R030 应调查 I13");
            Assert.AreEqual(CaseStage.Stage2, r030.RequiredCaseStage, "R030 属于阶段 2（ST2/ST3/ST4 都是 Stage2）");
            Assert.IsTrue(string.IsNullOrEmpty(r030.RequiredDetectiveId), "R030 不要求办案人（阶段 2 提前与 ST4 都可执行）");
            Assert.AreEqual(0, r030.RequiredContextCardIds.Count, "R030 不要求上下文卡");
            Assert.AreEqual(0, r030.ConsumedCardIds.Count, "R030 不消耗 I13，必须可重复执行");
            Assert.AreEqual(0, r030.OutputCardIds.Count, "R030 为空产出，也要记录为已执行");
            Assert.AreEqual(0, r030.OutputClueIds.Count);
            Assert.AreEqual(0, r030.ShowDialogueIds.Count);
            Assert.IsNull(r030.OutputNewspaperId);
        }

        [Test]
        public void Chapter1_ValidateHasNoGateTargetErrors()
        {
            CaseBundle bundle = LoadChapter1();
            List<ContentIssue> issues = bundle.Validate();
            List<ContentIssue> gateErrors = issues.FindAll(i => i.Code == "gate-target");

            Assert.IsEmpty(
                gateErrors,
                "门控目标应全部可解析：\n" + string.Join("\n", gateErrors.ConvertAll(e => e.ToString())));
        }

        [Test]
        public void OldFlowJson_WithoutNewFields_StillLoads()
        {
            // 契约向后兼容：旧 flow.json 没有 RemoveNonPersonCards / AddQuestionPagesToFront 时，
            // 应取默认值 false，而不是报未知/缺失字段。
            string dir = Chapter1Directory;
            string legacyFlow = File.ReadAllText(Path.Combine(dir, "flow.json"));
            legacyFlow = Regex.Replace(
                legacyFlow,
                "^\\s*\"(RemoveNonPersonCards|AddQuestionPagesToFront)\"\\s*:\\s*(true|false),?\\s*\\r?\\n",
                string.Empty,
                RegexOptions.Multiline);
            StringAssert.DoesNotContain("RemoveNonPersonCards", legacyFlow);
            StringAssert.DoesNotContain("AddQuestionPagesToFront", legacyFlow);

            CaseBundle bundle = CaseJsonLoader.LoadFromText(
                File.ReadAllText(Path.Combine(dir, "case.json")),
                File.ReadAllText(Path.Combine(dir, "cards.json")),
                File.ReadAllText(Path.Combine(dir, "clues.json")),
                File.ReadAllText(Path.Combine(dir, "scenes.json")),
                File.ReadAllText(Path.Combine(dir, "detectives.json")),
                File.ReadAllText(Path.Combine(dir, "dialogues.json")),
                File.ReadAllText(Path.Combine(dir, "newspapers.json")),
                File.ReadAllText(Path.Combine(dir, "recipes.json")),
                File.ReadAllText(Path.Combine(dir, "questionPages.json")),
                legacyFlow);

            Assert.IsFalse(bundle.FindFlowNode("ST4").RemoveNonPersonCards, "旧 JSON 缺 RemoveNonPersonCards 应默认 false");
            Assert.IsFalse(bundle.FindFlowNode("ST2").AddQuestionPagesToFront, "旧 JSON 缺 AddQuestionPagesToFront 应默认 false");
            Assert.IsTrue(bundle.FindFlowNode("ST2").ClearCards, "其余字段应照常解析");
            Assert.IsFalse(bundle.HasErrors(bundle.Validate()), "旧 JSON 仍应通过契约校验");

            var session = new CaseSession(bundle);
            Assert.IsTrue(session.Start());
            Assert.AreEqual("ST1", session.CurrentNodeId);
            Assert.AreEqual("I00", session.Cards[0].Id);
        }

        [Test]
        public void UnknownFieldIsRejected()
        {
            // 契约 §3.1：未知字段视为错误，防止两边漂移。
            string caseJson = File.ReadAllText(Path.Combine(Chapter1Directory, "case.json"));
            string cardsJson = "[" +
                               "{\"Id\":\"I00\",\"DisplayName\":\"x\",\"Category\":\"Item\"," +
                               "\"ArtKey\":\"\",\"Description\":\"\",\"ClueId\":null,\"CrossScene\":false," +
                               "\"Bogus\":1}" +
                               "]";

            Assert.Throws<InvalidOperationException>(() =>
                CaseJsonLoader.LoadFromText(caseJson, cardsJson, "[]", "[]", "[]", "[]", "[]", "[]", "[]",
                    "{\"StartNodeId\":\"ST1\",\"Nodes\":[]}"));
        }

        [Test]
        public void InvalidEnumValueIsRejected()
        {
            string caseJson = File.ReadAllText(Path.Combine(Chapter1Directory, "case.json"));
            string cardsJson = "[" +
                               "{\"Id\":\"I00\",\"DisplayName\":\"x\",\"Category\":\"NotACategory\"," +
                               "\"ArtKey\":\"\",\"Description\":\"\",\"ClueId\":null,\"CrossScene\":false}" +
                               "]";

            Assert.Throws<InvalidOperationException>(() =>
                CaseJsonLoader.LoadFromText(caseJson, cardsJson, "[]", "[]", "[]", "[]", "[]", "[]", "[]",
                    "{\"StartNodeId\":\"ST1\",\"Nodes\":[]}"));
        }
    }
}
