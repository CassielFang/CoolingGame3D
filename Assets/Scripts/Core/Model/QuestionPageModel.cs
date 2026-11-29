using System;
using System.Collections.Generic;

namespace CoolingGame.Core
{
    /// <summary>questionPages.json 的一项：一张结案板。</summary>
    [Serializable]
    public sealed class QuestionPageData
    {
        public string Id;
        public string Title;
        public string Description = "";
        public string BackgroundArtKey = "";

        /// <summary>收齐这些线索才允许完成本页。</summary>
        public List<string> RequiredClueIds = new List<string>();

        /// <summary>或按线索数量要求（Q04 的 0/7）；0 = 不限。</summary>
        public int RequiredClueCount;

        /// <summary>卡槽；空 + 有线索要求 = 纯进度页。</summary>
        public List<QuestionSlotData> Slots = new List<QuestionSlotData>();

        /// <summary>本页填满时播放的剧情段。</summary>
        public string CompletedDialogueId;
    }

    /// <summary>问题页上的一个格子。</summary>
    [Serializable]
    public sealed class QuestionSlotData
    {
        public string Id;
        public string Label = "";
        public string Hint = "";
        public List<string> AcceptedCardIds = new List<string>();
        public List<string> AcceptedClueIds = new List<string>();
        public bool AcceptAnyCard;
        public bool AcceptAnyClue;
        public string AutoFilledCardId;
        public bool StrikeThroughWhenCorrect;
    }
}
