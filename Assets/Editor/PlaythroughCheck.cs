using System.Collections.Generic;
using System.IO;
using System.Text;
using CoolingGame.Core;
using CoolingGame.Runtime.Data;
using UnityEditor;
using UnityEngine;

namespace CoolingGame.Editor
{
    /// <summary>
    /// 按 Documents/通关模拟.md 跑一遍第一章，确认每个配方都能走通、能推进到 ST4。
    /// 只是验证工具，不碰任何剧本数据。
    /// </summary>
    public static class PlaythroughCheck
    {
        [MenuItem("Tools/检查第一章通关")]
        public static void Run()
        {
            string dir = Path.Combine(Application.dataPath, "Resources/Cases/Chapter1");
            CaseBundle bundle = CaseJsonLoader.LoadFromDirectory(dir);
            var session = new CaseSession(bundle);
            session.Start();

            var log = new StringBuilder();
            int steps = 0;
            int failures = 0;

            void Step(string cardId, ActionKind action, params string[] context)
            {
                steps++;

                // 新发的卡是背面朝上的，玩家会先翻开再操作，这里跟着翻一下（主卡和附加卡都要）
                RevealIfNeeded(cardId);
                for (int i = 0; i < context.Length; i++)
                {
                    RevealIfNeeded(context[i]);
                }

                ActionResult result = context.Length == 0
                    ? session.Perform(cardId, action)
                    : session.Perform(cardId, action, new List<string>(context));

                if (result.Success)
                {
                    log.AppendLine("[OK]   " + cardId + " " + action + " -> " + result.RecipeId);
                }
                else
                {
                    failures++;
                    log.AppendLine("[FAIL] " + cardId + " " + action + " : " + result.Message);
                }
            }

            void Reveal(string cardId)
            {
                session.Reveal(cardId);
            }

            void RevealIfNeeded(string cardId)
            {
                CardState card = session.GetCard(cardId);
                if (card != null && !card.IsFaceUp && card.Zone != CardZone.Consumed)
                {
                    session.Reveal(cardId);
                }
            }

            log.AppendLine("== ST1 ==");

            Step("I00", ActionKind.Investigate);

            Reveal("I01");
            Reveal("I02");
            Step("I01", ActionKind.Investigate);
            Step("I02", ActionKind.Investigate);

            for (int i = 3; i <= 8; i++)
            {
                Reveal("I0" + i);
            }

            Step("I03", ActionKind.Investigate);
            Step("I04", ActionKind.Investigate);
            Step("I05", ActionKind.Investigate);
            Step("I06", ActionKind.Investigate);
            Step("I07", ActionKind.Investigate);
            Step("I08", ActionKind.Investigate);

            Reveal("I09");
            Step("I09", ActionKind.Investigate);

            Reveal("S02");
            Reveal("S03");
            Reveal("P06");
            Reveal("P07");

            Step("S02", ActionKind.Go);
            Step("P06", ActionKind.Talk);
            Step("S00", ActionKind.Go);
            Step("S03", ActionKind.Go);
            Step("P07", ActionKind.Talk);

            log.AppendLine("problem pages: " + session.QuestionBook.Count);
            for (int i = 0; i < session.QuestionBook.Count; i++)
            {
                log.AppendLine("  " + session.QuestionBook.Pages[i].Definition.Id);
            }

            FillQ03(session);

            log.AppendLine("== after Q03 ==");
            log.AppendLine("node=" + session.CurrentNodeId + " scene=" + session.CurrentSceneId);
            DumpTable(session, log);

            log.AppendLine("== ST2 ==");
            log.AppendLine("node=" + session.CurrentNodeId + " scene=" + session.CurrentSceneId);

            if (session.CurrentNodeId == "ST2")
            {
                // 按配方数据：莫里森做开门和基本问话，雪莉做带附加卡的深入问话
                Step("S04", ActionKind.Go);                 // R016 前往教堂 -> P01/P02/S00
                Step("P01", ActionKind.Talk);               // R018 -> I11 + C23/C24
                Step("P02", ActionKind.Talk);               // R020 -> C26/C27/C28
                Step("P02", ActionKind.Talk);               // R028 -> I13

                session.SetDetective("MP02");

                Step("P01", ActionKind.Talk, "I10");        // R019 -> C25
                Step("P02", ActionKind.Talk, "I10");        // R021 -> C29
                Step("P02", ActionKind.Talk, "I11");        // R022 -> C30

                log.AppendLine("after ST2 steps: node=" + session.CurrentNodeId);
            }

            log.AppendLine("== ST3 ==");
            log.AppendLine("node=" + session.CurrentNodeId + " scene=" + session.CurrentSceneId);

            if (session.CurrentNodeId == "ST3")
            {
                Step("P08", ActionKind.Talk);
                Step("I00", ActionKind.Investigate, "I11");

                session.PlaceClueAnswer("Q05", "culprit", "C23");
                session.PlaceClueAnswer("Q05", "weapon", "C28");
                session.PlaceClueAnswer("Q05", "evidence", "C34");
                log.AppendLine("after Q05: node=" + session.CurrentNodeId);
            }

            log.AppendLine("steps=" + steps + " failures=" + failures);
            Debug.Log(log.ToString());
            File.WriteAllText(Path.Combine(Application.dataPath, "..", "Temp", "playthrough.txt"), log.ToString());
        }

        private static void FillQ03(CaseSession session)
        {
            if (session.CurrentNodeId != "ST1")
            {
                return;
            }

            QuestionPageModel page = null;
            for (int i = 0; i < session.QuestionBook.Count; i++)
            {
                if (session.QuestionBook.Pages[i].Definition.Id == "Q03")
                {
                    page = session.QuestionBook.Pages[i];
                    break;
                }
            }

            if (page == null)
            {
                return;
            }

            session.PlaceClueAnswer("Q03", "motive", "C05");
            session.PlaceClueAnswer("Q03", "motive_money", "C04");
            session.PlaceClueAnswer("Q03", "appearance", "C17");
        }

        private static void DumpTable(CaseSession session, StringBuilder log)
        {
            for (int i = 0; i < session.Cards.Count; i++)
            {
                CardState card = session.Cards[i];
                log.AppendLine("  card " + card.Id + " " + card.Zone);
            }
        }
    }
}
