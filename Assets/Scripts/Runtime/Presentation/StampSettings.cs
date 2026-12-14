using System;
using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// [CHECKED] 落章动画的全部可调参数。
    ///
    /// 由场景里的 <see cref="TableConfig"/> 存一份（菜单 Tools/策划/游戏设置 里可调），
    /// 发牌时下发给每张卡片的 <see cref="CardView"/> 执行。
    ///
    /// 设计上刻意把"起手高度"压得很低：印章是贴在卡面上的，抬太高会浮到别的牌前面，
    /// 看着像穿模；默认 0.004 和卡牌厚度（0.003）差不多，基本贴着卡面。
    /// </summary>
    [Serializable]
    public struct StampSettings
    {
        [Tooltip("砸下来：从起手高度落到卡面、从起手缩放压到压印缩放所用的时间（秒）")]
        [Range(0.01f, 2f)] public float DropDuration;

        [Tooltip("回弹：压印之后轻轻弹回的时间（秒）")]
        [Range(0f, 2f)] public float BounceDuration;

        [Tooltip("定住：从回弹尺寸回到最终尺寸的时间（秒）")]
        [Range(0f, 2f)] public float SettleDuration;

        [Tooltip("起手高度：印章从卡面上方多高处落下（米）。太大会浮在别的牌前面")]
        [Range(0f, 0.05f)] public float StartLift;

        [Tooltip("起手缩放：落章瞬间的比例，1 = 最终尺寸；大于 1 会盖到邻卡上")]
        [Range(0.01f, 2f)] public float StartScale;

        [Tooltip("压印缩放：砸到底时压扁到的比例")]
        [Range(0.01f, 1.5f)] public float PressScale;

        [Tooltip("回弹缩放：回弹时弹到的比例，之后回到 1")]
        [Range(0.5f, 2f)] public float BounceScale;

        public static StampSettings Default => new StampSettings
        {
            DropDuration = 0.30f,
            BounceDuration = 0.20f,
            SettleDuration = 0.20f,
            StartLift = 0.004f,
            StartScale = 1.05f,
            PressScale = 0.94f,
            BounceScale = 1.02f,
        };

        /// <summary>夹到安全范围：时长/缩放不能是 0 或负数。</summary>
        public StampSettings Clamped()
        {
            return new StampSettings
            {
                DropDuration = Mathf.Max(0.01f, DropDuration),
                BounceDuration = Mathf.Max(0f, BounceDuration),
                SettleDuration = Mathf.Max(0f, SettleDuration),
                StartLift = Mathf.Max(0f, StartLift),
                StartScale = Mathf.Max(0.01f, StartScale),
                PressScale = Mathf.Max(0.01f, PressScale),
                BounceScale = Mathf.Max(0.01f, BounceScale),
            };
        }
    }
}
