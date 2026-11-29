using System.Collections.Generic;
using System.IO;
using CoolingGame.Core;
using CoolingGame.Runtime.Data;
using NUnit.Framework;
using UnityEngine;

namespace CoolingGame.Tests
{
    /// <summary>
    /// 规则层行为测试。数据走真实的 Chapter1 JSON，不另造样例——
    /// 这样数据一改，规则测试立刻能发现。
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
            CaseSession session = NewSession();

            Assert.AreEqual("ST1", session.CurrentNodeId);
            Assert.AreEqual("S00", session.CurrentSceneId);
            Assert.AreEqual(1, session.Cards.Count);
            Assert.IsTrue(session.Cards[0].IsFaceUp);
            Assert.AreEqual(CardZone.Hand, session.Cards[0].Zone);
            Assert.IsTrue(session.IsStarted);
        }

        [Test]
        public void Investigate_Folder_ProducesChildrenAndConsumesItself()
        {
            CaseSession session = NewSession();
            ActionResult result = session.Perform("I00", ActionKind.Investigate);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("R001", result.RecipeId);
            CollectionAssert.AreEquivalent(
                new[] { "I01", "I02" },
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

            Assert.AreEqual("ST2", session.CurrentNodeId);
            Assert.AreEqual("S04", session.CurrentSceneId, "ST2 要切到教堂");
            Assert.IsNotNull(session.GetCard("MP01"), "ST2 要发莫里森卡");
            Assert.IsNull(session.GetCard("I01"), "ST2 会清空桌面");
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
    }
}
