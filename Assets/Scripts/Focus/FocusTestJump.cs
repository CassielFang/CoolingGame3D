#if UNITY_EDITOR
using System;
using CoolingGame.Core;
using CoolingGame.Runtime.Presentation;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;

namespace FocusTest
{
    /// <summary>测试面板能直接跳到哪几个进度点。</summary>
    public enum ProgressPoint
    {
        /// <summary>开局：重新开始一局（流程节点 ST1）。</summary>
        Start,

        /// <summary>第二阶段开场：Q03 填完、VN01 之前（流程节点 ST2，地点教堂）。</summary>
        Stage2,

        /// <summary>从教堂逮捕嫌疑人、回到警局之后（流程节点 ST3，Q05 出现）。</summary>
        Stage3,
    }

    /// <summary>
    /// 测试面板的进度跳转：重载当前场景，并在 TableInteraction 建好 session、订阅事件之前，
    /// 用公开 API 把一局正常流程（第一、二阶段）实际操作一遍到目标点。
    ///
    /// 之所以要抢在订阅之前：那时候还没有任何监听者，阶段剧情、报纸、逐张发牌动画都不会播，
    /// 但初始 UI 仍会按 session 的全量状态重建，效果等于「读档」后的桌面。
    ///
    /// 只在编辑器里编译（依赖 LoadSceneInPlayMode 和 TableInteraction 的编辑器钩子）。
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

        private static string _stepError;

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
            IsJumping = true;
            ReloadScene();
        }

        /// <summary>重载当前场景。用编辑器的 PlayMode 场景加载，FocusLab 这类没进 Build Settings 的场景也能重载。</summary>
        private static void ReloadScene()
        {
            Scene active = SceneManager.GetActiveScene();
            if (!string.IsNullOrEmpty(active.path))
            {
                EditorSceneManager.LoadSceneInPlayMode(
                    active.path, new LoadSceneParameters(LoadSceneMode.Single));
                return;
            }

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

            // 开局不做回放，让 TableInteraction 正常 Start 一局干净的。
            if (target == ProgressPoint.Start || session == null)
            {
                Landed = ProgressPoint.Start;
                IsJumping = false;
                return;
            }

            try
            {
                if (!Replay(session, target))
                {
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

            // ── 第二阶段：ST2 节点已经把 P01 / P02 发到桌上，直接问人凑齐 8 条线索 ──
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
#endif
