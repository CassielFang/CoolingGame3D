using System;
using System.Collections.Generic;
using CoolingGame.Core;
using CoolingGame.Runtime.Presentation;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace FocusTest
{
    /// <summary>测试面板能直接跳到哪几个进度点。</summary>
    public enum ProgressPoint
    {
        /// <summary>开局：重新开始一局（流程节点 ST1）。</summary>
        Start,

        /// <summary>
        /// 第二阶段开场：Q03 填完、刚进入 ST2（流程节点 ST2，地点警察局）。
        /// ST2 只把 S04 票发到桌上，P01/P02 要由玩家自己用 S04 执行 Go（R016）切去教堂才会上桌；落点不执行这次 Go。
        /// </summary>
        Stage2,

        /// <summary>
        /// 从教堂逮捕嫌疑人、回到警局之后（流程节点 ST3，Q05 出现）。
        /// 回放时会先对 S04 执行 Go（R016）拿到 P01/P02，再完成 Q04；落点停在 ST3，不提前进入 Q05 之后的节点。
        /// </summary>
        Stage3,
    }

    /// <summary>
    /// 测试面板的进度跳转：重载当前场景，并在 TableInteraction 建好 session、订阅事件之前，
    /// 用公开 API 把一局正常流程（第一、二阶段）实际操作一遍到目标点。
    ///
    /// 之所以要抢在订阅之前：那时候还没有任何监听者，阶段剧情、报纸、逐张发牌动画都不会播，
    /// 但初始 UI 仍会按 session 的全量状态重建，效果等于「读档」后的桌面。
    ///
    /// 回放期间流程/页面触发的转场对白（ST1 完成、ST2 进入、ST2 完成等）会被记进
    /// <see cref="ReplayedDialogueIds"/>，面板在落点后按顺序补播；开场黑屏
    /// （case.json.OpeningDialogueId）不补播，行动结果里的 ShowDialogueIds 也不在记录范围内。
    /// 这样面板不必硬编码任何对白 Id，数据里新增/改名转场对白时补播顺序会自动跟上。
    ///
    /// 编辑器里用 LoadSceneInPlayMode 重载任意场景；打包版退回 SceneManager 重载 Build Settings 里的场景。
    /// </summary>
    public static class FocusTestJump
    {
        /// <summary>下一次 Initialize 时要在订阅前应用哪个进度点；null = 不跳。</summary>
        public static ProgressPoint? Pending { get; private set; }

        /// <summary>最近一次成功落地的进度点（没跳成功时保持上一次）。</summary>
        public static ProgressPoint Landed { get; private set; } = ProgressPoint.Start;

        /// <summary>最近一次跳转的错误；成功时为 null。</summary>
        public static string Error { get; private set; }

        /// <summary>是不是为了跳转正在重载场景。</summary>
        public static bool IsJumping { get; private set; }

        private static readonly List<string> RecordedDialogues = new List<string>();
        private static string _openingDialogueId;
        private static string _stepError;

        /// <summary>
        /// 最近一次回放期间被流程/页面请求过的转场对白 Id（按触发顺序，已排除开场黑屏）。
        /// 回放发生在 TableInteraction 订阅事件之前，这些对白当时没有监听者；面板落点后可按此顺序补播。
        /// 回到开局、跳转失败或尚未跳转时为空。
        /// </summary>
        public static IReadOnlyList<string> ReplayedDialogueIds => RecordedDialogues;

        /// <summary>装到 TableInteraction 的编辑器钩子上。</summary>
        public static void Install()
        {
            TableInteraction.EditorBeforeSubscribe = Apply;
            IsJumping = false;
        }

        public static void Uninstall()
        {
            TableInteraction.EditorBeforeSubscribe = null;
        }

        /// <summary>请求跳到某个进度点：记录目标并重载当前场景。</summary>
        public static void Request(ProgressPoint point)
        {
            Pending = point;
            Error = null;
            RecordedDialogues.Clear();
            IsJumping = true;
            ReloadScene();
        }

        /// <summary>重载当前场景。用编辑器的 PlayMode 场景加载，FocusLab 这类没进 Build Settings 的场景也能重载。</summary>
        private static void ReloadScene()
        {
            Scene active = SceneManager.GetActiveScene();
#if UNITY_EDITOR
            if (!string.IsNullOrEmpty(active.path))
            {
                EditorSceneManager.LoadSceneInPlayMode(
                    active.path, new LoadSceneParameters(LoadSceneMode.Single));
                return;
            }
#endif

            // 打包版只能重载 Build Settings 里的场景（Main 已在其中）
            SceneManager.LoadScene(active.name);
        }

        /// <summary>TableInteraction.Initialize 在 Subscribe() 之前调用。</summary>
        private static void Apply(CaseSession session)
        {
            if (Pending == null)
            {
                return;
            }

            ProgressPoint target = Pending.Value;
            Pending = null;
            Error = null;
            _stepError = null;
            RecordedDialogues.Clear();
            _openingDialogueId = null;

            // 开局不做回放，让 TableInteraction 正常 Start 一局干净的。
            if (target == ProgressPoint.Start || session == null)
            {
                Landed = ProgressPoint.Start;
                IsJumping = false;
                return;
            }

            try
            {
                _openingDialogueId = session.Case != null
                    ? session.Case.OpeningDialogueId
                    : null;

                // 回放期间没有任何表现层监听者：先把流程/页面触发的转场对白记下来，交给面板落点后补播。
                session.DialogueRequested += RecordDialogue;
                bool replayed;
                try
                {
                    replayed = Replay(session, target);
                }
                finally
                {
                    session.DialogueRequested -= RecordDialogue;
                }

                if (!replayed)
                {
                    RecordedDialogues.Clear();
                    Error = _stepError ?? "回放中途失败";
                    Debug.LogError("[跳进度] " + target + " 失败：" + Error);
                    return;
                }

                Landed = target;
                Debug.Log(string.Format(
                    "[跳进度] 已跳到 {0}：节点 {1}，地点 {2}，桌面上 {3} 张卡。",
                    target, session.CurrentNodeId, session.CurrentSceneId, session.Cards.Count));
            }
            catch (Exception exception)
            {
                RecordedDialogues.Clear();
                Error = exception.Message;
                Debug.LogError("[跳进度] 回放抛异常：" + exception);
            }
            finally
            {
                IsJumping = false;
            }
        }

        /// <summary>把第一、二阶段的正常操作串起来跑到目标点。</summary>
        private static bool Replay(CaseSession session, ProgressPoint target)
        {
            if (!session.Start())
            {
                return Fail("session.Start()");
            }

            // ── 第一阶段：接案 → 三个现场 → 读书沙龙 ──
            if (!Step(session, "I00", ActionKind.Investigate)) return false; // 消耗档案，拆出三份线索
            if (!Step(session, "I01", ActionKind.Investigate)) return false;
            if (!Step(session, "I02", ActionKind.Investigate)) return false;
            if (!Step(session, "I03", ActionKind.Investigate)) return false;
            if (!Step(session, "I04", ActionKind.Investigate)) return false; // 拿到 S02 / C04 / C05
            if (!Step(session, "I05", ActionKind.Investigate)) return false;
            if (!Step(session, "I06", ActionKind.Investigate)) return false;
            if (!Step(session, "I07", ActionKind.Investigate)) return false; // 拿到 S03
            if (!Step(session, "I08", ActionKind.Investigate)) return false;
            // I09 不是跨场景卡：必须还在警局（S00）时调查，离开再回来会被收起来。
            if (!Step(session, "I09", ActionKind.Investigate)) return false; // C17，出现 Q03
            if (!Step(session, "S02", ActionKind.Go)) return false;
            if (!Step(session, "P06", ActionKind.Talk)) return false;
            if (!Step(session, "S00", ActionKind.Go)) return false;
            if (!Step(session, "S03", ActionKind.Go)) return false;
            if (!Step(session, "P07", ActionKind.Talk)) return false;

            // 填完 Q03 的最后一个槽会自动完成这一页，然后流程进入 ST2。
            if (!Answer(session, "Q03", "motive", "C05")) return false;
            if (!Answer(session, "Q03", "motive_money", "C04")) return false;
            if (!Answer(session, "Q03", "appearance", "C17")) return false;

            if (target == ProgressPoint.Stage2)
            {
                return true;
            }

            // ST2 的四张牌要等开场对白（VN27）播完才发。这里是跳去更后面的进度的无界面回放，
            // 没有表现层替它等对白，补播由 FocusTestPanel 按记录负责，所以必须先释放才能继续操作。
            if (!session.ReleaseDeferredCardGrants())
            {
                return Fail("释放 ST2 开场对白后的发牌");
            }

            // ── 第二阶段 ──
            // ST2 只把 S04 发到桌上（P01/P02 不是 ST2 自动发放的）；先对 S04 做 Go（R016），
            // 拿到 P01 / P02 之后才能开始问人（S04 票被消耗，回警局靠 ST3 剧情跳转）。
            if (!Step(session, "S04", ActionKind.Go)) return false;
            if (!Step(session, "P01", ActionKind.Talk)) return false;            // C23 / C24 / I11
            if (!SetDetective(session, "MP02")) return false;
            if (!Step(session, "P01", ActionKind.Talk, "I10")) return false;     // C25
            if (!SetDetective(session, "MP01")) return false;
            if (!Step(session, "P02", ActionKind.Talk)) return false;            // C26 / C27 / C28
            if (!SetDetective(session, "MP02")) return false;
            if (!Step(session, "P02", ActionKind.Talk, "I10")) return false;     // C29
            if (!Step(session, "P02", ActionKind.Talk, "I11")) return false;     // C30 → Q04 完成 → ST3

            return true;
        }

        /// <summary>
        /// 回放期间收集转场对白：session.Start()、流程节点 Enter/Completed、页面 Completed 都会触发
        /// DialogueRequested；这些正是正常游玩时「订阅之后」会被 TableInteraction 播出的阶段剧情。
        /// </summary>
        private static void RecordDialogue(string dialogueId)
        {
            if (string.IsNullOrEmpty(dialogueId))
            {
                return;
            }

            // 开场黑屏在 session.Start() 里也会请求，但跳转本来就跳过开场；
            // 不排除的话落点会先重看一遍开场，而不是直接接阶段转场。
            if (string.Equals(dialogueId, _openingDialogueId, StringComparison.Ordinal))
            {
                return;
            }

            RecordedDialogues.Add(dialogueId);
        }

        /// <summary>执行一次行动。主卡/附加卡如果还扣着，先翻开再用。</summary>
        private static bool Step(
            CaseSession session, string cardId, ActionKind action, params string[] context)
        {
            RevealIfNeeded(session, cardId);
            foreach (string id in context)
            {
                RevealIfNeeded(session, id);
            }

            ActionResult result = session.Perform(cardId, action, context);
            if (result != null && result.Success)
            {
                return true;
            }

            string contextText = context.Length > 0 ? "（附加：" + string.Join(",", context) + "）" : string.Empty;
            return Fail(string.Format(
                "{0} {1}{2} 失败：{3}", cardId, action, contextText,
                result != null ? result.Message : "result = null"));
        }

        private static void RevealIfNeeded(CaseSession session, string cardId)
        {
            CardState card = session.GetCard(cardId);
            if (card != null && !card.IsFaceUp && card.Zone != CardZone.Consumed)
            {
                session.Reveal(cardId);
            }
        }

        private static bool SetDetective(CaseSession session, string detectiveId)
        {
            if (session.ActiveDetectiveId == detectiveId)
            {
                return true;
            }

            if (session.SetDetective(detectiveId))
            {
                return true;
            }

            return Fail("切换侦探失败：" + detectiveId);
        }

        private static bool Answer(CaseSession session, string pageId, string slotId, string clueId)
        {
            if (session.PlaceClueAnswer(pageId, slotId, clueId))
            {
                return true;
            }

            return Fail(string.Format("填页失败：{0}.{1} ← {2}", pageId, slotId, clueId));
        }

        private static bool Fail(string message)
        {
            _stepError = message;
            return false;
        }
    }
}
