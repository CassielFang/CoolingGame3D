using System;
using System.Collections.Generic;

namespace CoolingGame.Core
{
    /// <summary>卡牌大类。表现层按它选边框 / 卡面模板。</summary>
    public enum CardCategory
    {
        Location,
        Item,
        Person,
    }

    /// <summary>action 枚举：与 recipes.json 的 Action 字符串一一对应。</summary>
    public enum ActionKind
    {
        Investigate,
        Talk,
        Go,
    }

    /// <summary>视觉小说里按图片 ArtKey 生效的全局裁剪 / 锚点 / 缩放。</summary>
    [Serializable]
    public sealed class VisualNovelImageProfile
    {
        public string ArtKey;
        public float CropLeft;
        public float CropTop;
        public float CropRight;
        public float CropBottom;
        public float AnchorX;
        public float AnchorY;
        public float Scale = 1f;
    }

    /// <summary>视觉小说对话框的全局样式。默认值等于原 prefab 外观。</summary>
    [Serializable]
    public sealed class DialogueBoxStyle
    {
        public float Width = 1920f;
        public float Height = 1440f;
        public float Opacity = 1f;
        public string BackgroundArtKey = "";
        public string Alignment = "Center";
    }

    /// <summary>case.json</summary>
    [Serializable]
    public sealed class CaseMeta
    {
        public string Id;
        public string Title;
        public string Summary = "";
        public int SchemaVersion = 1;
        public int TimeBudget = -1;
        public string StartSceneId;
        public string StartingDetectiveId;
        public List<string> StartingCardIds = new List<string>();
        public string FinalQuestionPageId;
        public string OpeningDialogueId;
        public string ClosingDialogueId;
        public List<VisualNovelImageProfile> VisualNovelImages = new List<VisualNovelImageProfile>();
        public DialogueBoxStyle DialogueBox = new DialogueBoxStyle();
    }

    /// <summary>cards.json 的一项。</summary>
    [Serializable]
    public sealed class CardData
    {
        public string Id;
        public string DisplayName;
        public CardCategory Category;
        public string ArtKey = "";
        public string Description = "";
        public string ClueId;
        public bool CrossScene;
    }

    /// <summary>clues.json 的一项。来源不存，用配方反查。</summary>
    [Serializable]
    public sealed class ClueData
    {
        public string Id;
        public string Text;
        public List<string> Keywords = new List<string>();
    }

    /// <summary>scenes.json 的一项。显示名 / 说明一律去 cards.json 查。</summary>
    [Serializable]
    public sealed class SceneData
    {
        public string Id;
        public string BackgroundArtKey = "";
    }

    /// <summary>detectives.json 的一项。显示名 / 说明一律去 cards.json 查。</summary>
    [Serializable]
    public sealed class DetectiveData
    {
        public string Id;
        public string PortraitArtKey = "";
        public string PortraitSmileKey = "";
        public string PortraitQuestionKey = "";
    }

    /// <summary>newspapers.json 的一项。</summary>
    [Serializable]
    public sealed class NewspaperData
    {
        public string Id;
        public string Title;
        public string Body;

        /// <summary>分段（带解锁线索）。为空时退化成按 Body 切行、全部解锁。</summary>
        public List<NewspaperSectionData> Sections = new List<NewspaperSectionData>();
    }

    /// <summary>报纸里的一段：UnlockClueId 为空表示一开始就能看。</summary>
    [Serializable]
    public sealed class NewspaperSectionData
    {
        public string Text;
        public string UnlockClueId;
    }
}
