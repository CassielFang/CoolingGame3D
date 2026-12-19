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

    /// <summary>
    /// 一张图在 1920×1080 画布里的微调。X/Y 是描点偏移（向右/向上为正），
    /// Scale 是相对默认大小的倍率，FlipX 是水平镜像。null 表示全部用默认值。
    /// </summary>
    [Serializable]
    public sealed class DialogueImageLayout
    {
        public float X;
        public float Y;
        public float Scale = 1f;
        public bool FlipX;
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
        public DialogueImageLayout LeftLayout;
        public DialogueImageLayout RightLayout;
        public DialogueImageLayout ImageLayout;
    }
}
