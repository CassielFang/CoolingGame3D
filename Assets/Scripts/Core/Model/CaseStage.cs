using System;

namespace CoolingGame.Core
{
    /// <summary>
    /// 案件一的阶段。控制剧情推进口与配方是否可用。
    /// 阶段由 flow.json 的节点切换：进入节点时立即生效。
    /// </summary>
    public enum CaseStage
    {
        /// <summary>
        /// 没有阶段（例如结案后）。
        /// 配方要求 None 时永远不可用——「空等于无法使用」。
        /// </summary>
        None,

        /// <summary>阶段一：VN01 播放之前。</summary>
        Stage1,

        /// <summary>阶段二：VN01 播放之后、结案之前。</summary>
        Stage2,

        /// <summary>阶段三：Q05 填写完成后的收束阶段（结束阶段之前）。</summary>
        Stage3,
    }
}
