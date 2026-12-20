using System;
using System.Collections.Generic;

namespace CoolingGame.Core
{
    /// <summary>门控类型。故意是固定集合：可视化工具要能穷举渲染。</summary>
    public enum GateKind
    {
        /// <summary>该问题页填满；TargetId = 页 ID。</summary>
        QuestionPageCompleted,

        /// <summary>该 flag 已置位；TargetId = flag 名。</summary>
        FlagSet,

        /// <summary>该线索已入本；TargetId = 线索 ID。</summary>
        ClueRecorded,

        /// <summary>该卡此刻在桌上；TargetId = 卡 ID。</summary>
        CardOnDesk,

        /// <summary>玩家查看过这张卡；TargetId = 卡 ID。</summary>
        CardInspected,

        /// <summary>当前场景；TargetId = 场景 ID。</summary>
        SceneIs,

        /// <summary>进入过这个场景（一次性事件）；TargetId = 场景 ID。</summary>
        SceneEntered,

        /// <summary>线索总数 ≥ Count；TargetId 留空。</summary>
        ClueCount,

        /// <summary>
        /// 进入当前流程节点之后，成功执行过该配方；TargetId = 配方 ID。
        /// 空产出 / 耗尽牌的配方也算成功；只在当前节点内有效（进入新节点会清零）。
        /// </summary>
        RecipePerformed,
    }

    /// <summary>一个门控条件。</summary>
    [Serializable]
    public sealed class Gate
    {
        public GateKind Kind;
        public string TargetId = "";
        public int Count = 1;
    }

    /// <summary>流程节点类型。</summary>
    public enum FlowNodeKind
    {
        Stage,
        Ending,
    }

    /// <summary>flow.json 的一个节点。阶段推进、清桌面、发牌、主线剧情都挂在这里。</summary>
    [Serializable]
    public sealed class FlowNodeData
    {
        public string Id;
        public FlowNodeKind Kind = FlowNodeKind.Stage;

        /// <summary>进入本节点后案件的阶段；None = 清掉阶段（结案后）。</summary>
        public CaseStage CaseStage = CaseStage.None;

        public string DisplayName = "";

        /// <summary>进入前提（全部满足）。</summary>
        public List<Gate> EnterGates = new List<Gate>();

        public string SwitchToSceneId;
        public bool ClearCards;

        /// <summary>
        /// 进入本节点时先移除全部非人物卡（地点 / 物品，含已收起的旧卡与占位卡），
        /// 再执行 GrantCardIds；人物卡保留。这样本节点新发的物品卡不会被误删。
        /// </summary>
        public bool RemoveNonPersonCards;

        /// <summary>
        /// 进入本节点时移除所有“已收起”的卡（即别的场景拿到的非跨场景卡），
        /// 在 GrantCardIds 之前执行。用于剧情强制回到警局时把现场卡彻底清掉。
        /// 跨场景卡与仍属于当前场景的卡不受影响。
        /// </summary>
        public bool RemoveParkedCards;

        public List<string> GrantCardIds = new List<string>();

        /// <summary>
        /// 进入本节点时先只记下待发的牌，等 EnterDialogueId 播完后再发。
        /// 表现层在对白队列清空时调用 CaseSession.ReleaseDeferredCardGrants()；
        /// 无表现层的测试/模拟端同样要显式释放。当前用于 ST2。
        /// </summary>
        public bool GrantCardsAfterEnterDialogue;

        public List<string> AddQuestionPageIds = new List<string>();

        /// <summary>AddQuestionPageIds 按给定顺序插到问题本最前（而不是追加到末尾）。</summary>
        public bool AddQuestionPagesToFront;

        public List<string> RemoveQuestionPageIds = new List<string>();
        public List<string> SetFlags = new List<string>();
        public string EnterDialogueId;
        public string EnterNewspaperId;

        /// <summary>推进条件。</summary>
        public Gate CompletedGate;

        public string CompletedDialogueId;
        public string CompletedNewspaperId;

        /// <summary>下一个节点；空 = 终局。</summary>
        public string NextNodeId;
    }

    /// <summary>flow.json 根对象。</summary>
    [Serializable]
    public sealed class FlowData
    {
        public string StartNodeId;
        public List<FlowNodeData> Nodes = new List<FlowNodeData>();
    }
}
