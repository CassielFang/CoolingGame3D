using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 新卡的出场路线：从哪张卡（或桌面中心）出现、往哪个方向一格一格落桌。
    ///
    /// 只定义在 Runtime，实现在 Assembly-CSharp（FocusTest.CardDealPath）——
    /// Runtime 的 asmdef 引用不到 Focus 脚本，所以桌面按接口找实现；
    /// 场景里没有实现时，发牌退回旧的「牌堆 → 中心堆叠」行为。
    /// </summary>
    public interface ICardDealPath
    {
        /// <summary>
        /// 开一批新卡。同一次行动 / 同一个阶段节点产出的卡算一批，共用一条路线。
        /// sourceCardId 为空 = 这批没有来源（开局 / 阶段发牌），从桌面中心开始。
        /// sourcePosition 是来源卡开批时的位置（来源卡之后被消耗/销毁也不影响）。
        /// sourceStillOnTable = 开批时来源卡还在桌上：在的话第一张要避开它的格子，不在的话来源格也能发。
        /// areaCenter 是桌面可用区域中心（XZ），用来确定「朝中心」的方向。
        /// </summary>
        void BeginBatch(
            string sourceCardId,
            Vector3 sourcePosition,
            Vector3 areaCenter,
            bool sourceStillOnTable);

        /// <summary>这批第 index 张新卡的落点；返回 false 表示算不出来（调用方兜底）。</summary>
        bool TryGetTarget(int index, out Vector3 target);

        /// <summary>这批已经全部规划完（牌可能还在飞）。</summary>
        void EndBatch();

        /// <summary>桌上没有牌还在飞了，可以清掉临时占位。</summary>
        void ClearClaims();
    }
}
