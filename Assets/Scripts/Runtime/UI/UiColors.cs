using UnityEngine;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// UI 文字颜色工具：保留亮度和透明度，去掉彩色。
    /// 视觉小说与各类面板的文字都通过它统一去色。
    /// </summary>
    public static class UiColors
    {
        public static Color Desaturate(Color color)
        {
            float gray = color.r * 0.299f + color.g * 0.587f + color.b * 0.114f;
            return new Color(gray, gray, gray, color.a);
        }
    }
}
