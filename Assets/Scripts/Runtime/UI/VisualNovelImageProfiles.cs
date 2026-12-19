using System;
using CoolingGame.Core;
using CoolingGame.Runtime.Data;
using UnityEngine;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 视觉小说专用的图片全局处理：只在播放对白时生效，不影响卡牌、桌面常驻立绘等显示。
    /// 数据来自 case.json 的 VisualNovelImages，按对白里的原始 ArtKey 匹配。
    /// </summary>
    internal static class VisualNovelImageProfiles
    {
        public static VisualNovelImageProfile Find(string artKey)
        {
            if (string.IsNullOrEmpty(artKey))
            {
                return null;
            }

            try
            {
                CaseMeta meta = CaseContent.Load().Case;
                if (meta?.VisualNovelImages == null)
                {
                    return null;
                }

                for (int i = 0; i < meta.VisualNovelImages.Count; i++)
                {
                    VisualNovelImageProfile profile = meta.VisualNovelImages[i];
                    if (profile != null && string.Equals(profile.ArtKey, artKey, StringComparison.Ordinal))
                    {
                        return profile;
                    }
                }
            }
            catch (Exception)
            {
                // 资源未加载时按无全局调整处理，不打断对白播放。
            }

            return null;
        }

        public static float CropAspect(VisualNovelImageProfile profile, Texture texture)
        {
            float width = Fraction(1f - Left(profile) - Right(profile));
            float height = Fraction(1f - Top(profile) - Bottom(profile));
            return texture.width * width / Mathf.Max(1f, texture.height * height);
        }

        /// <summary>
        /// 负裁剪产生的透明空位（左、右、上、下），单位与内容高度相同。
        /// contentHeight 是可见内容实际显示高度（已包含全局缩放和单帧缩放）。
        /// </summary>
        public static Vector4 Padding(
            VisualNovelImageProfile profile,
            Texture texture,
            float contentHeight)
        {
            if (profile == null || texture == null || texture.height <= 0)
            {
                return Vector4.zero;
            }

            float visibleWidth = Fraction(1f - Left(profile) - Right(profile));
            float visibleHeight = Fraction(1f - Top(profile) - Bottom(profile));
            float sourceHeight = texture.height * visibleHeight;
            if (sourceHeight <= 0.001f)
            {
                return Vector4.zero;
            }

            float unitsPerPixel = contentHeight / sourceHeight;
            return new Vector4(
                Mathf.Max(0f, -profile.CropLeft) * texture.width * unitsPerPixel,
                Mathf.Max(0f, -profile.CropRight) * texture.width * unitsPerPixel,
                Mathf.Max(0f, -profile.CropTop) * texture.height * unitsPerPixel,
                Mathf.Max(0f, -profile.CropBottom) * texture.height * unitsPerPixel);
        }

        public static float Scale(VisualNovelImageProfile profile)
        {
            return profile != null && profile.Scale > 0f ? profile.Scale : 1f;
        }

        public static Vector2 Anchor(VisualNovelImageProfile profile)
        {
            return profile != null
                ? new Vector2(profile.AnchorX, profile.AnchorY)
                : Vector2.zero;
        }

        /// <summary>
        /// UGUI RawImage.uvRect。Unity 贴图的 y 从底部算起，所以 Top 裁剪要换成
        /// bottom / height；水平翻转从裁剪区域的右边开始往左采样。
        /// </summary>
        public static Rect UvRect(VisualNovelImageProfile profile, bool flipX)
        {
            float left = Left(profile);
            float right = Right(profile);
            float top = Top(profile);
            float bottom = Bottom(profile);
            float width = Fraction(1f - left - right);
            float height = Fraction(1f - top - bottom);
            return new Rect(
                flipX ? 1f - right : left,
                bottom,
                flipX ? -width : width,
                height);
        }

        private static float Left(VisualNovelImageProfile profile) =>
            profile != null ? Mathf.Clamp01(profile.CropLeft) : 0f;

        private static float Right(VisualNovelImageProfile profile) =>
            profile != null ? Mathf.Clamp01(profile.CropRight) : 0f;

        private static float Top(VisualNovelImageProfile profile) =>
            profile != null ? Mathf.Clamp01(profile.CropTop) : 0f;

        private static float Bottom(VisualNovelImageProfile profile) =>
            profile != null ? Mathf.Clamp01(profile.CropBottom) : 0f;

        private static float Fraction(float value) => Mathf.Max(0.001f, value);
    }
}
