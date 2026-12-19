using System;
using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>单次闪烁的亮度形状。</summary>
    public enum TutorGlowBlinkMode
    {
        [InspectorName("正弦（默认）")]
        Sine = 0,

        [InspectorName("线性三角")]
        Linear = 1,

        [InspectorName("双闪")]
        DoubleBlink = 2,

        [InspectorName("方波")]
        Square = 3,

        [InspectorName("自定义曲线")]
        Custom = 4,
    }

    /// <summary>
    /// 开局教学光晕的全部可调参数。挂在 TableConfig 里直接编辑，
    /// 编辑器「游戏设置」窗口（Tools/策划/游戏设置）或 TableConfig Inspector 的
    /// 「保存当前光晕设置」按钮会把这一组值写进 TutorGlowProfile 资产，
    /// 下次进 Play 时由 TableConfig 自动加载。
    /// </summary>
    [Serializable]
    public struct TutorGlowSettings
    {
        [Tooltip("光晕贴图：外发光边框图（如 Assets/Art/VFX/VFX_04_新卡外发光边框_520x670）。贴图会铺满『可见卡面尺寸 + 2×Width』的四边形，中间应镂空，边框带透明衰减")]
        public Texture2D GlowTexture;

        [Tooltip("光晕从卡牌边缘向外的宽度（米）；贴图按这个宽度整体放大包住卡面")]
        [Range(0.002f, 0.08f)] public float Width;

        [Tooltip("按钮上的光晕整体缩放比例；1 = 贴合按钮，调大调小可用于调试按钮光晕的大小")]
        [Range(0.2f, 3f)] public float ButtonGlowScale;

        [Tooltip("光晕亮度倍率；大于 1 会吃到场景 Bloom，更像真正的光")]
        [Range(0.2f, 4f)] public float Intensity;

        [Tooltip("闪烁速度；越大闪得越快（1.6 约 2 秒一次）")]
        [Range(0f, 10f)] public float BlinkSpeed;

        [Tooltip("最暗时的不透明度")]
        [Range(0f, 1f)] public float AlphaMin;

        [Tooltip("最亮时的不透明度")]
        [Range(0f, 1f)] public float AlphaMax;

        [Tooltip("光晕颜色；与贴图自带的颜色相乘（美术图想保持原色就填白）")]
        public Color Color;

        [Tooltip("单次闪烁的形状。选「自定义曲线」后，用下面的 BlinkCurve 画任意亮暗节奏")]
        public TutorGlowBlinkMode BlinkMode;

        [Tooltip("自定义单次闪烁曲线：横轴是一次闪烁的相位 0→1，纵轴 0=AlphaMin、1=AlphaMax")]
        public AnimationCurve BlinkCurve;

        public static TutorGlowSettings Default => new TutorGlowSettings
        {
            GlowTexture = null,
            Width = 0.018f,
            ButtonGlowScale = 1f,
            Intensity = 1.8f,
            BlinkSpeed = 1.6f,
            AlphaMin = 0.22f,
            AlphaMax = 0.82f,
            Color = new Color(1f, 1f, 1f, 1f),
            BlinkMode = TutorGlowBlinkMode.Sine,
            BlinkCurve = CreatePulseCurve(),
        };

        /// <summary>
        /// 求当前时刻的闪烁亮度系数（0→1）。<paramref name="time"/> 是累计缩放时间，
        /// 相位按 BlinkSpeed/π 循环，保证默认正弦和旧版完全一致。
        /// </summary>
        public float EvaluateBlink(float time)
        {
            float phase = Mathf.Repeat(time * BlinkSpeed / Mathf.PI, 1f);
            switch (BlinkMode)
            {
                case TutorGlowBlinkMode.Linear:
                    // 0→1→0 的三角波
                    return 1f - Mathf.Abs(phase * 2f - 1f);
                case TutorGlowBlinkMode.DoubleBlink:
                    // 一个循环里两次亮灭
                    return Mathf.Abs(Mathf.Sin(phase * Mathf.PI * 2f));
                case TutorGlowBlinkMode.Square:
                    return phase < 0.5f ? 1f : 0f;
                case TutorGlowBlinkMode.Custom:
                    return BlinkCurve != null && BlinkCurve.length > 0
                        ? Mathf.Clamp01(BlinkCurve.Evaluate(phase))
                        : Mathf.Sin(phase * Mathf.PI);
                default:
                    return Mathf.Sin(phase * Mathf.PI);
            }
        }

        /// <summary>给「自定义曲线」预置一条近似正弦的脉冲，方便在它上面改。</summary>
        public static AnimationCurve CreatePulseCurve()
        {
            const int steps = 8;
            var curve = new AnimationCurve();
            for (int i = 0; i <= steps; i++)
            {
                float x = (float)i / steps;
                curve.AddKey(x, Mathf.Sin(x * Mathf.PI));
            }

            return curve;
        }

        /// <summary>把滑条/手填可能越界的值收进安全范围。</summary>
        public TutorGlowSettings Clamped()
        {
            TutorGlowSettings s = this;
            s.Width = Mathf.Clamp(s.Width, 0.001f, 0.2f);
            // 旧配置里还没有这个字段时 Unity 会读成 0，这里按 1 处理，避免按钮光晕直接消失。
            s.ButtonGlowScale = s.ButtonGlowScale <= 0f ? 1f : Mathf.Clamp(s.ButtonGlowScale, 0.2f, 3f);
            s.Intensity = Mathf.Clamp(s.Intensity, 0f, 8f);
            s.BlinkSpeed = Mathf.Clamp(s.BlinkSpeed, 0f, 20f);
            s.AlphaMin = Mathf.Clamp01(s.AlphaMin);
            s.AlphaMax = Mathf.Clamp01(s.AlphaMax);
            if (s.AlphaMax < s.AlphaMin)
            {
                s.AlphaMax = s.AlphaMin;
            }

            if (s.BlinkCurve == null || s.BlinkCurve.length == 0)
            {
                s.BlinkCurve = CreatePulseCurve();
            }

            return s;
        }
    }
}
