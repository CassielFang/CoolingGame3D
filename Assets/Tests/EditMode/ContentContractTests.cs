using System;
using System.Collections.Generic;
using System.IO;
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
