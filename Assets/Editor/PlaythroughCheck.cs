using System;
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
    /// 按 Documents/Playtest/flow-fix-spec.md 跑一遍第一章新流程（ST1→ST2→ST3→ST4→ST5）：
    /// 场景 A：正常主线（Q03→Q04→Q05→ST4 调查 I13→ST5 结局）；
    /// 场景 B：阶段 2 提前执行 R030，ST4 再执行一次（验证 RecipePerformed 按当前节点计数、R030 可重复）。
    /// 覆盖页面顺序（ST2 [Q04,Q01,Q02] / ST3 [Q05]）、RemoveNonPersonCards 先移除再发放、人物卡保留等。
    /// 只是验证工具，不碰任何剧本数据。
    /// </summary>
    public static class PlaythroughCheck
    {
        [MenuItem("Tools/检查第一章通关")]
        public static void Run()
        {
            string dir = Path.Combine(Application.dataPath, "Resources/Cases/Chapter1");
            CaseBundle bundle = CaseJsonLoader.LoadFromDirectory(dir);

            var log = new StringBuilder();
            int failures = 0;

            log.AppendLine("== 数据契约 ==");
            List<ContentIssue> issues = bundle.Validate();
            if (bundle.HasErrors(issues))
            {
                failures++;
                log.AppendLine("[FAIL] 数据契约存在错误");
                foreach (ContentIssue issue in issues)
                {
                    if (issue.Severity == IssueSeverity.Error)
                    {
                        log.AppendLine("  " + issue);
                    }
                }
            }
            else
            {
                log.AppendLine("[OK]   数据契约无错误");
            }

            log.AppendLine();
            log.AppendLine("== 场景 A：正常主线（ST1→ST2→ST3→ST4→ST5） ==");
            var main = new Runner(bundle, log);
            RunMainChain(main);
            failures += main.Failures;

            log.AppendLine();
            log.AppendLine("== 场景 B：阶段 2 提前执行 R030，ST4 再执行一次 ==");
            var early = new Runner(bundle, log);
            RunEarlyR030(early);
            failures += early.Failures;

            log.AppendLine();
            log.AppendLine("总计: failures=" + failures);
            string text = log.ToString();
            if (failures > 0)
            {
                Debug.LogError(text);
            }
            else
            {
                Debug.Log(text);
            }

            try
            {
                string tempDir = Path.Combine(Application.dataPath, "..", "Temp");
                Directory.CreateDirectory(tempDir);
                File.WriteAllText(Path.Combine(tempDir, "playthrough.txt"), text);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("写入 Temp/playthrough.txt 失败: " + ex.Message);
            }
        }

        // ---------- 场景 A：正常主线 ----------

        private static void RunMainChain(Runner r)
        {
            CaseSession s = r.Session;
            r.Expect("Start 成功", s.Start());
            r.ExpectEq("Start 后节点", "ST1", s.CurrentNodeId);

            DriveST1(r);
            r.ExpectEq("Q03 后进入 ST2", "ST2", s.CurrentNodeId);
            r.ExpectEq("ST2 场景", "S04", s.CurrentSceneId);
            r.ExpectEq("ST2 阶段", CaseStage.Stage2, s.CurrentCaseStage);
            r.ExpectEq("ST2 问题本顺序", "Q04,Q01,Q02", JoinPages(s));
            r.ExpectEq("ST2 Primary", "Q04", PrimaryPageId(s));
            r.Expect(
                "ST2 进入时只发 MP01/MP02/I10/S04，尚未发 P01/P02（要等 R016 的 S04 Go）",
                s.GetCard("MP01") != null && s.GetCard("MP02") != null
                && s.GetCard("I10") != null && s.GetCard("S04") != null
                && s.GetCard("P01") == null && s.GetCard("P02") == null);
            DumpTable(s, r);

            DriveST2Open(r);
            r.Expect("R016 后已发人物卡 P01/P02", s.GetCard("P01") != null && s.GetCard("P02") != null);
            DriveST2Finish(r);
            r.ExpectEq("Q04 后进入 ST3", "ST3", s.CurrentNodeId);
            r.ExpectEq("ST3 场景", "S00", s.CurrentSceneId);
            r.ExpectEq("ST3 问题本顺序", "Q05", JoinPages(s));
            r.Expect(
                "ST3 清桌后重发人物卡 MP01/MP02 与 I00",
                s.GetCard("MP01") != null && s.GetCard("MP02") != null
                && s.GetCard("I00") != null
                && s.GetCard("P01") == null && s.GetCard("P02") == null);
            r.Expect(
                "ST3 重发的 I00 在桌面、正面、可用",
                s.GetCard("I00").Zone == CardZone.Board && s.GetCard("I00").IsFaceUp
                && s.GetCard("I00").IsUsable);
            DumpTable(s, r);

            DriveST3(r);
            r.ExpectEq("Q05 后进入 ST4", "ST4", s.CurrentNodeId);
            r.Expect("ST4 尚未结局", !s.IsEnded);
            // I12/I13 先被 RemoveNonPersonCards 清掉、随即由 GrantCardIds 重新发放，所以这里只断言旧卡消失
            r.Expect(
                "ST4 已移除旧非人物卡 I00/I11（I10/S04/S00 已在 ST3 清桌时移除）",
                s.GetCard("I00") == null && s.GetCard("I11") == null
                && s.GetCard("I10") == null && s.GetCard("S04") == null && s.GetCard("S00") == null);
            r.Expect(
                "ST4 保留人物卡 MP01/MP02 并发放 P08/P02",
                s.GetCard("MP01") != null && s.GetCard("MP02") != null && s.GetCard("P01") == null
                && s.GetCard("P08") != null && s.GetCard("P02") != null);
            r.Expect(
                "ST4 新发 I12 与 I13（桌面、正面、可用）",
                s.GetCard("I12") != null && s.GetCard("I12").Zone == CardZone.Board && s.GetCard("I12").IsUsable
                && s.GetCard("I13") != null && s.GetCard("I13").Zone == CardZone.Board && s.GetCard("I13").IsUsable);
            r.ExpectEq("ST4 问题本仍为 Q05", "Q05", JoinPages(s));
            DumpTable(s, r);

            r.Step("I13", ActionKind.Investigate); // R030 -> ST5
            r.ExpectEq("ST4 调查 I13 后进入 ST5", "ST5", s.CurrentNodeId);
            r.Expect("ST5 已结局", s.IsEnded);
            r.Expect("ST5 已结案", s.IsCaseSolved);
            r.ExpectEq("ST5 阶段", CaseStage.None, s.CurrentCaseStage);
            r.ExpectEq("结局请求 VN26 次数", 1, Count(r.Dialogues, "VN26"));
            r.Expect("ST5 无可用卡", s.GetUsableCards().Count == 0);
            r.Expect("R030 已记录为已执行", s.Bundle.FindRecipe("R030").HasBeenUsed);
            r.Expect("无数据告警", s.DataWarnings.Count == 0);

            ActionResult afterEnd = s.Perform("I13", ActionKind.Investigate);
            r.Expect("Ending 后拒绝继续行动", !afterEnd.Success);
        }

        // ---------- 场景 B：阶段 2 提前执行 R030，ST4 再执行一次 ----------

        private static void RunEarlyR030(Runner r)
        {
            CaseSession s = r.Session;
            r.Expect("Start 成功", s.Start());
            DriveST1(r);
            r.ExpectEq("Q03 后进入 ST2", "ST2", s.CurrentNodeId);

            // 只做到 R028（I13 到手），先不推进到 ST3
            DriveST2Open(r);
            r.Expect("阶段 2 已拿到 I13", s.GetCard("I13") != null && s.GetCard("I13").Zone == CardZone.Board);

            r.Step("I13", ActionKind.Investigate); // 阶段 2 提前执行 R030：应留在 ST2
            r.ExpectEq("阶段 2 提前 R030 后仍在 ST2", "ST2", s.CurrentNodeId);
            r.Expect("提前 R030 已标记已用", s.Bundle.FindRecipe("R030").HasBeenUsed);
            r.Expect("提前 R030 不消耗 I13", s.GetCard("I13") != null && s.GetCard("I13").Zone == CardZone.Board);

            r.Step("I13", ActionKind.Investigate); // 重复执行 R030：R030 必须可重复成功，仍留在 ST2
            r.ExpectEq("重复执行 R030 后仍在 ST2", "ST2", s.CurrentNodeId);

            DriveST2Finish(r);
            r.ExpectEq("Q04 后进入 ST3", "ST3", s.CurrentNodeId);

            DriveST3(r);
            r.ExpectEq("Q05 后进入 ST4", "ST4", s.CurrentNodeId);
            r.Expect(
                "提前 R030 不会让 ST4 直接跳到结局（RecipePerformed 按当前节点进入后计数）",
                !s.IsEnded && Count(r.Dialogues, "VN26") == 0);
            r.Expect(
                "ST4 保留人物卡 MP01/MP02 并保留 P08",
                s.GetCard("MP01") != null && s.GetCard("MP02") != null
                && s.GetCard("P01") == null && s.GetCard("P08") != null);
            r.Expect(
                "ST4 已移除旧非人物卡 I00/I11（I10/S04/S00 已在 ST3 清桌时移除）",
                s.GetCard("I00") == null && s.GetCard("I11") == null
                && s.GetCard("I10") == null && s.GetCard("S04") == null && s.GetCard("S00") == null);
            r.Expect(
                "ST4 重发 I12/I13/P02",
                s.GetCard("I12") != null && s.GetCard("I13") != null && s.GetCard("P02") != null);
            DumpTable(s, r);

            r.Step("I13", ActionKind.Investigate); // ST4 再执行一次 R030 -> ST5
            r.ExpectEq("ST4 再执行 R030 后进入 ST5", "ST5", s.CurrentNodeId);
            r.Expect("ST5 已结局且已结案", s.IsEnded && s.IsCaseSolved);
            r.ExpectEq("结局请求 VN26 次数", 1, Count(r.Dialogues, "VN26"));
            r.Expect("无数据告警", s.DataWarnings.Count == 0);
        }

        // ---------- 分阶段步骤 ----------

        private static void DriveST1(Runner r)
        {
            r.Step("I00", ActionKind.Investigate);
            r.Step("I01", ActionKind.Investigate);
            r.Step("I02", ActionKind.Investigate);
            for (int i = 3; i <= 9; i++)
            {
                r.Step("I0" + i, ActionKind.Investigate);
            }

            r.Step("S02", ActionKind.Go);
            r.Step("P06", ActionKind.Talk);
            r.Step("S00", ActionKind.Go);
            r.Step("S03", ActionKind.Go);
            r.Step("P07", ActionKind.Talk);

            // Q03：动机 C05、动机（钱）C04、外貌 C17
            r.PlaceClue("Q03", "motive", "C05");
            r.PlaceClue("Q03", "motive_money", "C04");
            r.PlaceClue("Q03", "appearance", "C17");
        }

        private static void DriveST2Open(Runner r)
        {
            r.Step("S04", ActionKind.Go);   // R016 -> P01/P02/S00
            r.Step("P01", ActionKind.Talk); // R018 -> I11
            r.Step("P02", ActionKind.Talk); // R020 -> I12
            r.Step("P02", ActionKind.Talk); // R028 -> I13
        }

        private static void DriveST2Finish(Runner r)
        {
            // 按配方数据：莫里森做 R019/R021，雪莉做 R022 -> 触发 Q04 完成
            r.Session.SetDetective("MP02");
            r.Step("P01", ActionKind.Talk, "I10"); // R019
            r.Step("P02", ActionKind.Talk, "I10"); // R021
            r.Step("P02", ActionKind.Talk, "I11"); // R022 -> ST3
        }

        private static void DriveST3(Runner r)
        {
            r.Step("I00", ActionKind.Investigate); // R026 -> C32/C33/I11，不消耗 I00
            r.Step("I00", ActionKind.Investigate, "I11"); // R027 -> C34，不消耗 I00

            // Q05：凶手 C23、凶器 C28、证据 C34
            r.PlaceClue("Q05", "culprit", "C23");
            r.PlaceClue("Q05", "weapon", "C28");
            r.PlaceClue("Q05", "evidence", "C34");
        }

        // ---------- 小工具 ----------

        private sealed class Runner
        {
            public readonly CaseSession Session;
            private readonly StringBuilder _log;
            public readonly List<string> Dialogues = new List<string>();
            public int Steps;
            public int Failures;

            public Runner(CaseBundle bundle, StringBuilder log)
            {
                _log = log;
                Session = new CaseSession(bundle);
                Session.DialogueRequested += Dialogues.Add;
            }

            public void Step(string cardId, ActionKind action, params string[] context)
            {
                Steps++;
                RevealIfNeeded(cardId);
                for (int i = 0; i < context.Length; i++)
                {
                    RevealIfNeeded(context[i]);
                }

                ActionResult result = context.Length == 0
                    ? Session.Perform(cardId, action)
                    : Session.Perform(cardId, action, new List<string>(context));

                if (result.Success)
                {
                    _log.AppendLine(
                        "  [OK]   " + cardId + " " + action
                        + (context.Length == 0 ? "" : " +" + string.Join(",", context))
                        + " -> " + result.RecipeId);
                }
                else
                {
                    Failures++;
                    _log.AppendLine("  [FAIL] " + cardId + " " + action + " : " + result.Message);
                }
            }

            public void PlaceClue(string pageId, string slotId, string clueId)
            {
                Steps++;
                if (Session.PlaceClueAnswer(pageId, slotId, clueId))
                {
                    _log.AppendLine("  [OK]   线索 " + clueId + " -> " + pageId + "/" + slotId);
                }
                else
                {
                    Failures++;
                    _log.AppendLine("  [FAIL] 线索 " + clueId + " 无法放入 " + pageId + "/" + slotId);
                }
            }

            public void Expect(string what, bool condition)
            {
                if (condition)
                {
                    _log.AppendLine("  [OK]   " + what);
                }
                else
                {
                    Failures++;
                    _log.AppendLine("  [FAIL] " + what);
                }
            }

            public void ExpectEq(string what, object expected, object actual)
            {
                Expect(what + "（期望 " + expected + "，实际 " + actual + "）", Equals(expected, actual));
            }

            public void Note(string text)
            {
                _log.AppendLine(text);
            }

            private void RevealIfNeeded(string cardId)
            {
                CardState card = Session.GetCard(cardId);
                if (card != null && !card.IsFaceUp && card.Zone != CardZone.Consumed)
                {
                    Session.Reveal(cardId);
                }
            }
        }

        private static string JoinPages(CaseSession session)
        {
            var ids = new List<string>();
            for (int i = 0; i < session.QuestionBook.Count; i++)
            {
                ids.Add(session.QuestionBook.Pages[i].Definition.Id);
            }

            return string.Join(",", ids);
        }

        private static string PrimaryPageId(CaseSession session)
        {
            return session.QuestionPage != null ? session.QuestionPage.Definition.Id : null;
        }

        private static bool IsParked(CardState card)
        {
            return card != null && card.Zone == CardZone.Consumed && card.IsParked;
        }

        private static int Count(List<string> list, string value)
        {
            int n = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == value)
                {
                    n++;
                }
            }

            return n;
        }

        private static void DumpTable(CaseSession session, Runner r)
        {
            var parts = new List<string>();
            for (int i = 0; i < session.Cards.Count; i++)
            {
                CardState card = session.Cards[i];
                parts.Add(card.Id + "(" + card.Zone + (card.IsParked ? ",收起" : "") + ")");
            }

            r.Note("  桌面: " + string.Join(" ", parts));
        }
    }
}
