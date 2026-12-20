using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CoolingGame.Core;
using CoolingGame.Runtime.Data;
using NUnit.Framework;
using UnityEngine;

namespace CoolingGame.Tests
{
    /// <summary>
    /// 规则层行为测试。数据走真实的 Chapter1 JSON，不另造样例——
    /// 这样数据一改，规则测试立刻能发现。
    ///
    /// 新流程（ST1→ST2→ST3→ST4→ST5，见 Documents/Playtest/flow-fix-spec.md）：
    ///  - 主链在真实数据上断言事件顺序与状态；
    ///  - 新字段 / 门控的边界语义（多页插前、先移除后发放、RecipePerformed 节点作用域与可重复执行）
    ///    用最小自定义 bundle 断言，不依赖数据侧是否就绪。
    /// </summary>
    public class SessionPlaythroughTests
    {
        private CaseBundle _bundle;

        private static string Chapter1Directory =>
            Path.Combine(Application.dataPath, "Resources/Cases/Chapter1");

        [SetUp]
        public void SetUp()
        {
            _bundle = CaseJsonLoader.LoadFromDirectory(Chapter1Directory);
        }

        private CaseSession NewSession()
        {
            var session = new CaseSession(_bundle);
            session.Start();
            return session;
        }

        [Test]
        public void Start_EntersFirstNode_AndGivesStartingCards()
        {
            var r = new Rig(_bundle);

            Assert.IsTrue(r.S.Start(), "Start 应返回 true");
            Seq("Start 事件", new[] { "stage:Stage1", "node:ST1", "dialogue:VN00", "gameStarted" }, r.Take());
            Assert.IsFalse(r.S.Start(), "重复 Start 应返回 false");

            Assert.AreEqual("ST1", r.S.CurrentNodeId);
            Assert.AreEqual("S00", r.S.CurrentSceneId);
            Assert.AreEqual(CaseStage.Stage1, r.S.CurrentCaseStage);
            Assert.AreEqual(1, r.S.Cards.Count);
            Assert.AreEqual("I00", r.S.Cards[0].Id);
            Assert.IsTrue(r.S.Cards[0].IsFaceUp);
            Assert.AreEqual(CardZone.Hand, r.S.Cards[0].Zone);
            Assert.IsTrue(r.S.IsStarted);
            Assert.IsFalse(r.S.IsEnded);
            Assert.IsFalse(r.S.IsCaseFilled);
            Assert.IsFalse(_bundle.FindRecipe("R030").HasBeenUsed);
            Assert.AreEqual(0, r.S.QuestionBook.Count);
            Assert.AreEqual(0, r.S.DataWarnings.Count);
        }

        [Test]
        public void Investigate_Folder_ProducesChildrenAndConsumesItself()
        {
            CaseSession session = NewSession();
            ActionResult result = session.Perform("I00", ActionKind.Investigate);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("R001", result.RecipeId);
            CollectionAssert.AreEquivalent(
                new[] { "I01", "I02", "MP01" },
                result.ArrivedCards.ConvertAll(c => c.Id));
            CollectionAssert.Contains(result.ConsumedCardIds, "I00");
            Assert.AreEqual(CardZone.Consumed, session.GetCard("I00").Zone);

            Assert.IsFalse(session.GetCard("I01").IsFaceUp, "新卡应背面朝上");
            Assert.IsTrue(session.GetCard("I01").IsNew);
        }

        [Test]
        public void Perform_ConsumedCard_FailsAsUnknownCard()
        {
            CaseSession session = NewSession();
            session.Perform("I00", ActionKind.Investigate);

            ActionResult again = session.Perform("I00", ActionKind.Investigate);
            Assert.IsFalse(again.Success);
            Assert.AreEqual(ActionFailure.UnknownCard, again.Failure);
        }

        [Test]
        public void Perform_CardWithoutRecipe_FailsNoMatchingRecipe()
        {
            CaseSession session = NewSession();
            session.Perform("I00", ActionKind.Investigate);
            session.Reveal("I01");

            ActionResult result = session.Perform("I01", ActionKind.Go);
            Assert.IsFalse(result.Success);
            Assert.AreEqual(ActionFailure.NoMatchingRecipe, result.Failure);
        }

        [Test]
        public void Reveal_FlipsCard_AndSecondRevealIsFalse()
        {
            CaseSession session = NewSession();
            session.Perform("I00", ActionKind.Investigate);

            Assert.IsTrue(session.Reveal("I01"));
            Assert.IsTrue(session.GetCard("I01").IsFaceUp);
            Assert.IsFalse(session.GetCard("I01").IsNew);
            Assert.IsFalse(session.Reveal("I01"));
        }

        [Test]
        public void FillQ03_AdvancesToStage2_WithSceneSwitchAndClearedTable()
        {
            CaseSession session = NewSession();

            QuestionPageModel page = session.QuestionBook.Add(_bundle.FindQuestionPage("Q03"));
            page.AutoFill(id => _bundle.FindCard(id) != null);

            session.Notebook.AddClue(_bundle.FindClue("C05"), "I04", "问话记录一");
            session.Notebook.AddClue(_bundle.FindClue("C04"), "I04", "问话记录一");
            session.Notebook.AddClue(_bundle.FindClue("C17"), "I09", "血脚印拓印");

            Assert.IsTrue(session.PlaceClueAnswer("Q03", "motive", "C05"));
            Assert.IsTrue(session.PlaceClueAnswer("Q03", "motive_money", "C04"));
            Assert.AreEqual("ST1", session.CurrentNodeId, "还差一格，不该推进");

            Assert.IsTrue(session.PlaceClueAnswer("Q03", "appearance", "C17"));

            // 新的 ST2：清桌、切教堂、发 MP01/MP02/I10/S04、Q03 移除、Q04 插到最前、VN27
            Assert.AreEqual("ST2", session.CurrentNodeId);
            Assert.AreEqual("S04", session.CurrentSceneId, "ST2 要切到教堂");
            Assert.AreEqual(CaseStage.Stage2, session.CurrentCaseStage);

            CollectionAssert.AreEqual(new[] { "Q04" }, session.QuestionBook.Pages.Select(p => p.Id).ToList());
            Assert.AreEqual("Q04", session.QuestionBook.Primary.Id, "Q04 应在问题本最前");
            Assert.IsFalse(session.QuestionBook.Primary.IsFilled, "刚进入 ST2 时 Q04 不该是完成状态");
            Assert.IsNull(session.GetCard("Q03"), "Q03 是问题页不是卡，这里顺带确认未误发卡");
            Assert.IsNull(session.GetCard("I00"), "ST2 会清空桌面");

            // ST2 的四张牌延迟到开场对白 VN27 播完：刚进节点时只是挂起，不应上桌。
            Assert.IsTrue(session.HasPendingCardGrants, "ST2 进入后应挂起待发牌");
            foreach (string id in new[] { "MP01", "MP02", "I10", "S04" })
            {
                Assert.IsNull(session.GetCard(id), "对白结束前不该发放 " + id);
            }

            Assert.IsTrue(session.ReleaseDeferredCardGrants(), "释放延迟发牌");
            Assert.IsFalse(session.HasPendingCardGrants);
            Assert.IsFalse(session.ReleaseDeferredCardGrants(), "重复释放应返回 false");

            foreach (string id in new[] { "MP01", "MP02", "I10", "S04" })
            {
                CardState card = session.GetCard(id);
                Assert.IsNotNull(card, "ST2 应在对白结束后发放 " + id);
                Assert.AreEqual(CardZone.Board, card.Zone, id + " 应在桌面");
                Assert.IsTrue(card.IsFaceUp, id + " 应正面朝上");
                Assert.IsTrue(card.IsUsable, id + " 应可用");
            }
        }

        [Test]
        public void GateHolds_FlagAndClueCountAndNull()
        {
            CaseSession session = NewSession();

            Assert.IsTrue(session.GateHolds(null), "空门控恒真");

            var flagGate = new Gate { Kind = GateKind.FlagSet, TargetId = "nope" };
            Assert.IsFalse(session.GateHolds(flagGate));

            var countGate = new Gate { Kind = GateKind.ClueCount, Count = 1 };
            Assert.IsFalse(session.GateHolds(countGate));

            session.Notebook.AddClue(_bundle.FindClue("C01"), "I03", "现场记录一");
            Assert.IsTrue(session.GateHolds(countGate));

            var sceneGate = new Gate { Kind = GateKind.SceneIs, TargetId = "S00" };
            Assert.IsTrue(session.GateHolds(sceneGate));

            var enteredGate = new Gate { Kind = GateKind.SceneEntered, TargetId = "S04" };
            Assert.IsFalse(session.GateHolds(enteredGate), "没进过的场景不算");

            // RecipePerformed：未执行过、未知配方都应为假
            Assert.IsFalse(session.GateHolds(new Gate { Kind = GateKind.RecipePerformed, TargetId = "R030" }));
            Assert.IsFalse(session.GateHolds(new Gate { Kind = GateKind.RecipePerformed, TargetId = "R999" }));
            Assert.IsFalse(session.GateHolds(new Gate { Kind = GateKind.RecipePerformed, TargetId = "" }));
        }

        [Test]
        public void AutoFilledVictimSlots_CountAsCorrect()
        {
            var q05 = new QuestionPageModel(_bundle.FindQuestionPage("Q05"));
            q05.AutoFill(id => _bundle.FindCard(id) != null);

            QuestionSlotState dead = q05.FindSlot("dead");
            Assert.IsTrue(dead.IsFilled);
            Assert.IsTrue(dead.IsAutoFilled);
            Assert.AreEqual("P04", dead.PlacedCardId);
            Assert.IsTrue(QuestionPageModel.IsSlotCorrect(dead), "数据自动填的死者格应算答对");

            QuestionSlotState culprit = q05.FindSlot("culprit");
            Assert.IsFalse(culprit.IsFilled);
            Assert.IsFalse(QuestionPageModel.IsSlotCorrect(culprit));
        }

        [Test]
        public void QuestionPage_PlaceWrongAnswer_IsFilledButNotCorrect()
        {
            CaseSession session = NewSession();
            session.Perform("I00", ActionKind.Investigate);
            session.Reveal("I01");

            QuestionPageModel q01 = session.QuestionBook.Add(_bundle.FindQuestionPage("Q01"));
            Assert.IsTrue(session.PlaceAnswer("Q01", "dead", "I01"));
            Assert.IsTrue(q01.FindSlot("dead").IsFilled, "放错也是合法状态");
            Assert.IsFalse(QuestionPageModel.IsSlotCorrect(q01.FindSlot("dead")));

            // 同槽同一张卡再放一次应被拒绝
            Assert.IsFalse(session.PlaceAnswer("Q01", "dead", "I01"));
            Assert.IsTrue(session.ClearAnswer("Q01", "dead"));
            Assert.IsFalse(q01.FindSlot("dead").IsFilled);
        }

        [Test]
        public void Q04_IsProgressPage_WithEightRequiredClues()
        {
            QuestionPageData q04 = _bundle.FindQuestionPage("Q04");
            Assert.IsNotNull(q04);
            Assert.AreEqual(0, q04.Slots.Count);
            Assert.AreEqual(8, q04.RequiredClueCount);
            Assert.AreEqual(8, q04.RequiredClueIds.Count);
        }

        // ────────────────────────────────────────────────────────────
        // 新流程主链（真实 Chapter1 数据）
        // ────────────────────────────────────────────────────────────

        [Test]
        public void Stage1_ToStage2_NewFlow_EventsAndState()
        {
            var e = new Rig(_bundle);
            e.S.Start();
            e.Take();
            e.Ok("I00", ActionKind.Investigate);
            e.Ok("I01", ActionKind.Investigate);
            e.Ok("I02", ActionKind.Investigate);
            e.Ok("I03", ActionKind.Investigate);
            e.Ok("I04", ActionKind.Investigate);
            e.Ok("I05", ActionKind.Investigate);
            e.Ok("I06", ActionKind.Investigate);
            e.Ok("I07", ActionKind.Investigate);
            e.Ok("I08", ActionKind.Investigate);
            e.Ok("I09", ActionKind.Investigate);
            e.Ok("S02", ActionKind.Go);
            e.Ok("P06", ActionKind.Talk);
            e.Ok("S00", ActionKind.Go);
            e.Ok("S03", ActionKind.Go);
            e.Ok("P07", ActionKind.Talk);
            e.Take();

            Assert.AreEqual("ST1", e.S.CurrentNodeId, "Q03 未填完前应仍在 ST1");
            CollectionAssert.AreEqual(new[] { "Q01", "Q02", "Q03" }, e.Pages());
            Assert.AreEqual("Q01", e.S.QuestionBook.Primary.Id);
            Assert.AreEqual(22, e.S.Notebook.Count);

            e.PlaceClue("Q03", "motive", "C05");
            e.PlaceClue("Q03", "motive_money", "C04");
            Assert.AreEqual("ST1", e.S.CurrentNodeId, "还差一格，不该推进");
            e.Take();

            e.PlaceClue("Q03", "appearance", "C17");
            Seq("Q03 完成→ST2 事件", new[]
            {
                "completed:Q03:True", "dialogue:VN01", "stage:Stage2", "cleared", "scene:S04",
                "pageRemoved:Q03", "pageAdded:Q04",
                "dialogue:VN27", "node:ST2",
            }, e.Take());

            Assert.IsTrue(e.S.HasPendingCardGrants, "ST2 的牌应等 VN27 播完才发");
            foreach (string id in new[] { "MP01", "MP02", "I10", "S04" })
            {
                Assert.IsNull(e.S.GetCard(id), "对白结束前不该发放 " + id);
            }

            Assert.IsTrue(e.S.ReleaseDeferredCardGrants(), "释放 ST2 延迟发牌");
            Seq("ST2 对白结束后发牌", new[]
            {
                "arrived:MP01", "arrived:MP02", "arrived:I10", "arrived:S04",
            }, e.Take());

            Assert.AreEqual("ST2", e.S.CurrentNodeId);
            Assert.AreEqual("S04", e.S.CurrentSceneId);
            Assert.AreEqual(CaseStage.Stage2, e.S.CurrentCaseStage);

            // 问题本：Q01/Q02 保留到 ST3 才移除，Q04 插到最前（最终裁决，见规格第 91 行）
            CollectionAssert.AreEqual(new[] { "Q04", "Q01", "Q02" }, e.Pages());
            Assert.AreEqual("Q04", e.S.QuestionBook.Primary.Id, "Primary 应为最前的 Q04");
            QuestionPageModel q04 = e.S.QuestionBook.Primary;
            Assert.IsFalse(q04.IsFilled, "Q04 刚加入时未满");
            Assert.IsFalse(q04.RequiredCluesMet, "ST1 的线索不足以满足 Q04 的 8 条要求");

            // 桌前卡：清桌后只发 ST2 的四张
            CollectionAssert.AreEqual(new[] { "MP01", "MP02", "I10", "S04" }, e.Cards());
            foreach (string id in new[] { "MP01", "MP02", "I10", "S04" })
            {
                CardState c = e.S.GetCard(id);
                Assert.IsNotNull(c, id + " 应已发放");
                Assert.AreEqual(CardZone.Board, c.Zone, id + " 应在桌面");
                Assert.IsTrue(c.IsFaceUp, id + " 应正面朝上");
                Assert.IsTrue(c.IsUsable, id + " 应可用");
            }

            foreach (string id in new[] { "I00", "I01", "I02", "I03", "I04", "I05", "I06", "I07", "I08", "I09", "S02", "S03", "S00", "P06", "P07" })
            {
                Assert.IsNull(e.S.GetCard(id), "ST2 的 ClearCards 应清掉旧卡 " + id);
            }

            Assert.AreEqual(22, e.S.Notebook.Count);
            Assert.IsFalse(e.S.IsCaseFilled);
            Assert.IsFalse(e.S.IsEnded);
            Assert.AreEqual(0, e.S.DataWarnings.Count);
        }

        [Test]
        public void Church_FaceDownEvidenceIsRejectedBeforeDrop()
        {
            var r = new Rig(_bundle);
            DriveST2(r);
            r.Ok("S04", ActionKind.Go);
            r.Ok("P01", ActionKind.Talk);
            r.S.Reveal("P02");
            r.S.SetDetective("MP02");
            var evidence = new[] { "I11" };
            Assert.IsFalse(r.S.HasRecipeFor("P02", ActionKind.Talk, evidence));
            Assert.AreEqual(ActionFailure.InvalidContextCard,
                r.S.Perform("P02", ActionKind.Talk, evidence).Failure);
            Assert.IsTrue(r.S.Reveal("I11"));
            Assert.IsTrue(r.S.HasRecipeFor("P02", ActionKind.Talk, evidence));
            Assert.AreEqual("R022", r.Ok("P02", ActionKind.Talk, "I11").RecipeId);
        }

        [Test]
        public void Church_EvidenceSlotDependsOnDetective_AndAllowsOptionalEvidence()
        {
            var r = new Rig(_bundle);
            DriveST2(r);
            r.Ok("S04", ActionKind.Go);
            r.Ok("P01", ActionKind.Talk);
            r.Ok("P02", ActionKind.Talk);
            ActionOption Talk(string id) => r.S.GetActions(id).Single(a => a.Action == ActionKind.Talk);

            Assert.IsFalse(Talk("P02").SupportsContext, "莫里森不能出示雪莉的证据");
            r.S.SetDetective("MP02");
            Assert.IsTrue(Talk("P01").SupportsContext);
            Assert.AreEqual(1, Talk("P01").MinContextSlotCount);
            Assert.IsFalse(r.S.HasRecipeFor("P01", ActionKind.Talk, Array.Empty<string>()));
            Assert.IsTrue(Talk("P02").SupportsContext, "神父可直接交谈，也必须能出示证据");
            Assert.AreEqual(0, Talk("P02").MinContextSlotCount);
            Assert.AreEqual("R029", r.Ok("P02", ActionKind.Talk).RecipeId);
            Assert.IsTrue(Talk("P02").SupportsContext);
            Assert.AreEqual("R021", r.Ok("P02", ActionKind.Talk, "I10").RecipeId);
            Assert.AreEqual("R022", r.Ok("P02", ActionKind.Talk, "I11").RecipeId);
        }

        [Test]
        public void Stage2_ToStage3_NewFlow_EventsAndState()
        {
            var r = new Rig(_bundle);
            DriveST1(r);
            Assert.IsTrue(r.S.ReleaseDeferredCardGrants(), "测试里 ST2 的对白视为已播完，手动释放牌");
            r.Take();

            ActionResult res = r.Ok("S04", ActionKind.Go);
            Assert.AreEqual("R016", res.RecipeId);
            Assert.IsNull(res.SceneId, "R016 不切场景");
            CollectionAssert.AreEqual(new[] { "VN17" }, res.ShowDialogueIds);
            CollectionAssert.AreEqual(new[] { "P01", "P02", "S00" }, res.ArrivedCards.Select(c => c.Id).ToList());
            Seq("R016 事件", new[] { "arrived:P01", "arrived:P02", "arrived:S00", "action:R016" }, r.Take());

            res = r.Ok("P01", ActionKind.Talk);
            Assert.AreEqual("R018", res.RecipeId);
            CollectionAssert.AreEqual(new[] { "VN18" }, res.ShowDialogueIds);
            Seq("R018 事件", new[] { "arrived:I11", "action:R018" }, r.Take());

            res = r.Ok("P02", ActionKind.Talk);
            Assert.AreEqual("R020", res.RecipeId);
            CollectionAssert.AreEqual(new[] { "VN20" }, res.ShowDialogueIds);
            Seq("R020 事件", new[] { "arrived:I12", "action:R020" }, r.Take());

            res = r.Ok("P02", ActionKind.Talk);
            Assert.AreEqual("R028", res.RecipeId);
            Assert.AreEqual(0, res.ShowDialogueIds.Count);
            Seq("R028 事件", new[] { "arrived:I13", "action:R028" }, r.Take());

            Assert.IsTrue(r.S.SetDetective("MP02"));
            Seq("侦探事件", new[] { "detective:MP02" }, r.Take());

            res = r.Ok("P01", ActionKind.Talk, "I10");
            Assert.AreEqual("R019", res.RecipeId);
            CollectionAssert.AreEqual(new[] { "VN19" }, res.ShowDialogueIds);
            Seq("R019 事件", new[] { "action:R019" }, r.Take());

            res = r.Ok("P02", ActionKind.Talk, "I10");
            Assert.AreEqual("R021", res.RecipeId);
            Seq("R021 事件", new[] { "action:R021" }, r.Take());

            // 7 条线索时 Q04 还没满（8 条要求）：仍在 ST2
            Assert.AreEqual("ST2", r.S.CurrentNodeId, "R021 后还差一条线索，不该进 ST3");
            Assert.IsFalse(r.S.QuestionBook.Primary.IsFilled, "Q04 此时不应完成");
            Assert.IsFalse(r.S.QuestionBook.Primary.RequiredCluesMet);

            res = r.Ok("P02", ActionKind.Talk, "I11");
            Assert.AreEqual("R022", res.RecipeId);
            CollectionAssert.AreEqual(new[] { "VN22" }, res.ShowDialogueIds);
            Seq("R022 完成→ST3 事件", new[]
            {
                "action:R022", "completed:Q04:False", "newspaper:N03", "dialogue:VN02", "cleared", "scene:S00",
                "pageRemoved:Q01", "pageRemoved:Q02", "pageRemoved:Q04",
                "pageAdded:Q05", "arrived:MP01", "arrived:MP02", "arrived:I00", "node:ST3",
            }, r.Take());

            Assert.AreEqual("ST3", r.S.CurrentNodeId);
            Assert.AreEqual("S00", r.S.CurrentSceneId);
            Assert.AreEqual(CaseStage.Stage2, r.S.CurrentCaseStage);

            // 最终裁决：ST3 移除 Q01/Q02/Q04 后仅剩 Q05（不要求 5/5）
            CollectionAssert.AreEqual(new[] { "Q05" }, r.Pages());
            Assert.AreEqual("Q05", r.S.QuestionBook.Primary.Id);
            QuestionPageModel q05 = r.S.QuestionBook.Primary;
            Assert.AreEqual(2, q05.FilledCount, "Q05 的死者格由数据自动填 2 格");
            Assert.IsFalse(q05.IsFilled, "Q05 还没填完");
            Assert.IsNull(r.S.GetCard("P08"), "P08 在 ST4 才发放");

            CollectionAssert.AreEqual(
                new[] { "MP01", "MP02", "I00" },
                r.Cards());

            foreach (string id in new[] { "MP01", "MP02", "I00" })
            {
                CardState c = r.S.GetCard(id);
                Assert.IsNotNull(c, id + " 应重新发放");
                Assert.AreEqual(CardZone.Board, c.Zone, id + " 应在桌面");
                Assert.IsTrue(c.IsFaceUp, id + " 应正面朝上");
                Assert.IsTrue(c.IsUsable, id + " 应可用");
            }

            // ST3 清桌后，ST2 遗留的卡全部消失
            foreach (string id in new[] { "I10", "S04", "P01", "P02", "S00", "I11", "I12", "I13" })
            {
                Assert.IsNull(r.S.GetCard(id), "ST3 清桌后旧卡应被移除：" + id);
            }

            Assert.AreEqual(30, r.S.Notebook.Count);
            Assert.IsFalse(r.S.IsCaseFilled);
            Assert.IsFalse(r.S.IsEnded);
            Assert.AreEqual(0, r.S.DataWarnings.Count);
        }

        [Test]
        public void Stage3_ToStage4_NewFlow_RemovesNonPersonCardsBeforeGranting()
        {
            var r = new Rig(_bundle);
            DriveST3(r);
            r.Take();

            ActionResult res = r.Ok("I00", ActionKind.Investigate);
            Assert.AreEqual("R026", res.RecipeId);
            CollectionAssert.AreEqual(new[] { "VN24" }, res.ShowDialogueIds);
            CollectionAssert.AreEqual(new[] { "I11" }, res.ArrivedCards.Select(c => c.Id).ToList());
            Assert.AreEqual(0, res.ConsumedCardIds.Count, "R026 不消耗 I00");
            Seq("R026 事件", new[] { "arrived:I11", "action:R026" }, r.Take());

            res = r.Ok("I00", ActionKind.Investigate, "I11");
            Assert.AreEqual("R027", res.RecipeId);
            CollectionAssert.AreEqual(new[] { "VN25" }, res.ShowDialogueIds);
            Assert.AreEqual(0, res.ConsumedCardIds.Count, "R027 不消耗 I00");
            Seq("R027 事件", new[] { "action:R027" }, r.Take());
            Assert.AreEqual(CardZone.Board, r.S.GetCard("I00").Zone);
            Assert.IsTrue(r.S.Notebook.Contains("C32") && r.S.Notebook.Contains("C33"));
            Assert.IsTrue(r.S.Notebook.Contains("C34"));

            Assert.IsTrue(r.S.PlaceClueAnswer("Q05", "culprit", "C23"));
            Assert.IsTrue(r.S.PlaceClueAnswer("Q05", "weapon", "C28"));
            Seq("填 culprit/weapon 无事件", new string[0], r.Take());
            Assert.AreEqual("ST3", r.S.CurrentNodeId, "还差 evidence 一格");
            Assert.AreEqual(4, r.S.QuestionBook.Primary.FilledCount);

            Assert.IsTrue(r.S.PlaceClueAnswer("Q05", "evidence", "C34"));
            Seq("Q05 完成→ST4 事件", new[]
            {
                "completed:Q05:True", "caseFilled:True",
                "removed:I00,I11",
                "arrived:P08", "arrived:I12", "arrived:I13", "arrived:P02",
                "node:ST4",
            }, r.Take());

            Assert.AreEqual("ST4", r.S.CurrentNodeId);
            Assert.IsFalse(r.S.IsEnded, "ST4 不是结局，必须等 R030");
            Assert.IsTrue(r.S.IsCaseFilled);
            Assert.AreEqual("S00", r.S.CurrentSceneId);
            Assert.AreEqual(CaseStage.Stage2, r.S.CurrentCaseStage);
            CollectionAssert.AreEqual(new[] { "Q05" }, r.Pages());

            // 人物卡 MP01/MP02 保留；P01 已在 ST3 清桌时移除；P02 重新发放为可用
            CollectionAssert.AreEqual(new[] { "MP01", "MP02", "P08", "I12", "I13", "P02" }, r.Cards());

            foreach (string id in new[] { "MP01", "MP02" })
            {
                CardState c = r.S.GetCard(id);
                Assert.IsNotNull(c, id + " 人物卡应保留");
                Assert.AreEqual(CardZone.Board, c.Zone, id + " 应在桌面");
                Assert.IsTrue(c.IsUsable, id + " 应可用");
            }

            Assert.IsNull(r.S.GetCard("P01"), "P01 在 ST3 清桌时已被移除");

            CardState p02 = r.S.GetCard("P02");
            Assert.IsNotNull(p02);
            Assert.AreEqual(CardZone.Board, p02.Zone, "P02 重新发放后回到桌面");
            Assert.IsTrue(p02.IsFaceUp);
            Assert.IsFalse(p02.IsParked);
            Assert.IsTrue(p02.IsUsable);
            Assert.AreEqual("S00", p02.AcquiredSceneId, "P02 重新发放后归属当前场景 S00");

            foreach (string id in new[] { "P08", "I12", "I13" })
            {
                CardState c = r.S.GetCard(id);
                Assert.IsNotNull(c, id + " 应在 ST4 发放");
                Assert.AreEqual(CardZone.Board, c.Zone, id + " 应在桌面");
                Assert.IsTrue(c.IsFaceUp, id + " 应正面朝上");
                Assert.IsFalse(c.IsParked, id + " 不应被收起");
                Assert.IsTrue(c.IsUsable, id + " 应可用");
                Assert.AreEqual("S00", c.AcquiredSceneId, id + " 归属当前场景 S00");
            }

            // I12/I13 是移除后重新发放的新状态，不是被移除的旧卡
            Assert.IsFalse(r.S.GetCard("I12").IsNew);
            Assert.IsFalse(r.S.GetCard("I13").IsNew);
            Assert.AreEqual(CardZone.Board, r.S.GetCard("I12").Zone);
            Assert.AreEqual(CardZone.Board, r.S.GetCard("I13").Zone);

            foreach (string id in new[] { "I10", "S04", "S00", "I11", "I00" })
            {
                Assert.IsNull(r.S.GetCard(id), "旧非人物卡应被移除：" + id);
            }

            Assert.AreEqual(33, r.S.Notebook.Count);
            Assert.AreEqual(0, r.S.DataWarnings.Count);
        }

        [Test]
        public void Stage4_R030_InvestigateI13_EntersEnding()
        {
            var r = new Rig(_bundle);
            DriveST4(r);
            r.Take();
            Assert.AreEqual("ST4", r.S.CurrentNodeId, "进入 ST4 后不能自动进 ST5");

            ActionResult res = r.Ok("I13", ActionKind.Investigate);
            Assert.AreEqual("R030", res.RecipeId);
            Assert.IsNull(res.SceneId);
            Assert.IsNull(res.OutputNewspaperId);
            Assert.AreEqual(0, res.NewClues.Count);
            Assert.AreEqual(0, res.ArrivedCards.Count);
            Assert.AreEqual(0, res.ShowDialogueIds.Count);
            Assert.AreEqual(0, res.ConsumedCardIds.Count);
            Assert.AreEqual(1, res.TimeCost);
            Seq("R030 完成→ST5 事件", new[] { "action:R030", "stage:None", "cleared", "dialogue:VN26", "node:ST5" }, r.Take());

            Assert.AreEqual("ST5", r.S.CurrentNodeId);
            Assert.IsTrue(r.S.IsEnded);
            Assert.AreEqual(CaseStage.None, r.S.CurrentCaseStage);
            Assert.AreEqual("S00", r.S.CurrentSceneId);
            Assert.AreEqual(0, r.Cards().Count, "ST5 清桌后桌面无卡");
            CollectionAssert.AreEqual(new[] { "Q05" }, r.Pages());
            Assert.IsTrue(r.S.IsCaseFilled);
            Assert.IsTrue(r.S.IsCaseSolved);
            Assert.IsTrue(_bundle.FindRecipe("R030").HasBeenUsed);
            Assert.AreEqual(24, r.S.TimeSpent);
            Assert.AreEqual(0, r.S.DataWarnings.Count);

            ActionResult again = r.Do("I13", ActionKind.Investigate);
            Assert.IsFalse(again.Success);
            Assert.AreEqual(ActionFailure.CaseClosed, again.Failure);
            Seq("结局后无新事件", new string[0], r.Take());
        }

        [Test]
        public void FullChain_AccumulatedEvents_MatchNewFlow()
        {
            var r = new Rig(_bundle);
            DriveST4(r);
            r.Take();
            r.Ok("I13", ActionKind.Investigate);

            Assert.AreEqual("ST1,ST2,ST3,ST4,ST5", string.Join(",", Filter(r, "node:")));
            Assert.AreEqual("VN00,VN01,VN27,VN02,VN26", string.Join(",", Filter(r, "dialogue:")));
            Assert.AreEqual("N01,N02,N03", string.Join(",", Filter(r, "newspaper:")));
            Assert.AreEqual(3, Filter(r, "cleared").Count, "ST2、ST3 与 ST5 清桌");
            Assert.AreEqual(1, Filter(r, "removed:").Count, "只有 ST4 触发非人物卡移除事件");
            Assert.AreEqual("Q03:True,Q04:False,Q05:True", string.Join(",", Filter(r, "completed:")));
            Assert.AreEqual("True", string.Join(",", Filter(r, "caseFilled:")));
            Assert.AreEqual("Stage1,Stage2,None", string.Join(",", Filter(r, "stage:")));
            Assert.AreEqual(
                "R001,R002,R003,R004,R005,R006,R007,R008,R009,R012,R010,R011,R013,R014,R015,R016,R018,R020,R028,R019,R021,R022,R026,R027,R030",
                string.Join(",", Filter(r, "action:")));
            Assert.AreEqual("MP02", string.Join(",", Filter(r, "detective:")));
        }

        [Test]
        public void EarlyR030_DoesNotSkipStage4_AndCanRepeat()
        {
            var r = new Rig(_bundle);
            DriveST2(r);
            r.Take();

            r.Ok("S04", ActionKind.Go);
            r.Ok("P01", ActionKind.Talk);
            r.Ok("P02", ActionKind.Talk);
            r.Ok("P02", ActionKind.Talk); // R028 -> I13
            r.Take();

            CardState i13Early = r.S.GetCard("I13");
            Assert.IsNotNull(i13Early, "阶段 2 已发放 I13");
            Assert.AreEqual(CardZone.Board, i13Early.Zone);
            Assert.IsFalse(i13Early.IsParked);

            // 阶段 2 提前执行 R030：成功、留在 ST2、配方标记为已用
            ActionResult early = r.Ok("I13", ActionKind.Investigate);
            Assert.AreEqual("R030", early.RecipeId);
            Assert.AreEqual("ST2", r.S.CurrentNodeId, "提前 R030 不应离开 ST2");
            Seq("提前 R030 事件", new[] { "action:R030" }, r.Take());
            Assert.IsTrue(_bundle.FindRecipe("R030").HasBeenUsed);

            // 已用但不禁用：可重复成功执行
            ActionResult earlyAgain = r.Ok("I13", ActionKind.Investigate);
            Assert.AreEqual("R030", earlyAgain.RecipeId);
            Assert.AreEqual("ST2", r.S.CurrentNodeId, "重复 R030 不应离开 ST2");
            Seq("重复 R030 事件", new[] { "action:R030" }, r.Take());
            Assert.AreEqual(CardZone.Board, r.S.GetCard("I13").Zone, "R030 不消耗 I13");

            // 完成 ST2 收尾 → ST3 → ST4；阶段 2 的 R030 不能计入 ST4
            Assert.IsTrue(r.S.SetDetective("MP02"));
            r.Take();
            r.Ok("P01", ActionKind.Talk, "I10");
            r.Ok("P02", ActionKind.Talk, "I10");
            r.Ok("P02", ActionKind.Talk, "I11");
            r.Take();
            Assert.AreEqual("ST3", r.S.CurrentNodeId);

            r.Ok("I00", ActionKind.Investigate);
            r.Ok("I00", ActionKind.Investigate, "I11");
            r.Take();
            r.PlaceClue("Q05", "culprit", "C23");
            r.PlaceClue("Q05", "weapon", "C28");
            r.PlaceClue("Q05", "evidence", "C34");
            List<string> enterSt4 = r.Take();

            Assert.AreEqual("ST4", r.S.CurrentNodeId);
            Assert.IsFalse(r.S.IsEnded, "阶段 2 执行过的 R030 不能触发 ST4→ST5");
            CollectionAssert.DoesNotContain(enterSt4, "stage:None");
            CollectionAssert.DoesNotContain(enterSt4, "dialogue:VN26");
            CollectionAssert.DoesNotContain(enterSt4, "node:ST5");
            Assert.AreEqual("node:ST4", enterSt4.Count > 0 ? enterSt4[enterSt4.Count - 1] : "(none)");

            // ST4 再执行一次 R030 → 进入 ST5
            ActionResult final = r.Ok("I13", ActionKind.Investigate);
            Assert.AreEqual("R030", final.RecipeId);
            Seq("ST4 再执行→ST5 事件", new[] { "action:R030", "stage:None", "cleared", "dialogue:VN26", "node:ST5" }, r.Take());
            Assert.AreEqual("ST5", r.S.CurrentNodeId);
            Assert.IsTrue(r.S.IsEnded);
            Assert.IsTrue(r.S.IsCaseSolved);
            Assert.IsTrue(_bundle.FindRecipe("R030").HasBeenUsed);
        }

        [Test]
        public void RecipePerformedGate_UnknownTarget_IsGateTargetError()
        {
            CaseBundle bundle = CaseJsonLoader.LoadFromDirectory(Chapter1Directory);
            FlowNodeData st4 = bundle.FindFlowNode("ST4");
            st4.CompletedGate = new Gate { Kind = GateKind.RecipePerformed, TargetId = "R999" };
            bundle.Invalidate();

            List<ContentIssue> issues = bundle.Validate();
            List<ContentIssue> errors = issues.FindAll(i => i.Severity == IssueSeverity.Error);
            Assert.AreEqual(1, errors.Count, "R999 应产生 1 条校验错误：" + string.Join(" | ", errors.ConvertAll(e => e.ToString())));
            Assert.AreEqual("gate-target", errors[0].Code);
            StringAssert.Contains("R999", errors[0].Message);

            // 非法门控不应让会话崩溃或误判
            var session = new CaseSession(bundle);
            session.Start();
            Assert.AreEqual("ST1", session.CurrentNodeId);
            Assert.IsFalse(session.GateHolds(new Gate { Kind = GateKind.RecipePerformed, TargetId = "R030" }));
            Assert.IsFalse(session.GateHolds(st4.CompletedGate));
        }

        // ────────────────────────────────────────────────────────────
        // 新字段 / 门控边界语义（最小自定义 bundle，不依赖数据侧）
        // ────────────────────────────────────────────────────────────

        [Test]
        public void QuestionBook_AddAt_InsertsAtFrontAndClamps()
        {
            var book = new QuestionBookModel();
            var added = new List<string>();
            var removed = new List<string>();
            book.PageAdded += p => added.Add(p.Id);
            book.PageRemoved += p => removed.Add(p.Id);

            book.Add(new QuestionPageData { Id = "Q01", Title = "Q01" });
            book.Add(new QuestionPageData { Id = "Q02", Title = "Q02" });
            QuestionPageModel q01 = book.Find("Q01");
            Assert.AreSame(q01, book.Add(new QuestionPageData { Id = "Q01", Title = "Q01" }), "已存在页应幂等返回原实例");
            CollectionAssert.AreEqual(new[] { "Q01", "Q02" }, added, "重复 Add 不应再触发 PageAdded");

            book.Add(new QuestionPageData { Id = "Q03", Title = "Q03" });
            book.AddAt(new QuestionPageData { Id = "Q04", Title = "Q04" }, 0);
            CollectionAssert.AreEqual(new[] { "Q04", "Q01", "Q02", "Q03" }, book.Pages.Select(p => p.Id).ToList());
            Assert.AreEqual("Q04", book.Primary.Id);

            book.AddAt(new QuestionPageData { Id = "Q05", Title = "Q05" }, 1);
            CollectionAssert.AreEqual(new[] { "Q04", "Q05", "Q01", "Q02", "Q03" }, book.Pages.Select(p => p.Id).ToList());

            // 夹取与幂等
            book.AddAt(new QuestionPageData { Id = "Q06", Title = "Q06" }, 99);
            Assert.AreEqual("Q06", book.Last.Id, "超界索引应夹到末尾");
            book.AddAt(new QuestionPageData { Id = "Q07", Title = "Q07" }, -5);
            Assert.AreEqual("Q07", book.Primary.Id, "负索引应夹到最前");

            QuestionPageModel moved = book.Find("Q01");
            QuestionPageModel before = book.Find("Q02");
            Assert.AreSame(moved, book.AddAt(new QuestionPageData { Id = "Q01", Title = "Q01" }, 0), "已存在页 AddAt 返回原实例");
            CollectionAssert.AreEqual(new[] { "Q07", "Q04", "Q05", "Q01", "Q02", "Q03", "Q06" }, book.Pages.Select(p => p.Id).ToList(), "已存在页不应被移动或重复");

            Assert.IsTrue(book.Remove("Q02"));
            CollectionAssert.AreEqual(new[] { "Q02" }, removed, "Remove 应触发 PageRemoved");
            Assert.IsFalse(book.Remove("Q02"), "重复 Remove 返回 false");
            CollectionAssert.AreEqual(new[] { "Q02" }, removed, "重复 Remove 不应再触发事件");
            Assert.IsNull(new QuestionBookModel().Primary, "空问题本 Primary 应为 null");
        }

        [Test]
        public void MultiPage_AddToFront_KeepsGivenOrder()
        {
            var b = new CaseBundle
            {
                Case = new CaseMeta { Id = "t11", StartSceneId = "S00", StartingDetectiveId = "D1" },
                Flow = new FlowData { StartNodeId = "A1" },
            };
            b.Detectives.Add(new DetectiveData { Id = "D1" });
            foreach (string id in new[] { "A", "B", "C", "D", "E" })
            {
                b.QuestionPages.Add(new QuestionPageData { Id = id, Title = id });
            }

            b.Flow.Nodes.Add(new FlowNodeData
            {
                Id = "A1", Kind = FlowNodeKind.Stage, CaseStage = CaseStage.Stage1,
                AddQuestionPageIds = new List<string> { "A" },
                SetFlags = new List<string> { "go1" },
                CompletedGate = new Gate { Kind = GateKind.FlagSet, TargetId = "go1" },
                NextNodeId = "A2",
            });
            b.Flow.Nodes.Add(new FlowNodeData
            {
                Id = "A2", Kind = FlowNodeKind.Stage, CaseStage = CaseStage.Stage1,
                AddQuestionPageIds = new List<string> { "B", "C" },
                AddQuestionPagesToFront = true,
                SetFlags = new List<string> { "go2" },
                CompletedGate = new Gate { Kind = GateKind.FlagSet, TargetId = "go2" },
                NextNodeId = "A3",
            });
            b.Flow.Nodes.Add(new FlowNodeData
            {
                Id = "A3", Kind = FlowNodeKind.Stage, CaseStage = CaseStage.Stage1,
                RemoveQuestionPageIds = new List<string> { "A" },
                AddQuestionPageIds = new List<string> { "D", "E" },
                AddQuestionPagesToFront = true,
                SetFlags = new List<string> { "go3" },
                CompletedGate = new Gate { Kind = GateKind.FlagSet, TargetId = "go3" },
                NextNodeId = "A4",
            });
            b.Flow.Nodes.Add(new FlowNodeData { Id = "A4", Kind = FlowNodeKind.Ending, CaseStage = CaseStage.None });

            var r = new Rig(b);
            r.S.Start();
            // Start 内 EnterNode 调 RunAfterMutation 时 _enteringNode 为真，不会在 Start 内链式进入下一节点；
            // 真实流程由行动触发 EvaluateFlow，这里手动推进以验证链式与页序。
            Assert.AreEqual("A1", r.S.CurrentNodeId);
            r.S.EvaluateFlow();

            Assert.AreEqual("A4", r.S.CurrentNodeId, "A1→A2→A3→A4 应链式进入");
            CollectionAssert.AreEqual(new[] { "D", "E", "B", "C" }, r.Pages(), "AddQuestionPagesToFront 应按给定顺序插到最前");
            Assert.AreEqual("D", r.S.QuestionBook.Primary.Id);
            Assert.AreEqual("A,B,C,D,E", string.Join(",", Filter(r, "pageAdded:")));
            Assert.AreEqual("A", string.Join(",", Filter(r, "pageRemoved:")));
            Assert.IsTrue(r.S.IsEnded);
        }

        [Test]
        public void RemoveNonPersonCards_RemovesBeforeGranting()
        {
            var b = new CaseBundle
            {
                Case = new CaseMeta
                {
                    Id = "t12", StartSceneId = "S00", StartingDetectiveId = "D1",
                    StartingCardIds = new List<string> { "I1", "P1" },
                },
                Flow = new FlowData { StartNodeId = "N1" },
            };
            b.Detectives.Add(new DetectiveData { Id = "D1" });
            b.Cards.Add(new CardData { Id = "I1", DisplayName = "I1", Category = CardCategory.Item });
            b.Cards.Add(new CardData { Id = "P1", DisplayName = "P1", Category = CardCategory.Person });
            b.Cards.Add(new CardData { Id = "I2", DisplayName = "I2", Category = CardCategory.Item });

            b.Flow.Nodes.Add(new FlowNodeData
            {
                Id = "N1", Kind = FlowNodeKind.Stage, CaseStage = CaseStage.Stage1,
                RemoveNonPersonCards = true,
                GrantCardIds = new List<string> { "I2", "P1" },
                SetFlags = new List<string> { "go1" },
                CompletedGate = new Gate { Kind = GateKind.FlagSet, TargetId = "go1" },
                NextNodeId = "N2",
            });
            b.Flow.Nodes.Add(new FlowNodeData { Id = "N2", Kind = FlowNodeKind.Ending, CaseStage = CaseStage.None });

            var r = new Rig(b);
            r.S.Start();

            // 先移除旧非人物卡 I1，再发放 I2/P1；P1 是人物卡保留，不被同节点移除误删
            Seq("Start 事件：先移除后发放", new[] { "stage:Stage1", "removed:I1", "arrived:I2", "node:N1", "gameStarted" }, r.Take());
            Assert.AreEqual("N1", r.S.CurrentNodeId);
            r.S.EvaluateFlow();
            Seq("EvaluateFlow 进入 N2", new[] { "stage:None", "node:N2" }, r.Take());
            Assert.AreEqual("N2", r.S.CurrentNodeId);

            Assert.IsNull(r.S.GetCard("I1"), "旧非人物卡应被移除");
            CardState p1 = r.S.GetCard("P1");
            Assert.IsNotNull(p1, "P1 人物卡应保留");
            Assert.AreEqual(CardZone.Hand, p1.Zone);
            Assert.IsTrue(p1.IsFaceUp);
            Assert.IsTrue(p1.IsUsable);
            CardState i2 = r.S.GetCard("I2");
            Assert.IsNotNull(i2, "I2 为本节点新发，不应被同节点移除误删");
            Assert.AreEqual(CardZone.Board, i2.Zone);
            Assert.IsTrue(i2.IsFaceUp);
            Assert.IsTrue(i2.IsUsable);
            CollectionAssert.AreEqual(new[] { "P1", "I2" }, r.Cards());
        }

        [Test]
        public void RecipePerformedGate_IsNodeScoped_AndRepeatableRecipeWorks()
        {
            var b = new CaseBundle
            {
                Case = new CaseMeta { Id = "t13", StartSceneId = "S00", StartingDetectiveId = "MP01" },
                Flow = new FlowData { StartNodeId = "A1" },
            };
            b.Detectives.Add(new DetectiveData { Id = "MP01" });
            b.Detectives.Add(new DetectiveData { Id = "MP02" });
            b.Cards.Add(new CardData { Id = "I1", DisplayName = "I1", Category = CardCategory.Item });
            b.Cards.Add(new CardData { Id = "I2", DisplayName = "I2", Category = CardCategory.Item });
            b.Cards.Add(new CardData { Id = "P1", DisplayName = "P1", Category = CardCategory.Person });
            b.Recipes.Add(new RecipeData
            {
                Id = "R1", Action = ActionKind.Investigate, PrimaryCardId = "I1",
                RequiredCaseStage = CaseStage.Stage1, RequiredDetectiveId = "MP01",
                ConsumedCardIds = new List<string> { "I1" },
            });
            b.Recipes.Add(new RecipeData
            {
                Id = "R2", Action = ActionKind.Investigate, PrimaryCardId = "I2",
                RequiredCaseStage = CaseStage.Stage1, RequiredDetectiveId = "MP02",
                // 不消耗 I2：对齐 R030 的“已用但不禁用、可重复成功执行”语义
            });

            b.Flow.Nodes.Add(new FlowNodeData
            {
                Id = "A1", Kind = FlowNodeKind.Stage, CaseStage = CaseStage.Stage1,
                GrantCardIds = new List<string> { "I1", "P1", "I2" },
                SetFlags = new List<string> { "go1" },
                CompletedGate = new Gate { Kind = GateKind.FlagSet, TargetId = "go1" },
                NextNodeId = "A2",
            });
            b.Flow.Nodes.Add(new FlowNodeData
            {
                Id = "A2", Kind = FlowNodeKind.Stage, CaseStage = CaseStage.Stage1,
                CompletedGate = new Gate { Kind = GateKind.RecipePerformed, TargetId = "R1" },
                NextNodeId = "A3",
            });
            b.Flow.Nodes.Add(new FlowNodeData
            {
                Id = "A3", Kind = FlowNodeKind.Stage, CaseStage = CaseStage.Stage1,
                CompletedGate = new Gate { Kind = GateKind.RecipePerformed, TargetId = "R2" },
                NextNodeId = "A4",
            });
            b.Flow.Nodes.Add(new FlowNodeData { Id = "A4", Kind = FlowNodeKind.Ending, CaseStage = CaseStage.None });

            var r = new Rig(b);
            r.S.Start();
            Assert.AreEqual("A1", r.S.CurrentNodeId);
            r.Take();
            r.S.EvaluateFlow();
            Assert.AreEqual("A2", r.S.CurrentNodeId);
            Seq("进入 A2 事件", new[] { "node:A2" }, r.Take());

            // 失败的行动不能算“已执行配方”
            ActionResult wrong = r.Do("I2", ActionKind.Investigate);
            Assert.AreEqual(ActionFailure.WrongDetective, wrong.Failure);
            Assert.IsFalse(b.FindRecipe("R2").HasBeenUsed);
            Seq("失败无事件", new string[0], r.Take());
            Assert.AreEqual("A2", r.S.CurrentNodeId);

            // 先做 R2：R2 成功但当前节点门控要 R1，不推进
            Assert.IsTrue(r.S.SetDetective("MP02"));
            r.Take();
            ActionResult r2first = r.Ok("I2", ActionKind.Investigate);
            Assert.AreEqual("R2", r2first.RecipeId);
            Assert.AreEqual("A2", r.S.CurrentNodeId, "当前节点门控要 R1，做了 R2 不应推进");
            Seq("R2 事件", new[] { "action:R2" }, r.Take());

            // 做 R1 → 进入 A3；R2 是进入 A3 之前做的，不能算进 A3 的节点作用域
            Assert.IsTrue(r.S.SetDetective("MP01"));
            r.Take();
            ActionResult r1 = r.Ok("I1", ActionKind.Investigate);
            Assert.AreEqual("R1", r1.RecipeId);
            Assert.AreEqual("A3", r.S.CurrentNodeId, "R1 满足 A2 门控 → 进入 A3");
            Seq("R1 事件", new[] { "action:R1", "node:A3" }, r.Take());
            Assert.AreEqual("A3", r.S.CurrentNodeId, "进入 A3 后 R2 不计入（RecipePerformed 按当前节点进入后计数）");

            // 在 A3 再执行 R2 → 进入 A4；已用配方仍可重复成功执行
            Assert.IsTrue(r.S.SetDetective("MP02"));
            r.Take();
            ActionResult r2again = r.Ok("I2", ActionKind.Investigate);
            Assert.AreEqual("R2", r2again.RecipeId, "R2 已用但不禁用，应重复成功");
            Assert.AreEqual("A4", r.S.CurrentNodeId);
            Assert.IsTrue(r.S.IsEnded);
            Seq("R2→终局事件", new[] { "action:R2", "stage:None", "node:A4" }, r.Take());
            Assert.IsTrue(b.FindRecipe("R1").HasBeenUsed);
            Assert.IsTrue(b.FindRecipe("R2").HasBeenUsed);

            ActionResult afterEnd = r.Do("I2", ActionKind.Investigate);
            Assert.AreEqual(ActionFailure.CaseClosed, afterEnd.Failure);
            Seq("终局后无事件", new string[0], r.Take());
        }

        // ────────────────────────────────────────────────────────────
        // 主链驱动（与 Temp/core-engine/harness 的验证脚本同一套动作）
        // ────────────────────────────────────────────────────────────

        private static void DriveST1(Rig r)
        {
            r.S.Start();
            r.Ok("I00", ActionKind.Investigate);
            r.Ok("I01", ActionKind.Investigate);
            r.Ok("I02", ActionKind.Investigate);
            r.Ok("I03", ActionKind.Investigate);
            r.Ok("I04", ActionKind.Investigate);
            r.Ok("I05", ActionKind.Investigate);
            r.Ok("I06", ActionKind.Investigate);
            r.Ok("I07", ActionKind.Investigate);
            r.Ok("I08", ActionKind.Investigate);
            r.Ok("I09", ActionKind.Investigate);
            r.Ok("S02", ActionKind.Go);
            r.Ok("P06", ActionKind.Talk);
            r.Ok("S00", ActionKind.Go);
            r.Ok("S03", ActionKind.Go);
            r.Ok("P07", ActionKind.Talk);
            r.PlaceClue("Q03", "motive", "C05");
            r.PlaceClue("Q03", "motive_money", "C04");
            r.PlaceClue("Q03", "appearance", "C17");
        }

        private static void DriveST2(Rig r)
        {
            DriveST1(r);
            r.S.ReleaseDeferredCardGrants();
        }

        private static void DriveST3(Rig r)
        {
            DriveST2(r);
            r.Ok("S04", ActionKind.Go);
            r.Ok("P01", ActionKind.Talk);
            r.Ok("P02", ActionKind.Talk);
            r.Ok("P02", ActionKind.Talk);
            r.S.SetDetective("MP02");
            r.Ok("P01", ActionKind.Talk, "I10");
            r.Ok("P02", ActionKind.Talk, "I10");
            r.Ok("P02", ActionKind.Talk, "I11");
        }

        private static void DriveST4(Rig r)
        {
            DriveST3(r);
            r.Ok("I00", ActionKind.Investigate);
            r.Ok("I00", ActionKind.Investigate, "I11");
            r.PlaceClue("Q05", "culprit", "C23");
            r.PlaceClue("Q05", "weapon", "C28");
            r.PlaceClue("Q05", "evidence", "C34");
        }

        // ────────────────────────────────────────────────────────────
        // 断言 / 工具
        // ────────────────────────────────────────────────────────────

        private static List<string> Filter(Rig r, string prefix)
        {
            return r.All
                .Where(e => e.StartsWith(prefix, StringComparison.Ordinal))
                .Select(e => e.Substring(prefix.Length))
                .ToList();
        }

        private static void Seq(string what, IEnumerable<string> expected, IEnumerable<string> actual)
        {
            List<string> e = expected.ToList();
            List<string> a = actual.ToList();
            Assert.AreEqual(string.Join(",", e), string.Join(",", a), what);
        }

        /// <summary>会话 + 事件记录（事件格式与 Temp/core-engine/harness 的验证脚本一致）。</summary>
        private sealed class Rig
        {
            public readonly CaseSession S;
            public readonly List<string> All = new List<string>();
            public readonly List<string> Ev = new List<string>();

            public Rig(CaseBundle bundle)
            {
                S = new CaseSession(bundle);
                S.GameStarted += () => Rec("gameStarted");
                S.CardArrived += c => Rec("arrived:" + c.Id);
                S.CardsCleared += () => Rec("cleared");
                S.CardsRemoved += ids => Rec("removed:" + string.Join(",", ids));
                S.DialogueRequested += id => Rec("dialogue:" + id);
                S.NewspaperTriggered += id => Rec("newspaper:" + id);
                S.QuestionPageAdded += p => Rec("pageAdded:" + p.Id);
                S.QuestionPageRemoved += p => Rec("pageRemoved:" + p.Id);
                S.QuestionPageCompleted += (id, ok) => Rec("completed:" + id + ":" + ok);
                S.CaseFilled += ok => Rec("caseFilled:" + ok);
                S.SceneChanged += id => Rec("scene:" + id);
                S.ActionResolved += r => Rec("action:" + (r.RecipeId ?? r.PrimaryCardId));
                S.CaseStageChanged += st => Rec("stage:" + st);
                S.FlowNodeEntered += n => Rec("node:" + n.Id);
                S.DetectiveChanged += d => Rec("detective:" + d.Id);
            }

            private void Rec(string e)
            {
                All.Add(e);
                Ev.Add(e);
            }

            public List<string> Take()
            {
                var copy = new List<string>(Ev);
                Ev.Clear();
                return copy;
            }

            public List<string> Cards()
            {
                return S.Cards.Select(c => c.Id).ToList();
            }

            public List<string> Pages()
            {
                return S.QuestionBook.Pages.Select(p => p.Id).ToList();
            }

            public ActionResult Do(string cardId, ActionKind action, params string[] context)
            {
                EnsureUp(cardId);
                foreach (string c in context)
                {
                    EnsureUp(c);
                }

                return context.Length == 0
                    ? S.Perform(cardId, action)
                    : S.Perform(cardId, action, new List<string>(context));
            }

            public ActionResult Ok(string cardId, ActionKind action, params string[] context)
            {
                ActionResult result = Do(cardId, action, context);
                Assert.IsTrue(
                    result.Success,
                    "Perform(" + cardId + ", " + action + (context.Length > 0 ? ", " + string.Join(",", context) : "") + ") 失败: " + result.Failure + " / " + result.Message);
                return result;
            }

            public bool PlaceClue(string pageId, string slotId, string clueId)
            {
                bool ok = S.PlaceClueAnswer(pageId, slotId, clueId);
                Assert.IsTrue(ok, "PlaceClueAnswer(" + pageId + ", " + slotId + ", " + clueId + ") 返回 false");
                return ok;
            }

            private void EnsureUp(string cardId)
            {
                CardState card = S.GetCard(cardId);
                if (card != null && !card.IsFaceUp && card.Zone != CardZone.Consumed)
                {
                    S.Reveal(cardId);
                }
            }
        }
    }
}
