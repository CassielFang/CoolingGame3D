using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CoolingGame.Core;
using CoolingGame.Runtime.Data;

internal static class Program
{
    private static readonly List<string> Log = new List<string>();
    private static readonly List<string> Failures = new List<string>();
    private static string Root;
    private static CaseBundle B;

    private static int Main(string[] args)
    {
        Root = args.Length > 0
            ? Path.GetFullPath(args[0])
            : @"D:\Project\ProfessionalGameProject\MiChengShuangTan3D";
        string dataDir = Path.Combine(Root, "Assets", "Resources", "Cases", "Chapter1");
        Line("根目录: " + Root);
        Line("数据目录: " + dataDir);

        try
        {
            B = CaseJsonLoader.LoadFromDirectory(dataDir);
            Header("1. 静态数据与流程契约");
            DataChecks();
            RunScenario(false);
            RunScenario(true);
        }
        catch (Exception ex)
        {
            Fail("未完成: " + ex);
        }

        Header("结果");
        foreach (string f in Failures)
        {
            Line("  FAIL: " + f);
        }
        Line(Failures.Count == 0 ? "全部通过。" : "失败 " + Failures.Count + " 项。");

        string outPath = Path.Combine(Root, "Documents", "Playtest", "data", "verify_newflow_result.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllLines(outPath, Log, new UTF8Encoding(false));
        return Failures.Count == 0 ? 0 : 1;
    }

    private static void DataChecks()
    {
        List<ContentIssue> issues = B.Validate();
        foreach (ContentIssue issue in issues)
        {
            Line("  " + issue);
        }
        Check(issues.All(i => i.Severity != IssueSeverity.Error), "CaseBundle.Validate 无错误");
        Line("数据量: cards=" + B.Cards.Count + " clues=" + B.Clues.Count + " recipes=" + B.Recipes.Count
             + " pages=" + B.QuestionPages.Count + " dialogues=" + B.Dialogues.Count
             + " newspapers=" + B.Newspapers.Count + " flows=" + B.Flow.Nodes.Count);

        Check(B.FindCard("I12") != null, "I12 存在");
        Check(B.FindCard("I12") != null && B.FindCard("I12").Category.ToString() == "Item", "I12 类别为 Item");
        Check(B.FindCard("P03") == null, "P03 仍被排除");
        Check(B.FindCard("I11") != null && B.FindCard("I11").CrossScene, "I11.CrossScene=true");

        RecipeData r020 = B.FindRecipe("R020");
        Check(r020 != null && r020.OutputCardIds.Contains("I12"), "R020 输出 I12");
        Check(B.FindRecipe("R001") != null && B.FindRecipe("R001").ShowDialogueIds.Count == 0, "R001 不再播放 VN04/VN05");
        Check(B.FindRecipe("R002") != null && B.FindRecipe("R002").ShowDialogueIds.Contains("VN04"), "R002 播放 VN04");
        Check(B.FindRecipe("R003") != null && B.FindRecipe("R003").ShowDialogueIds.Contains("VN05"), "R003 播放 VN05");

        string openingId = B.Case.OpeningDialogueId;
        DialogueScript opening = string.IsNullOrEmpty(openingId) ? null : B.FindDialogue(openingId);
        Check(opening != null && opening.Lines.Count > 0, "OpeningDialogueId 指向存在的对话: " + (openingId ?? "<null>"));
        Check(opening != null && opening.Lines.Count > 0
              && opening.Lines[0].Kind == DialogueLineKind.BlackScreen
              && opening.Lines[0].Text.Contains("1894年9月"),
              "开场黑屏文本为设定内容 (1894年9月)");

        FlowNodeData st1 = B.FindFlowNode("ST1");
        FlowNodeData st2 = B.FindFlowNode("ST2");
        FlowNodeData st3 = B.FindFlowNode("ST3");
        FlowNodeData st4 = B.FindFlowNode("ST4");
        FlowNodeData st5 = B.FindFlowNode("ST5");
        Check(st1 != null && st2 != null && st3 != null && st4 != null && st5 != null, "流程节点 ST1..ST5 均存在");
        if (st2 != null)
        {
            Line("ST2: " + DescribeNode(st2));
            DialogueScript st2Enter = string.IsNullOrEmpty(st2.EnterDialogueId) ? null : B.FindDialogue(st2.EnterDialogueId);
            Check(st2.EnterDialogueId != null, "ST2 有 EnterDialogueId");
            Check(st2Enter != null && st2Enter.Lines.Count > 0
                  && st2Enter.Lines[0].Kind == DialogueLineKind.BlackScreen
                  && st2Enter.Lines[0].Text.Trim() == "三天后",
                  "ST2 EnterDialogue 为“三天后”黑屏");
            Check(st2.RemoveQuestionPageIds.Contains("Q03"), "ST2 移除 Q03");
            Check(st2.AddQuestionPageIds.Contains("Q04"), "ST2 添加 Q04");
            Check(st2.AddQuestionPagesToFront, "ST2 AddQuestionPagesToFront=true");
            Check(st2.GrantCardIds.Contains("S04") && st2.GrantCardIds.Contains("MP01")
                  && st2.GrantCardIds.Contains("MP02") && st2.GrantCardIds.Contains("I10"),
                  "ST2 发放 MP01/MP02/I10/S04");
            Check(st2.CompletedGate != null && st2.CompletedGate.Kind == GateKind.QuestionPageCompleted
                  && st2.CompletedGate.TargetId == "Q04", "ST2 完成门为 Q04");
            Check(st1.CompletedDialogueId == "VN01" && st1.NextNodeId == "ST2",
                  "ST1 完成播放 VN01 并进入 ST2");
            Check(st2.CompletedDialogueId == "VN02", "ST2 完成播放 VN02");
            Check(st2.CompletedNewspaperId == "N03", "ST2 完成触发 N03");
            Check(st2.NextNodeId == "ST3", "ST2 Next=ST3");
        }
        if (st3 != null)
        {
            Line("ST3: " + DescribeNode(st3));
            Check(st3.RemoveQuestionPageIds.Contains("Q01") && st3.RemoveQuestionPageIds.Contains("Q02")
                  && st3.RemoveQuestionPageIds.Contains("Q04"), "ST3 移除 Q01/Q02/Q04");
            Check(st3.AddQuestionPageIds.Contains("Q05"), "ST3 添加 Q05");
            Check(st3.GrantCardIds.Contains("I00ST3"), "ST3 发放 I00ST3");
            Check(!st3.GrantCardIds.Contains("P08"), "ST3 不再发放 P08");
            Check(st3.CompletedGate != null && st3.CompletedGate.Kind == GateKind.QuestionPageCompleted
                  && st3.CompletedGate.TargetId == "Q05", "ST3 完成门为 Q05");
            Check(string.IsNullOrEmpty(st3.CompletedDialogueId), "ST3 完成无对话");
            Check(string.IsNullOrEmpty(st3.CompletedNewspaperId), "ST3 完成无报纸");
            Check(st3.NextNodeId == "ST4", "ST3 Next=ST4");
        }
        if (st4 != null)
        {
            Line("ST4: " + DescribeNode(st4));
            Check(st4.Kind == FlowNodeKind.Stage && st4.RemoveNonPersonCards, "ST4 为 Stage 且 RemoveNonPersonCards=true");
            Check(st4.GrantCardIds.Contains("P08") && st4.GrantCardIds.Contains("I12")
                  && st4.GrantCardIds.Contains("I13") && st4.GrantCardIds.Contains("P02"),
                  "ST4 发放 P08/I12/I13/P02");
            Check(st4.CompletedGate != null && st4.CompletedGate.Kind == GateKind.RecipePerformed
                  && st4.CompletedGate.TargetId == "R030", "ST4 完成门为 RecipePerformed:R030");
            Check(st4.NextNodeId == "ST5", "ST4 Next=ST5");
            Check(string.IsNullOrEmpty(st4.EnterDialogueId), "ST4 进入无对话");
        }
        if (st5 != null)
        {
            Line("ST5: " + DescribeNode(st5));
            Check(st5.Kind == FlowNodeKind.Ending, "ST5 为 Ending");
            Check(st5.ClearCards, "ST5 ClearCards=true");
            Check(st5.EnterDialogueId == "VN26", "ST5 进入播放 VN26");
            Check(string.IsNullOrEmpty(st5.NextNodeId), "ST5 无 Next");
        }
        Check(B.FindDialogue("VN26") != null, "VN26 存在");
    }

    private static void RunScenario(bool earlyR30)
    {
        Header(earlyR30
            ? "2. 场景A：阶段2提前获得 I13 并调查 R030，之后再完成 Q05"
            : "3. 场景B：正常流程（不在阶段2提前调查 I13）");
        Sim sim = new Sim(earlyR30 ? "A-earlyR30" : "B-normal");
        CaseSession S = sim.S;

        // 开场
        S.Start();
        Check(S.CurrentNodeId == "ST1", "Start 后节点 ST1");
        Check(sim.CountDialogue(B.Case.OpeningDialogueId) == 1, "Start 请求开场黑屏对话");
        Line("开场事件: " + string.Join(" | ", sim.Events));
        Line("初始卡: " + sim.Usable());

        // ST1
        sim.Do("I00", ActionKind.Investigate);
        Check(sim.CountDialogue("VN04") == 0 && sim.CountDialogue("VN05") == 0, "R001 不触发 VN04/VN05");
        sim.Do("I01", ActionKind.Investigate);
        Check(sim.CountDialogue("VN04") == 1, "调查 I01 触发 VN04");
        sim.Do("I02", ActionKind.Investigate);
        Check(sim.CountDialogue("VN05") == 1, "调查 I02 触发 VN05");
        foreach (string id in new[] { "I03", "I04", "I05", "I06", "I07", "I08", "I09" })
        {
            sim.Do(id, ActionKind.Investigate);
        }
        sim.Do("S02", ActionKind.Go);
        sim.Do("P06", ActionKind.Talk);
        sim.Do("S00", ActionKind.Go);
        sim.Do("S03", ActionKind.Go);
        sim.Do("P07", ActionKind.Talk);
        Line("填 Q03 前页面: " + sim.Pages());
        sim.Answer("Q03", "motive", "C05");
        sim.Answer("Q03", "motive_money", "C04");
        sim.Answer("Q03", "appearance", "C17");

        Check(S.CurrentNodeId == "ST2", "Q03 完成进入 ST2");
        Check(S.QuestionBook.Find("Q03") == null, "ST2 后 Q03 已移除");
        string st2Pages = string.Join(",", S.QuestionBook.Pages.Select(p => p.Id));
        Check(st2Pages == "Q04,Q01,Q02", "ST2 页面应为 Q04,Q01,Q02（实际 " + st2Pages + "）");
        Check(S.QuestionPage != null && S.QuestionPage.Id == "Q04", "ST2 Primary=Q04");
        Check(sim.CountDialogue("VN01") == 1, "ST2 进入前播放 VN01");
        string st2Enter = B.FindFlowNode("ST2").EnterDialogueId;
        Check(sim.CountDialogue(st2Enter) == 1, "ST2 进入播放三天后黑屏");
        Check(sim.CountNews("N03") == 0, "ST2 进入时 N03 尚未触发");
        Check(S.GetCard("P08") == null, "ST2 未发放 P08");
        Check(S.GetCard("MP01") != null && S.GetCard("MP02") != null && S.GetCard("I10") != null
              && S.GetCard("S04") != null, "ST2 发放 MP01/MP02/I10/S04");
        Check(S.GetCard("P01") == null && S.GetCard("P02") == null, "ST2 初始没有 P01/P02（需要 S04 Go）");

        // ST2: S04 Go -> P01/P02，教堂票用掉收走，不发回程票（回警局由 ST3 剧情跳转）
        sim.SetDetective("MP01");
        ActionResult go = sim.Do("S04", ActionKind.Go);
        Check(go.RecipeId == "R016", "S04 Go(MP01) 走 R016");
        Check(S.GetCard("P01") != null && S.GetCard("P02") != null, "R016 发放 P01/P02");
        Check(S.GetCard("S04") != null && S.GetCard("S04").Zone == CardZone.Consumed, "R016 用掉教堂票 S04");
        Check(S.GetCard("S00") == null, "R016 不发回程票 S00");

        ActionResult p01Talk = sim.Do("P01", ActionKind.Talk);
        Check(p01Talk.RecipeId == "R018", "P01 Talk(MP01) 走 R018");
        Check(S.GetCard("I11") != null, "R018 产出 I11");

        bool earlyR30Done = false;
        if (earlyR30)
        {
            ActionResult p02a = sim.Do("P02", ActionKind.Talk);
            Check(p02a.RecipeId == "R020", "P02 Talk(MP01) 走 R020");
            Check(S.GetCard("I12") != null, "R020 产出 I12");
            ActionResult p02b = sim.Do("P02", ActionKind.Talk);
            Check(p02b.RecipeId == "R028", "P02 Talk(MP01) 再次执行走 R028");
            Check(S.GetCard("I13") != null, "阶段2提前获得 I13");
            ActionResult early = sim.Do("I13", ActionKind.Investigate);
            Check(early.RecipeId == "R030", "阶段2提前调查 I13 走 R030");
            earlyR30Done = early.Success;
            Check(S.CurrentNodeId == "ST2" && !S.IsEnded, "阶段2提前 R030 后仍在 ST2、未结束");
        }

        sim.SetDetective("MP02");
        ActionResult p01Talk2 = sim.Do("P01", ActionKind.Talk, "I10");
        Check(p01Talk2.RecipeId == "R019", "P01 Talk(MP02)+I10 走 R019");

        if (!earlyR30)
        {
            sim.SetDetective("MP01");
            ActionResult p02 = sim.Do("P02", ActionKind.Talk);
            Check(p02.RecipeId == "R020", "P02 Talk(MP01) 走 R020");
            Check(S.GetCard("I12") != null, "R020 产出 I12");
        }

        sim.SetDetective("MP02");
        ActionResult r021 = sim.Do("P02", ActionKind.Talk, "I10");
        Check(r021.RecipeId == "R021", "P02 Talk(MP02)+I10 走 R021");
        ActionResult r022 = sim.Do("P02", ActionKind.Talk, "I11");
        Check(r022.RecipeId == "R022", "P02 Talk(MP02)+I11 走 R022");

        Check(S.CurrentNodeId == "ST3", "Q04 完成进入 ST3");
        string st3Pages = string.Join(",", S.QuestionBook.Pages.Select(p => p.Id));
        Check(st3Pages == "Q05", "ST3 页面仅 Q05（实际 " + st3Pages + "）");
        Check(S.QuestionPage != null && S.QuestionPage.Id == "Q05", "ST3 Primary=Q05");
        Check(S.GetCard("P08") == null, "ST3 仍未发放 P08");
        Check(S.GetCard("I00ST3") != null, "ST3 发放 I00ST3");
        Check(S.GetCard("I11") != null && S.GetCard("I11").IsUsable, "ST3 I11 跨场景仍可用");
        Check(sim.CountNews("N03") == 1, "Q04 完成时触发 N03 一次");
        Check(S.CurrentNodeId == "ST3" && !S.IsEnded, "ST3 未结束");

        // C34 via I11 (cross scene)
        sim.SetDetective("MP02");
        ActionResult r027 = sim.Do("I00ST3", ActionKind.Investigate, "I11");
        Check(r027.RecipeId == "R027", "I00ST3+I11 走 R027");
        Check(S.Notebook.Contains("C34"), "R027 产出 C34");
        Check(S.CurrentNodeId == "ST3", "拿到 C34 后仍在 ST3（等待 Q05）");

        // Q05
        sim.Answer("Q05", "culprit", "C23");
        sim.Answer("Q05", "weapon", "C28");
        sim.Answer("Q05", "evidence", "C34");
        Check(S.CurrentNodeId == "ST4", "Q05 完成进入 ST4（预期揭示节点）");
        Check(S.IsCaseFilled, "Q05 填完后 IsCaseFilled=true");
        Check(!S.IsEnded, "Q05 填完后尚未 Ending");
        Check(sim.CountDialogue("VN26") == 0, "进入 ST4 时尚未请求 VN26");
        Check(sim.CountNews("N03") == 1, "ST4 不再重复触发 N03");
        if (earlyR30)
        {
            Check(earlyR30Done && S.CurrentNodeId == "ST4",
                "阶段2已执行 R030 不会让 Q05 后直接跳过 ST4");
        }

        // ST4 state: old non-person cards removed; new P08/I12/I13/P02 granted; persons kept
        Line("ST4 可用: " + sim.Usable());
        Line("ST4 收起: " + sim.Parked());
        foreach (string oldItem in new[] { "I10", "I11", "I00ST3", "S00", "S04" })
        {
            Check(S.GetCard(oldItem) == null, "ST4 已移除旧非人物卡 " + oldItem);
        }
        Check(S.GetCard("MP01") != null && S.GetCard("MP02") != null, "ST4 保留人物卡 MP01/MP02");
        Check(S.GetCard("P01") != null, "ST4 保留人物卡 P01");
        Check(S.GetCard("P08") != null && S.GetCard("P08").IsUsable, "ST4 发放 P08 且可用");
        Check(S.GetCard("I12") != null && S.GetCard("I12").IsUsable, "ST4 发放 I12 且可用");
        Check(S.GetCard("I13") != null && S.GetCard("I13").IsUsable, "ST4 发放 I13 且可用");
        Check(S.GetCard("P02") != null && S.GetCard("P02").IsUsable, "ST4 发放 P02 且可用");
        Check(S.QuestionPage != null && S.QuestionPage.Id == "Q05", "ST4 页面仍为 Q05");

        // R030 at ST4 -> ST5 Ending
        sim.SetDetective("MP02");
        ActionResult finish = sim.Do("I13", ActionKind.Investigate);
        Check(finish.RecipeId == "R030", "ST4 调查 I13 走 R030");
        Check(S.CurrentNodeId == "ST5", "ST4 执行 R030 后进入 ST5");
        Check(S.IsEnded, "ST5 为 Ending（IsEnded=true）");
        Check(sim.CountDialogue("VN26") == 1, "结局请求 VN26 一次");
        Check(sim.Usable().Length == 0, "ST5 ClearCards 后无可用卡");
        Line("结局事件尾部: " + string.Join(" | ", sim.Events.Skip(Math.Max(0, sim.Events.Count - 6))));

        ActionResult after = S.Perform("I13", ActionKind.Investigate);
        Check(after == null || !after.Success, "Ending 后拒绝继续行动");
    }

    private static string DescribeNode(FlowNodeData n)
    {
        return n.Id + " kind=" + n.Kind + " stage=" + n.CaseStage + " scene=" + (n.SwitchToSceneId ?? "<null>")
               + " clear=" + n.ClearCards + " grant=[" + string.Join(",", n.GrantCardIds) + "]"
               + " add=[" + string.Join(",", n.AddQuestionPageIds) + "]"
               + " remove=[" + string.Join(",", n.RemoveQuestionPageIds) + "]"
               + " removeNonPerson=" + n.RemoveNonPersonCards + " addToFront=" + n.AddQuestionPagesToFront
               + " enterDlg=" + (n.EnterDialogueId ?? "<null>") + " completedGate="
               + (n.CompletedGate == null ? "<null>" : n.CompletedGate.Kind + ":" + n.CompletedGate.TargetId)
               + " completedDlg=" + (n.CompletedDialogueId ?? "<null>")
               + " completedNews=" + (n.CompletedNewspaperId ?? "<null>")
               + " next=" + (n.NextNodeId ?? "<null>");
    }

    private static void Line(string text = "")
    {
        Console.WriteLine(text);
        Log.Add(text);
    }

    private static void Header(string text)
    {
        Line();
        Line("=== " + text + " ===");
    }

    private static void Check(bool condition, string what)
    {
        Line((condition ? "[PASS] " : "[FAIL] ") + what);
        if (!condition)
        {
            Failures.Add(what);
        }
    }

    private static void Fail(string what)
    {
        Line("[FAIL] " + what);
        Failures.Add(what);
    }

    private sealed class Sim
    {
        public readonly CaseSession S;
        public readonly string Name;
        public readonly List<string> Events = new List<string>();

        public Sim(string name)
        {
            Name = name;
            S = new CaseSession(B);
            S.DialogueRequested += id => { Events.Add("DIALOGUE:" + id); Line("    [event] DIALOGUE " + id); };
            S.NewspaperTriggered += id => { Events.Add("NEWS:" + id); Line("    [event] NEWS " + id); };
            S.FlowNodeEntered += node =>
            {
                Events.Add("FLOW:" + node.Id);
                Line("    [event] FLOW -> " + node.Id + " ; " + State());
            };
            S.QuestionPageAdded += page => { Events.Add("PAGE+" + page.Id); Line("    [event] PAGE+ " + page.Id); };
            S.QuestionPageRemoved += page => { Events.Add("PAGE-" + page.Id); Line("    [event] PAGE- " + page.Id); };
            S.CaseStageChanged += stage => { Events.Add("STAGE=" + stage); Line("    [event] STAGE=" + stage); };
        }

        public ActionResult Do(string cardId, ActionKind action, params string[] context)
        {
            RevealIfNeeded(cardId);
            foreach (string id in context)
            {
                RevealIfNeeded(id);
            }
            ActionResult result = S.Perform(cardId, action, context);
            string ctx = context.Length > 0 ? " + [" + string.Join(",", context) + "]" : "";
            if (result == null || !result.Success)
            {
                string msg = result == null
                    ? "null"
                    : result.Failure + ": " + result.Message + " | 状态: " + State();
                Line("  FAIL " + cardId + " " + action + ctx + " => " + msg);
                throw new InvalidOperationException(cardId + " " + action + ctx + " 失败: " + msg);
            }
            Line("  OK " + result.RecipeId + " " + cardId + " " + action + ctx
                 + " => cards=[" + string.Join(",", result.ArrivedCards.Select(c => c.Id)) + "]"
                 + " clues=[" + string.Join(",", result.NewClues.Select(c => c.Id)) + "]"
                 + " scene=" + (result.SceneId ?? "-")
                 + " news=" + (result.OutputNewspaperId ?? "-")
                 + " dlg=[" + string.Join(",", result.ShowDialogueIds ?? new List<string>()) + "]"
                 + " ; " + State());
            foreach (string dialogueId in result.ShowDialogueIds ?? new List<string>())
            {
                Events.Add("DIALOGUE:" + dialogueId);
                Line("    [event] DIALOGUE(recipe) " + dialogueId);
            }
            S.RevealAllNew();
            return result;
        }

        public void Answer(string pageId, string slotId, string clueId)
        {
            bool ok = S.PlaceClueAnswer(pageId, slotId, clueId);
            Line("  ANSWER " + pageId + "." + slotId + " <- " + clueId + " => " + ok + " ; " + State());
            if (!ok)
            {
                throw new InvalidOperationException("答题失败 " + pageId + "." + slotId + " <- " + clueId);
            }
        }

        public void SetDetective(string id)
        {
            if (S.ActiveDetectiveId == id)
            {
                Line("  DETECTIVE already " + id);
                return;
            }
            bool ok = S.SetDetective(id);
            if (!ok)
            {
                throw new InvalidOperationException("切换侦探失败 " + id);
            }
            Line("  DETECTIVE -> " + id);
        }

        public int CountDialogue(string id)
        {
            return string.IsNullOrEmpty(id) ? 0 : Events.Count(e => e == "DIALOGUE:" + id);
        }

        public int CountNews(string id)
        {
            return string.IsNullOrEmpty(id) ? 0 : Events.Count(e => e == "NEWS:" + id);
        }

        public string Usable()
        {
            return string.Join(",", S.Cards.Where(c => c.IsUsable).Select(c => c.Id));
        }

        public string Parked()
        {
            return string.Join(",", S.Cards.Where(c => c.IsParked).Select(c => c.Id));
        }

        public string Pages()
        {
            return string.Join(",", S.QuestionBook.Pages.Select(p => p.Id + (p.IsFilled ? "(full)" : "(empty)")));
        }

        private string State()
        {
            return "node=" + S.CurrentNodeId + " stage=" + S.CurrentCaseStage + " scene=" + S.CurrentSceneId
                   + " det=" + S.ActiveDetectiveId + " time=" + S.TimeSpent + " clues=" + S.Notebook.Count
                   + " ended=" + S.IsEnded
                   + " pages=[" + string.Join(",", S.QuestionBook.Pages.Select(p => p.Id + (p.IsFilled ? "*" : ""))) + "]"
                   + " usable=[" + Usable() + "]";
        }

        private void RevealIfNeeded(string cardId)
        {
            CardState c = S.GetCard(cardId);
            if (c != null && !c.IsFaceUp && c.Zone != CardZone.Consumed)
            {
                S.Reveal(cardId);
            }
        }
    }
}
