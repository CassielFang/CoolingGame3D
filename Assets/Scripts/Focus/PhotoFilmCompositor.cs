using System;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 把拍好的照片合成进胶片框，并做黑白 / 对比 / 颗粒 / 暗角。
    ///
    /// 输出尺寸 = 胶片框尺寸（640x720），窗口外保留胶片框的像素与 alpha，
    /// 所以成品可以直接当一张卡面贴图用（卡背 胶片卡背.png 就是这么做的）。
    /// </summary>
    public static class PhotoFilmCompositor
    {
        private const byte WhiteMin = 232;
        private const byte TransparentMax = 96;
        private const int MinWindow = 8;

        /// <summary>取照片窗口：Profile 里填了就用填的，否则自动检测胶片框中间的白色曝光窗。</summary>
        public static RectInt ResolveWindow(PhotoStudioProfile profile, Texture2D frame)
        {
            if (profile != null)
            {
                Rect rect = profile.windowRect;
                if (rect.width >= MinWindow && rect.height >= MinWindow)
                {
                    return new RectInt(
                        Mathf.RoundToInt(rect.x),
                        Mathf.RoundToInt(rect.y),
                        Mathf.RoundToInt(rect.width),
                        Mathf.RoundToInt(rect.height));
                }
            }

            return DetectWindow(frame);
        }

        /// <summary>
        /// 从中心向四周扫，找到中间那块连续区域：
        /// 白色曝光窗（胶片卡背）或透明镂空窗（镂空版胶片卡背）都支持。
        /// 只扫连续区域，所以不会把齿孔算进来（齿孔与窗口之间隔着黑边）。
        /// </summary>
        public static RectInt DetectWindow(Texture2D frame)
        {
            if (frame == null || !frame.isReadable)
            {
                return new RectInt(0, 0, 0, 0);
            }

            int w = frame.width;
            int h = frame.height;
            Color32[] pixels = frame.GetPixels32();
            int cx = w / 2;
            int cy = h / 2;
            Color32 center = pixels[cy * w + cx];

            if (IsWhite(center))
            {
                return Scan(pixels, w, h, cx, cy, IsWhite);
            }

            if (center.a <= TransparentMax)
            {
                return Scan(pixels, w, h, cx, cy, IsTransparent);
            }

            return new RectInt(0, 0, 0, 0);
        }

        private static RectInt Scan(Color32[] pixels, int width, int height, int cx, int cy, System.Func<Color32, bool> accept)
        {
            if (!accept(pixels[cy * width + cx]))
            {
                return new RectInt(0, 0, 0, 0);
            }

            int x0 = cx;
            int x1 = cx;
            int y0 = cy;
            int y1 = cy;

            while (x0 > 0 && accept(pixels[cy * width + x0 - 1])) x0--;
            while (x1 < width - 1 && accept(pixels[cy * width + x1 + 1])) x1++;
            while (y0 > 0 && accept(pixels[(y0 - 1) * width + cx])) y0--;
            while (y1 < height - 1 && accept(pixels[(y1 + 1) * width + cx])) y1++;

            return new RectInt(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
        }

        /// <summary>把照片贴进窗口，输出一张新的贴图。调用方负责释放。</summary>
        public static Texture2D Compose(PhotoStudioProfile profile, Texture2D frame, Texture2D photo, RectInt window)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            if (photo == null) throw new ArgumentNullException(nameof(photo));
            if (!frame.isReadable) throw new InvalidOperationException("胶片框贴图需要开启 Read/Write（Assets/Art/Cards 下的贴图默认已开启）。");
            if (!photo.isReadable) throw new InvalidOperationException("照片贴图需要开启 Read/Write。");

            int width = frame.width;
            int height = frame.height;
            Color32[] framePixels = frame.GetPixels32();
            Color32[] output = new Color32[framePixels.Length];
            Array.Copy(framePixels, output, framePixels.Length);

            Color32[] photoPixels = photo.GetPixels32();
            int photoWidth = photo.width;
            int photoHeight = photo.height;

            int x0 = Mathf.Clamp(window.x, 0, width);
            int y0 = Mathf.Clamp(window.y, 0, height);
            int x1 = Mathf.Clamp(window.x + window.width, 0, width);
            int y1 = Mathf.Clamp(window.y + window.height, 0, height);

            // 固定种子：同样的输入每次得到同样的颗粒，避免预览一闪一闪。
            var random = new System.Random(20251213);

            for (int y = y0; y < y1; y++)
            {
                float v = (y - window.y + 0.5f) / Mathf.Max(1, window.height);
                for (int x = x0; x < x1; x++)
                {
                    float u = (x - window.x + 0.5f) / Mathf.Max(1, window.width);
                    Color sample = SampleBilinear(photoPixels, photoWidth, photoHeight, u, v);

                    if (profile.blackAndWhite)
                    {
                        float lum = Luminance(sample);
                        lum = Grade(lum, profile);

                        float grain = ((float)random.NextDouble() - 0.5f) * 2f * profile.grain;
                        lum = Mathf.Clamp01(lum + grain);
                        lum *= Vignette(u, v, profile.vignette);

                        byte value = (byte)Mathf.RoundToInt(Mathf.Clamp01(lum) * 255f);
                        output[y * width + x] = new Color32(value, value, value, 255);
                    }
                    else
                    {
                        float r = Grade(sample.r, profile);
                        float g = Grade(sample.g, profile);
                        float b = Grade(sample.b, profile);

                        float grain = ((float)random.NextDouble() - 0.5f) * 2f * profile.grain;
                        float vig = Vignette(u, v, profile.vignette);
                        r = Mathf.Clamp01((r + grain) * vig);
                        g = Mathf.Clamp01((g + grain) * vig);
                        b = Mathf.Clamp01((b + grain) * vig);

                        output[y * width + x] = new Color32(
                            (byte)Mathf.RoundToInt(r * 255f),
                            (byte)Mathf.RoundToInt(g * 255f),
                            (byte)Mathf.RoundToInt(b * 255f),
                            255);
                    }
                }
            }

            var result = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            result.name = "PhotoStudio_Film";
            result.SetPixels32(output);
            result.Apply(false, false);
            return result;
        }

        private static bool IsWhite(Color32 pixel)
        {
            return pixel.a >= 200 && pixel.r >= WhiteMin && pixel.g >= WhiteMin && pixel.b >= WhiteMin;
        }

        private static bool IsTransparent(Color32 pixel)
        {
            return pixel.a <= TransparentMax;
        }

        private static float Luminance(Color color)
        {
            return color.r * 0.2126f + color.g * 0.7152f + color.b * 0.0722f;
        }

        private static float Grade(float value, PhotoStudioProfile profile)
        {
            value = Mathf.Clamp01(value * profile.exposure);
            value = Mathf.Clamp01((value - 0.5f) * profile.contrast + 0.5f);
            value = profile.blackLift + value * (1f - profile.blackLift);
            return Mathf.Clamp01(value);
        }

        private static float Vignette(float u, float v, float amount)
        {
            if (amount <= 0f)
            {
                return 1f;
            }

            float dx = u - 0.5f;
            float dy = v - 0.5f;
            float radius = Mathf.Sqrt(dx * dx + dy * dy) / 0.7071f;
            return 1f - amount * Mathf.SmoothStep(0.35f, 1.05f, radius);
        }

        private static Color SampleBilinear(Color32[] pixels, int width, int height, float u, float v)
        {
            float fx = Mathf.Clamp01(u) * (width - 1);
            float fy = Mathf.Clamp01(v) * (height - 1);

            int x0 = Mathf.FloorToInt(fx);
            int y0 = Mathf.FloorToInt(fy);
            int x1 = Mathf.Min(x0 + 1, width - 1);
            int y1 = Mathf.Min(y0 + 1, height - 1);

            float tx = fx - x0;
            float ty = fy - y0;

            Color c00 = pixels[y0 * width + x0];
            Color c10 = pixels[y0 * width + x1];
            Color c01 = pixels[y1 * width + x0];
            Color c11 = pixels[y1 * width + x1];

            Color top = Color.Lerp(c00, c10, tx);
            Color bottom = Color.Lerp(c01, c11, tx);
            return Color.Lerp(top, bottom, ty);
        }
    }
}
