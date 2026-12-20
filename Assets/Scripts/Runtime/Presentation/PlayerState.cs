namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 玩家此刻所处的状态，由 TableInteraction 每帧根据实际演出/弹窗/发牌情况汇总。
    /// Normal = 没有任何演出、弹窗、切场或发牌占用，玩家可以正常操作桌面。
    /// 流程推进（CaseSession.EvaluateFlow）只在 Normal 时才真正进入下一个节点。
    /// </summary>
    public enum PlayerState
    {
        Normal,
        Dealing,
        Dialogue,
        Cg,
        Newspaper,
        Notebook,
        TalkView,
        SceneTransition,
        Tutorial,

        /// <summary>结局滚动字幕（含字幕播完后的黑屏停留）。</summary>
        EndingCredits,
    }
}
