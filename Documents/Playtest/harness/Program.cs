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

    private static void Line(string text = "")
    {
        Log.Add(text);
        Console.WriteLine(text);
    }

    private static void Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        string root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
        string dataDir = Path.Combine(root, "Assets", "Resources", "Cases", "Chapter1");

        Line("=== 1. 载入并校验真实 Chapter1 数据 ===");
        CaseBundle bundle = CaseJsonLoader.LoadFromDirectory(dataDir);
        List<ContentIssue> issues = bundle.Validate();
        Line($"cards={bundle.Cards.Count} clues={bundle.Clues.Count} recipes={bundle.Recipes.Count} pages={bundle.QuestionPages.Count} dialogues={bundle.Dialogues.Count} newspapers={bundle.Newspapers.Count} flows={bundle.Flow.Nodes.Count}");
        Line($"errors={issues.Count(i => i.Severity == IssueSeverity.Error)} warnings={issues.Count(i => i.Severity == IssueSeverity.Warning)}");
        foreach (ContentIssue issue in issues) Line("ISSUE " + issue);

        Line();
        Line("=== 2. 结构/内容契约检查（对照设定集） ===");
        Line($"I12 定义存在? {bundle.FindCard("I12") != null} ; 产出 I12 的配方: {string.Join(",", bundle.Recipes.Where(r => r.OutputCardIds.Contains("I12")).Select(r => r.Id))}");
        Line($"P03 定义存在? {bundle.FindCard("P03") != null} ; MP01/MP02/SP01-04: {string.Join(",", new[] { "MP01", "MP02", "SP01", "SP02", "SP03", "SP04" }.Select(id => id + "=" + (bundle.FindCard(id) != null)))}");
        Line($"VN03 脚本存在? {bundle.Dialogues.Any(d => d.Id == "VN03")} ; 全部脚本: {string.Join(",", bundle.Dialogues.Select(d => d.Id))}");
        var vn02 = bundle.Dialogues.FirstOrDefault(d => d.Id == "VN02");
        if (vn02 != null)
        {
            var last = vn02.Lines?.LastOrDefault();
            Line($"VN02 lines={vn02.Lines?.Count} 最后一句=[{(last != null ? last.Text : "<null>")}]");
        }
        var q04 = bundle.FindQuestionPage("Q04");
        Line($"Q04 Description=[{q04?.Description.Replace("\n", "\\n")}] RequiredClueCount={q04?.RequiredClueCount} RequiredClueIds={string.Join(",", q04?.RequiredClueIds ?? new List<string>())}");
        Line($"Q04 有格子? {q04 != null && q04.Slots.Count > 0} ; Q04 是否“进度页”: 0 格 + 8 线索");
        Line($"I11.CrossScene={bundle.FindCard("I11").CrossScene} ; I13.CrossScene={bundle.FindCard("I13").CrossScene} ; I13 产出配方: {string.Join(",", bundle.Recipes.Where(r => r.OutputCardIds.Contains("I13")).Select(r => r.Id))}");
        Line($"C34 产出配方: {string.Join(",", bundle.Recipes.Where(r => r.OutputClueIds.Contains("C34")).Select(r => r.Id))}");
        Line($"case.OpeningDialogueId={(bundle.Case.OpeningDialogueId ?? "<null>")} ; ST1.EnterDialogueId={(bundle.FindFlowNode("ST1").EnterDialogueId ?? "<null>")}");
        Line($"ST1={DescribeNode(bundle.FindFlowNode("ST1"))}");
        Line($"ST2={DescribeNode(bundle.FindFlowNode("ST2"))}");
        Line($"ST3={DescribeNode(bundle.FindFlowNode("ST3"))}");
        Line($"ST4={DescribeNode(bundle.FindFlowNode("ST4"))}");
        Line($"Q03 是否移除: 仅 ST3 removes=[{string.Join(",", bundle.FindFlowNode("ST3").RemoveQuestionPageIds)}] (ST2 removes=[{string.Join(",", bundle.FindFlowNode("ST2").RemoveQuestionPageIds)}])");
        Line($"问题页定义顺序: {string.Join(",", bundle.QuestionPages.Select(p => p.Id))}");
        Line($"报纸: {string.Join(" | ", bundle.Newspapers.Select(n => n.Id + ":" + n.Title + " sections=" + n.Sections.Count))}");
        Line($"R001 ShowDialogue=[{string.Join(",", bundle.FindRecipe("R001").ShowDialogueIds)}] ; R002=[{string.Join(",", bundle.FindRecipe("R002").ShowDialogueIds)}] ; R003=[{string.Join(",", bundle.FindRecipe("R003").ShowDialogueIds)}]");
        Line($"R028={DescribeRecipe(bundle.FindRecipe("R028"))}");
        Line($"R029={DescribeRecipe(bundle.FindRecipe("R029"))}");
        Line($"R030={DescribeRecipe(bundle.FindRecipe("R030"))}");

        Line();
        Line("=== 3. 按正常流程完整试玩（真实 C# 规则层） ===");
        Sim full = new Sim(bundle, "FULL");
        PlayToStage2(full);
        Stage3FromReplay(full, doGoS04: true, checkI13: true);
        TestNormalStage3Recovery(full);

        Sim panel = new Sim(bundle, "PANEL-STAGE3");
        PlayToStage2(panel);
        Line();
        Line("--- 3b. 复现 G+M 面板 Stage3 回放（Replay 原样，不补 Go S04） ---");
        bool panelOk = panel.Do("P01", ActionKind.Talk);
        Line($"面板 Stage3 第一步 P01 Talk 成功? {panelOk} ; 预期失败原因应是 P01 不在桌面（ST2 只发了 MP01/MP02/I10/S04，P01/P02 来自前往 S04 的 R016）");
        Line("面板 Stage3 回放状态: " + panel.S.State());

        Line();
        Line("=== 4. 修复假设实验：仅把 I11 改为 CrossScene=true 后重走全流程 ===");
        CaseBundle bundle2 = CaseJsonLoader.LoadFromDirectory(dataDir);
        bundle2.FindCard("I11").CrossScene = true;
        Sim fixedSim = new Sim(bundle2, "I11-CROSSSCENE");
        PlayToStage2(fixedSim);
        Stage3FromReplay(fixedSim, doGoS04: true, checkI13: false);
        TryFinishQ05(fixedSim);

        Line();
        Line("=== 5. 额外行为检查 ===");
        // Q05 dead slots are auto-filled with P04/P05 because AutoFill checks definitions, not ownership.
        Sim q = new Sim(CaseJsonLoader.LoadFromDirectory(dataDir), "Q05-AUTOFILL");
        q.S.Start();
        q.S.QuestionBook.Add(bundle.FindQuestionPage("Q05"));
        // Directly re-add through public API is not the flow's AddQuestionPage, so check definition + AutoFill behavior on a fresh page.
        var q05Page = new QuestionPageModel(bundle.FindQuestionPage("Q05"));
        q05Page.AutoFill(id => bundle.FindCard(id) != null);
        Line($"Q05 自动填充: dead={q05Page.FindSlot("dead").DisplayId} auto={q05Page.FindSlot("dead").IsAutoFilled} ; dead2={q05Page.FindSlot("dead2").DisplayId} auto={q05Page.FindSlot("dead2").IsAutoFilled}");
        Line($"Q05 玩家是否拥有 P04/P05 卡: P04={full.S.GetCard("P04") != null} P05={full.S.GetCard("P05") != null}");

        // Stage1 Q01/Q02 slots: verify the game requires late-stage clues for early pages.
        var q01def = bundle.FindQuestionPage("Q01");
        Line($"Q01 slots: {string.Join(" | ", q01def.Slots.Select(s => s.Id + "=>" + (s.AcceptedClueIds.Count > 0 ? string.Join(",", s.AcceptedClueIds) : "cards:" + string.Join(",", s.AcceptedCardIds))))}");
        Line($"Q04 game text says 0/7? {q04.Description.Contains("0/7")} ; design says 0/8");

        Line();
        Line("=== 输出结束 ===");
        string outPath = Path.Combine(root, "Documents", "Playtest", "data", "harness_result.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllLines(outPath, Log, new UTF8Encoding(false));
    }

    private static void PlayToStage2(Sim sim)
    {
        Line();
        Line($"--- {sim.Name}: 开局 ---");
        sim.S.Start();
        Line("START " + sim.S.State());
        sim.Do("I00", ActionKind.Investigate);
        sim.Do("I01", ActionKind.Investigate);
        sim.Do("I02", ActionKind.Investigate);
        sim.Do("I03", ActionKind.Investigate);
        sim.Do("I04", ActionKind.Investigate);
        sim.Do("I05", ActionKind.Investigate);
        sim.Do("I06", ActionKind.Investigate);
        sim.Do("I07", ActionKind.Investigate);
        sim.Do("I08", ActionKind.Investigate);
        sim.Do("I09", ActionKind.Investigate);
        sim.Do("S02", ActionKind.Go);
        sim.Do("P06", ActionKind.Talk);
        sim.Do("S00", ActionKind.Go);
        sim.Do("S03", ActionKind.Go);
        sim.Do("P07", ActionKind.Talk);
        Line("填 Q03 前页面: " + sim.S.Pages());
        sim.Answer("Q03", "motive", "C05");
        sim.Answer("Q03", "motive_money", "C04");
        sim.Answer("Q03", "appearance", "C17");
        Line("ST2 落地状态: " + sim.S.State());
        Line("ST2 页面（Primary 应为 Pages[0]）: " + sim.S.Pages() + " ; Primary=" + sim.S.QuestionPage?.Id);
        Line("ST2 当前页 Q04 是 Primary? " + (sim.S.QuestionPage?.Id == "Q04") + " ; Q03 仍在? " + (sim.S.QuestionBook.Find("Q03") != null) + " ; Q01/Q02 仍在? " + (sim.S.QuestionBook.Find("Q01") != null) + "/" + (sim.S.QuestionBook.Find("Q02") != null));
        Line("ST2 可用卡: " + sim.S.Usable() + " ; 是否有 P01/P02: " + (sim.S.GetCard("P01") != null) + "/" + (sim.S.GetCard("P02") != null));
    }

    private static void Stage3FromReplay(Sim sim, bool doGoS04, bool checkI13)
    {
        Line();
        Line($"--- {sim.Name}: ST2 继续（面板 Replay 的步骤） ---");
        if (doGoS04)
        {
            Line("补做面板漏掉的一步：把 ST2 发到桌上的『东区教堂 S04』拿去『前往』，才会出现 P01/P02（R016）");
            sim.Do("S04", ActionKind.Go);
        }
        sim.Do("P01", ActionKind.Talk); // MP01 R018
        sim.SetDetective("MP02");
        sim.Do("P01", ActionKind.Talk, "I10"); // R019
        sim.SetDetective("MP01");
        sim.Do("P02", ActionKind.Talk); // R020
        if (checkI13)
        {
            Line("--- 检查 I13 在第二阶段能否提前出现（设计说 Q05 完成后才出现） ---");
            sim.Do("P02", ActionKind.Talk); // R028 -> I13
            Line("I13 当前: " + sim.DescribeCard("I13") + " ; 调查 I13（R030）...");
            sim.Do("I13", ActionKind.Investigate);
            Line("调查 I13 后状态: " + sim.S.State());
        }
        sim.SetDetective("MP02");
        sim.Do("P02", ActionKind.Talk, "I10"); // R021
        sim.Do("P02", ActionKind.Talk, "I11"); // R022 -> Q04 complete -> ST3
        Line("ST3 落地状态: " + sim.S.State());
        Line("ST3 页面: " + sim.S.Pages() + " ; Q04 已移除? " + (sim.S.QuestionBook.Find("Q04") == null));
        Line("ST3 可用卡: " + sim.S.Usable());
        Line("ST3 被收起卡: " + sim.S.Parked());
        Line("I11: " + sim.DescribeCard("I11") + " ; IsUsable=" + (sim.S.GetCard("I11")?.IsUsable ?? false) + " ; Zone=" + (sim.S.GetCard("I11")?.Zone));
        Line("I00ST3: " + sim.DescribeCard("I00ST3") + " ; GetActions=" + sim.Actions("I00ST3"));
    }

    private static void TestNormalStage3Recovery(Sim sim)
    {
        Line();
        Line("--- 3c. 正常 ST3 状态下的回头路探索 ---");
        sim.SetDetective("MP01");
        bool go = sim.Do("S04", ActionKind.Go);
        Line("ST3 S04 Go(MP01) 成功? " + go + " ; P01: " + sim.DescribeCard("P01") + " ; P02: " + sim.DescribeCard("P02"));
        bool talk = go && sim.Do("P01", ActionKind.Talk);
        Line("ST3 P01 Talk(MP01) 成功? " + talk + " ; I11: " + sim.DescribeCard("I11"));
        bool got = talk && sim.Do("I00ST3", ActionKind.Investigate, "I11");
        Line("ST3 调查 I00ST3+I11 成功? " + got + " ; Notebook 有 C34? " + sim.S.Notebook.Contains("C34") + " ; ended=" + sim.S.IsEnded);
        if (!got)
        {
            Line("复活 I11 后 I00ST3 被收起: " + sim.DescribeCard("I00ST3") + " ; P08: " + sim.DescribeCard("P08") + " ; 当前场景=" + sim.S.CurrentSceneId);
            sim.SetDetective("MP01");
            Line("从 S04 尝试 S00 Go(MP01): " + sim.Do("S00", ActionKind.Go) + " ; 场景=" + sim.S.CurrentSceneId);
            sim.SetDetective("MP02");
            Line("从 S04 尝试 S00 Go(MP02): " + sim.Do("S00", ActionKind.Go) + " ; 场景=" + sim.S.CurrentSceneId);
            Line("S00 卡状态: " + sim.DescribeCard("S00") + " ; GetActions(S00)=" + sim.Actions("S00"));
        }
        if (got)
        {
            Line("Q05.culprit <- C23 => " + sim.S.PlaceClueAnswer("Q05", "culprit", "C23"));
            Line("Q05.weapon  <- C28 => " + sim.S.PlaceClueAnswer("Q05", "weapon", "C28"));
            Line("Q05.evidence<- C34 => " + sim.S.PlaceClueAnswer("Q05", "evidence", "C34"));
            Line("ST3 回头路补齐后: node=" + sim.S.CurrentNodeId + " ended=" + sim.S.IsEnded + " pages=" + sim.S.Pages());
        }
    }

    private static void TryFinishQ05(Sim sim)
    {
        Line();
        Line($"--- {sim.Name}: ST3 尝试拿 C34 并完成 Q05 ---");
        sim.SetDetective("MP02");
        bool c34ok = sim.Do("I00ST3", ActionKind.Investigate, "I11");
        Line("拿 C34 成功? " + c34ok + " ; Notebook 有 C34? " + sim.S.Notebook.Contains("C34"));
        if (!c34ok)
        {
            Line("尝试不带 I11 调查 I00ST3 会怎样...");
            sim.Do("I00ST3", ActionKind.Investigate);
            Line("尝试重新前往 S04（R016/R017 已用过，E16）...");
            sim.SetDetective("MP01");
            sim.Do("S04", ActionKind.Go);
            Line("尝试用 I00（P08 对话产出）调查 C32/C33（只影响 C32/C33，不影响 C34）...");
            sim.Do("P08", ActionKind.Talk);
            sim.Do("I00", ActionKind.Investigate);
        }

        Line("尝试填写 Q05：culprit=C23 weapon=C28 evidence=C34");
        Line("Q05.culprit <- C23 => " + sim.S.PlaceClueAnswer("Q05", "culprit", "C23"));
        Line("Q05.weapon  <- C28 => " + sim.S.PlaceClueAnswer("Q05", "weapon", "C28"));
        Line("Q05.evidence<- C34 => " + sim.S.PlaceClueAnswer("Q05", "evidence", "C34"));
        Line("Q05 状态: " + sim.S.Pages() + " ; IsCaseFilled=" + sim.S.IsCaseFilled + " ; IsCaseSolved=" + sim.S.IsCaseSolved);
        Line("SolveAutomatically() => " + sim.S.SolveAutomatically() + " ; IsCaseFilled=" + sim.S.IsCaseFilled);
        Line("终态: node=" + sim.S.CurrentNodeId + " ended=" + sim.S.IsEnded + " ; 最后事件: " + string.Join(" ; ", sim.Events.TakeLast(10)));
        if (sim.S.IsEnded)
        {
            Line("结局（VN26）已触发，流程通关。");
        }
        else
        {
            Line("结局未触发：游戏流程停在这里，Q05 evidence 需要 C34，但 C34 无法获得。");
        }
    }

    private static string DescribeNode(FlowNodeData n)
    {
        return $"{n.Id} kind={n.Kind} stage={n.CaseStage} scene={n.SwitchToSceneId} clear={n.ClearCards} grant=[{string.Join(",", n.GrantCardIds)}] add=[{string.Join(",", n.AddQuestionPageIds)}] remove=[{string.Join(",", n.RemoveQuestionPageIds)}] enterDlg={n.EnterDialogueId ?? "<null>"} enterNews={n.EnterNewspaperId ?? "<null>"} completedGate={n.CompletedGate?.Kind}:{n.CompletedGate?.TargetId} completedDlg={n.CompletedDialogueId ?? "<null>"} completedNews={n.CompletedNewspaperId ?? "<null>"} next={n.NextNodeId ?? "<null>"}";
    }

    private static string DescribeRecipe(RecipeData r)
    {
        return $"{r.Id} primary={r.PrimaryCardId} action={r.Action} ctx=[{string.Join(",", r.RequiredContextCardIds)}] det={r.RequiredDetectiveId ?? "<any>"} stage={r.RequiredCaseStage} outCards=[{string.Join(",", r.OutputCardIds)}] outClues=[{string.Join(",", r.OutputClueIds)}] dlg=[{string.Join(",", r.ShowDialogueIds)}] consume=[{string.Join(",", r.ConsumedCardIds)}]";
    }

    private sealed class Sim
    {
        public readonly CaseSession S;
        public readonly string Name;
        public readonly List<string> Events = new List<string>();

        public Sim(CaseBundle bundle, string name)
        {
            Name = name;
            S = new CaseSession(bundle);
            S.DialogueRequested += id => Events.Add("DIALOGUE " + id);
            S.NewspaperTriggered += id => Events.Add("NEWS " + id);
            S.FlowNodeEntered += node => { Events.Add("FLOW->" + node.Id); Line("    [event] FLOW -> " + node.Id + " ; " + S.State()); };
            S.QuestionPageAdded += page => { Events.Add("PAGE+" + page.Id); Line("    [event] PAGE+ " + page.Id + " ; " + S.State()); };
            S.QuestionPageRemoved += page => { Events.Add("PAGE-" + page.Id); Line("    [event] PAGE- " + page.Id); };
            S.CaseStageChanged += stage => { Events.Add("STAGE=" + stage); Line("    [event] STAGE=" + stage); };
        }

        public bool Do(string cardId, ActionKind action, params string[] context)
        {
            RevealIfNeeded(cardId);
            foreach (string id in context) RevealIfNeeded(id);
            ActionResult result = S.Perform(cardId, action, context);
            string ctx = context.Length > 0 ? " + [" + string.Join(",", context) + "]" : "";
            if (result == null) { Line($"  FAIL {cardId} {action}{ctx}: null"); return false; }
            if (!result.Success)
            {
                Line($"  FAIL {cardId} {action}{ctx} => {result.Failure}: {result.Message} | 状态: {S.State()}");
                return false;
            }
            Line($"  OK {result.RecipeId} {cardId} {action}{ctx} => cards=[{string.Join(",", result.ArrivedCards.Select(c => c.Id))}] clues=[{string.Join(",", result.NewClues.Select(c => c.Id))}] scene={result.SceneId ?? "-"} news={result.OutputNewspaperId ?? "-"} dlg=[{string.Join(",", result.ShowDialogueIds ?? new List<string>())}] consume=[{string.Join(",", result.ConsumedCardIds)}] ; events-so-far=[{string.Join(" | ", Events.TakeLast(8))}]");
            S.RevealAllNew();
            return true;
        }

        public bool Answer(string pageId, string slotId, string clueId)
        {
            bool ok = S.PlaceClueAnswer(pageId, slotId, clueId);
            Line($"  ANSWER {pageId}.{slotId} <- {clueId} => {ok} ; events=[{string.Join(" | ", Events.TakeLast(6))}] ; 状态: {S.State()}");
            return ok;
        }

        public bool SetDetective(string id)
        {
            bool ok = S.SetDetective(id);
            Line($"  DETECTIVE -> {id} => {ok} ; 当前={S.ActiveDetectiveId}");
            return ok;
        }

        public string Actions(string cardId)
        {
            var opts = S.GetActions(cardId);
            return string.Join(" ; ", opts.Select(o => $"{o.Action} avail={o.IsAvailable} reason={o.Reason} slots={o.ContextSlotCount} min={o.MinContextSlotCount}"));
        }

        public string DescribeCard(string id)
        {
            CardState c = S.GetCard(id);
            if (c == null) return "<不存在>";
            return $"{c.Id} zone={c.Zone} faceUp={c.IsFaceUp} new={c.IsNew} parked={c.IsParked} usable={c.IsUsable} acquiredScene={c.AcquiredSceneId}";
        }

        public string Usable() => string.Join(",", S.Cards.Where(c => c.IsUsable).Select(c => c.Id));
        public string Parked() => string.Join(",", S.Cards.Where(c => c.IsParked).Select(c => c.Id));
        public string Pages() => string.Join(",", S.QuestionBook.Pages.Select(p => p.Id + (p.IsFilled ? "(full)" : "(empty)") + (p.IsCorrect ? "(correct)" : "")));

        private void RevealIfNeeded(string cardId)
        {
            CardState c = S.GetCard(cardId);
            if (c != null && !c.IsFaceUp && c.Zone != CardZone.Consumed) S.Reveal(cardId);
        }
    }

    private static string Pages(this CaseSession S) => string.Join(",", S.QuestionBook.Pages.Select(p => p.Id + (p.IsFilled ? "(full)" : "(empty)") + (p.IsCorrect ? "(correct)" : "")));

    private static string Usable(this CaseSession S) => string.Join(",", S.Cards.Where(c => c.IsUsable).Select(c => c.Id));

    private static string Parked(this CaseSession S) => string.Join(",", S.Cards.Where(c => c.IsParked).Select(c => c.Id));

    private static string State(this CaseSession S)
    {
        return $"node={S.CurrentNodeId} stage={S.CurrentCaseStage} scene={S.CurrentSceneId} det={S.ActiveDetectiveId} time={S.TimeSpent} clues={S.Notebook.Count} ended={S.IsEnded} pages=[{string.Join(",", S.QuestionBook.Pages.Select(p => p.Id + (p.IsFilled ? "*" : "")))}] primary={S.QuestionPage?.Id ?? "-"} cards=[{string.Join(",", S.Cards.Where(c => c.IsUsable).Select(c => c.Id))}] parked=[{string.Join(",", S.Cards.Where(c => c.IsParked).Select(c => c.Id))}]";
    }
}
