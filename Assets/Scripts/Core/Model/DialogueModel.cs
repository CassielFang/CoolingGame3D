using System;
using System.Collections.Generic;

namespace CoolingGame.Core
{
    /// <summary>逐句剧情的一步长什么样。</summary>
    public enum DialogueLineKind
    {
        /// <summary>普通台词（左右立绘 + 对话框）。</summary>
        Line,

        /// <summary>黑底字幕。</summary>
        BlackScreen,

        /// <summary>整屏插图。</summary>
        Image,

        /// <summary>切场景指令（Text 里放场景 ID 或说明）。</summary>
        SceneChange,
    }

    /// <summary>dialogues.json 的一项。</summary>
    [Serializable]
    public sealed class DialogueScript
    {
        public string Id;
        public string Title = "";
        public List<DialogueLine> Lines = new List<DialogueLine>();
    }

    /// <summary>剧情里的一步。字段名与 JSON 逐字一致。</summary>
    [Serializable]
    public sealed class DialogueLine
    {
        public DialogueLineKind Kind = DialogueLineKind.Line;
        public string LeftArtKey = "";
        public string RightArtKey = "";
        public bool LeftDimmed;
        public bool RightDimmed;
        public string Speaker = "";
        public string Text = "";
        public string ImageArtKey = "";
    }
}
