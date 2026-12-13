using System.Collections.Generic;
using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 把卡面贴图的 alpha 剪影转成一张"边缘光晕"贴图：卡面外扩一圈 padding，
    /// 离剪影越远 alpha 越低，用距离场做衰减。
    ///
    /// 和走网格的方案相比，这里按**像素**计算：
    ///  - 光晕精度由贴图分辨率决定（默认 320 长边，可在 TutorGlowSettings 调），不再受卡牌挤出网格 52×58 的限制；
    ///  - 采样网格可以向外扩出贴图边界，所以卡面顶到图像边缘、甚至整张图完全不透明，
    ///    也一定能生成完整的一圈光；
    ///  - 生成一次即可，翻面时换贴图就行，不用重建网格。
    /// </summary>
    internal static class TutorGlowTexture
    {
        /// <summary>生成贴图时用到的参数：长边上限、衰减指数都来自 TutorGlowSettings。</summary>
        /// <param name="source">卡面贴图；null 表示直接按矩形生成。</param>
        /// <param name="maxResolution">贴图长边上限（像素）。</param>
        /// <param name="falloffPower">衰减指数，越大越贴边。</param>
        /// <param name="padX">返回：光晕在卡牌宽度方向外扩的米数。</param>
        /// <param name="padY">返回：光晕在卡牌高度方向外扩的米数。</param>
        public static Texture2D Generate(
            Texture2D source,
            float cardWidth,
            float cardHeight,
            float glowWidth,
            float alphaCutoff,
            int maxResolution,
            float falloffPower,
            out float padX,
            out float padY)
        {
            float safeWidth = Mathf.Max(0.001f, cardWidth);
            float safeHeight = Mathf.Max(0.001f, cardHeight);
            int maxRes = Mathf.Clamp(maxResolution, 64, 1024);
            float falloff = Mathf.Clamp(falloffPower, 0.2f, 6f);

            int srcW = maxRes;
            int srcH = Mathf.Max(1, Mathf.RoundToInt(maxRes * safeHeight / safeWidth));
            if (source != null)
            {
                srcW = Mathf.Max(1, source.width);
                srcH = Mathf.Max(1, source.height);
            }

            float scale = Mathf.Min(1f, maxRes / (float)Mathf.Max(srcW, srcH));
            int innerW = Mathf.Max(32, Mathf.RoundToInt(srcW * scale));
            int innerH = Mathf.Max(32, Mathf.RoundToInt(srcH * scale));

            float pixelsPerMeterX = innerW / safeWidth;
            float pixelsPerMeterY = innerH / safeHeight;
            int pad = Mathf.Clamp(
                Mathf.RoundToInt(glowWidth * Mathf.Min(pixelsPerMeterX, pixelsPerMeterY)),
                6,
                96);

            padX = pad / pixelsPerMeterX;
            padY = pad / pixelsPerMeterY;

            Texture2D texture = null;
            if (source != null)
            {
                try
                {
                    texture = Build(source, innerW, innerH, pad, alphaCutoff, falloff);
                }
                catch (UnityException)
                {
                    // 贴图没开 Read/Write：退回矩形光晕，至少不出现"没有高亮"
                    texture = null;
                }
            }

            if (texture == null)
            {
                texture = Build(null, innerW, innerH, pad, alphaCutoff, falloff);
            }

            return texture;
        }

        private static Texture2D Build(
            Texture2D source,
            int innerW,
            int innerH,
            int pad,
            float alphaCutoff,
            float falloffPower)
        {
            int width = innerW + pad * 2;
            int height = innerH + pad * 2;
            var solid = new bool[width, height];

            Color32[] pixels = null;
            if (source != null)
            {
                pixels = source.GetPixels32();
            }

            bool anySolid = false;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int innerX = x - pad;
                    int innerY = y - pad;
                    bool inside = innerX >= 0 && innerY >= 0 && innerX < innerW && innerY < innerH;
                    bool value = inside;

                    if (value && pixels != null)
                    {
                        float u = (innerX + 0.5f) / innerW;
                        float v = (innerY + 0.5f) / innerH;
                        value = SampleAlpha(pixels, source.width, source.height, u, v) > alphaCutoff * 255f;
                    }

                    solid[x, y] = value;
                    anySolid |= value;
                }
            }

            if (!anySolid)
            {
                return null;
            }

            bool[,] outside = ComputeOutside(solid, width, height);
            float[,] distance = DistanceToSolid(solid, width, height, pad + 2);
            var colors = new Color32[width * height];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float alpha;
                    if (solid[x, y])
                    {
                        // 卡面自己会盖住这里
                        alpha = 1f;
                    }
                    else if (outside[x, y])
                    {
                        float t = 1f - distance[x, y] / pad;
                        alpha = t <= 0f ? 0f : Mathf.Pow(t, falloffPower);
                    }
                    else
                    {
                        // 剪影内部的镂空（比如胶片齿孔）：透出去的是桌面，不能发光
                        alpha = 0f;
                    }

                    colors[y * width + x] = new Color32(
                        255,
                        255,
                        255,
                        (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255));
                }
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true, true)
            {
                name = (source != null ? source.name : "CardRect") + "_EdgeGlow",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };

            texture.SetPixels32(colors);
            texture.Apply(true, true);
            return texture;
        }

        private static float SampleAlpha(Color32[] pixels, int width, int height, float u, float v)
        {
            float fx = u * width - 0.5f;
            float fy = v * height - 0.5f;

            int x0 = Mathf.FloorToInt(fx);
            int y0 = Mathf.FloorToInt(fy);
            float tx = fx - x0;
            float ty = fy - y0;

            int x1 = Mathf.Clamp(x0 + 1, 0, width - 1);
            int y1 = Mathf.Clamp(y0 + 1, 0, height - 1);
            x0 = Mathf.Clamp(x0, 0, width - 1);
            y0 = Mathf.Clamp(y0, 0, height - 1);

            float a00 = pixels[y0 * width + x0].a;
            float a10 = pixels[y0 * width + x1].a;
            float a01 = pixels[y1 * width + x0].a;
            float a11 = pixels[y1 * width + x1].a;

            return Mathf.Lerp(Mathf.Lerp(a00, a10, tx), Mathf.Lerp(a01, a11, tx), ty);
        }

        /// <summary>
        /// 从 padding 外沿往内洪泛，标记真正"外部"的空像素。
        /// 剪影内部的镂空（胶片齿孔之类）不参与洪泛，否则会从洞里透出光晕。
        /// </summary>
        private static bool[,] ComputeOutside(bool[,] solid, int width, int height)
        {
            var outside = new bool[width, height];
            var stack = new Stack<int>();

            void Push(int x, int y)
            {
                if (x < 0 || y < 0 || x >= width || y >= height)
                {
                    return;
                }

                if (solid[x, y] || outside[x, y])
                {
                    return;
                }

                outside[x, y] = true;
                stack.Push(y * width + x);
            }

            for (int x = 0; x < width; x++)
            {
                Push(x, 0);
                Push(x, height - 1);
            }

            for (int y = 0; y < height; y++)
            {
                Push(0, y);
                Push(width - 1, y);
            }

            while (stack.Count > 0)
            {
                int id = stack.Pop();
                int x = id % width;
                int y = id / width;
                Push(x - 1, y);
                Push(x + 1, y);
                Push(x, y - 1);
                Push(x, y + 1);
            }

            return outside;
        }

        /// <summary>两遍 chamfer：每个像素到最近实心像素的距离（单位=像素）。</summary>
        private static float[,] DistanceToSolid(bool[,] solid, int width, int height, int maxDistance)
        {
            const float diagonal = 1.41421356f;
            float far = maxDistance + 2f;
            var distance = new float[width, height];

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    distance[x, y] = solid[x, y] ? 0f : far;
                }
            }

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    if (solid[x, y])
                    {
                        continue;
                    }

                    float best = distance[x, y];
                    if (x > 0)
                    {
                        best = Mathf.Min(best, distance[x - 1, y] + 1f);
                    }

                    if (y > 0)
                    {
                        best = Mathf.Min(best, distance[x, y - 1] + 1f);
                    }

                    if (x > 0 && y > 0)
                    {
                        best = Mathf.Min(best, distance[x - 1, y - 1] + diagonal);
                    }

                    if (x < width - 1 && y > 0)
                    {
                        best = Mathf.Min(best, distance[x + 1, y - 1] + diagonal);
                    }

                    distance[x, y] = Mathf.Min(best, far);
                }
            }

            for (int x = width - 1; x >= 0; x--)
            {
                for (int y = height - 1; y >= 0; y--)
                {
                    if (solid[x, y])
                    {
                        continue;
                    }

                    float best = distance[x, y];
                    if (x < width - 1)
                    {
                        best = Mathf.Min(best, distance[x + 1, y] + 1f);
                    }

                    if (y < height - 1)
                    {
                        best = Mathf.Min(best, distance[x, y + 1] + 1f);
                    }

                    if (x < width - 1 && y < height - 1)
                    {
                        best = Mathf.Min(best, distance[x + 1, y + 1] + diagonal);
                    }

                    if (x > 0 && y < height - 1)
                    {
                        best = Mathf.Min(best, distance[x - 1, y + 1] + diagonal);
                    }

                    distance[x, y] = Mathf.Min(best, far);
                }
            }

            return distance;
        }
    }
}
