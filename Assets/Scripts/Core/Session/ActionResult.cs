using System.Collections.Generic;

namespace CoolingGame.Core
{
    /// <summary>行动失败的原因。规则层只给枚举，文案归表现层。</summary>
    public enum ActionFailure
    {
        None = 0,
        UnknownCard,
        InvalidContextCard,
        NoMatchingRecipe,
        MissingContextCards,
        BlockedByFlags,
        NotEnoughTime,
        WrongDetective,
        CaseClosed,
    }

    /// <summary>一次操作的直接结果。表现层据此播动画、弹提示。</summary>
    public sealed class ActionResult
    {
        public string PrimaryCardId;
        public ActionKind Action;

        public bool Success;

        public ActionFailure Failure = ActionFailure.None;

        /// <summary>失败提示（中文）。成功时为空。</summary>
        public string Message = "";

        public string RecipeId;

        public readonly List<ClueEntry> NewClues = new List<ClueEntry>();
        public readonly List<CardState> ArrivedCards = new List<CardState>();
        public readonly List<string> ConsumedCardIds = new List<string>();
        public readonly List<string> ShowDialogueIds = new List<string>();
        public readonly List<string> NewFlags = new List<string>();

        public string OutputNewspaperId;

        /// <summary>切换到的场景（没换为 null）。</summary>
        public string SceneId;

        public int TimeCost;

        public static ActionResult Fail(ActionFailure failure, string message)
        {
            return new ActionResult
            {
                Success = false,
                Failure = failure,
                Message = message,
            };
        }
    }

    /// <summary>某个行动当前可不可用。</summary>
    public enum UnavailableReason
    {
        None = 0,

        /// <summary>缺少前置（flag 没满足）。</summary>
        MissingPrerequisite,

        /// <summary>得换个办案人。</summary>
        WrongDetective,

        Unknown,
    }

    /// <summary>「这张卡能做什么」。完全由配方反推，卡上不配行动。</summary>
    public readonly struct ActionOption
    {
        public ActionOption(
            ActionKind action,
            int contextSlotCount,
            int minContextSlotCount,
            bool isAvailable,
            UnavailableReason reason)
        {
            Action = action;
            ContextSlotCount = contextSlotCount;
            MinContextSlotCount = minContextSlotCount;
            IsAvailable = isAvailable;
            Reason = reason;
        }

        public ActionKind Action { get; }

        /// <summary>UI 最多显示几个附加卡槽。</summary>
        public int ContextSlotCount { get; }

        /// <summary>当前可用配方中有能接收附加卡的行动，包括空槽也能执行的情况。</summary>
        public bool SupportsContext => IsAvailable && ContextSlotCount > 0;

        /// <summary>
        /// 要能执行，至少要填几个附加卡槽。
        /// 0 = 存在「不用附加卡」的配方，确认键可以直接点。
        /// </summary>
        public int MinContextSlotCount { get; }

        public bool IsAvailable { get; }

        public UnavailableReason Reason { get; }
    }
}
