using System;
using System.Collections.Generic;

namespace CoolingGame.Core
{
    /// <summary>
    /// recipes.json 的一项：组合层的一条边。
    /// 「玩家这次操作直接导致的结果」都写在这里；主线剧情推进入口在 flow.json。
    /// </summary>
    [Serializable]
    public sealed class RecipeData
    {
        public string Id;
        public string Note = "";
        public ActionKind Action;

        /// <summary>行动对象卡；空 = 任意卡。</summary>
        public string PrimaryCardId;

        /// <summary>附加卡槽。数量即 UI 卡槽数，提交必须完全一致。</summary>
        public List<string> RequiredContextCardIds = new List<string>();

        public List<string> RequiredFlags = new List<string>();
        public string RequiredDetectiveId;
        public string RequiredSceneId;
        public List<string> OutputClueIds = new List<string>();
        public List<string> OutputCardIds = new List<string>();
        public List<string> SetFlags = new List<string>();
        public string OutputSceneId;
        public List<string> OutputQuestionPageIds = new List<string>();
        public string OutputNewspaperId;
        public List<string> ShowDialogueIds = new List<string>();

        /// <summary>执行后从桌上移除的卡。主卡或附加卡都可以写。第一章是 I00/I01/I02。</summary>
        public List<string> ConsumedCardIds = new List<string>();

        public bool ConsumeContextCards;
        public int TimeCost = 1;

        /// <summary>
        /// 匹配优先级：精确卡 ID +4、通配 0；附加卡与前置 flag 各按 min(n,3) 加分。
        /// 同分时表内靠前的胜出（由 <see cref="CaseBundle"/> 保序后交给选择器处理）。
        /// </summary>
        public int Specificity
        {
            get
            {
                int score = string.IsNullOrEmpty(PrimaryCardId) ? 0 : 4;
                score += Math.Min(RequiredContextCardIds == null ? 0 : RequiredContextCardIds.Count, 3);
                score += Math.Min(RequiredFlags == null ? 0 : RequiredFlags.Count, 3);
                return score;
            }
        }
    }
}
