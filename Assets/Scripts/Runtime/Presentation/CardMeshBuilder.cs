using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 把一张带 alpha 的贴图"挤出"成一个有厚度的薄板网格。
///
/// 为什么需要它：卡牌如果是普通 Cube，投影永远是矩形；如果只用 Quad 贴图，
/// 形状对了但**没有厚度、不投影**。这个工具按 alpha 采样出一堆小方块，
/// 顶面/底面/侧面都补齐，于是卡牌既有真实形状，又能投出对应的影子。
///
/// 网格分辨率（gridW/gridH）决定形状精度：48×54 在 0.28 宽的卡上大约是
/// 6mm 一格，远看边缘足够圆滑，顶点数约 4 万，对桌面游戏完全够用。
/// </summary>
public static class CardMeshBuilder
{
    /// <summary>从贴图生成挤出网格。</summary>
    /// <param name="tex">必须可读（Read/Write Enabled）。</param>
    /// <param name="width">世界尺寸的宽。</param>
    /// <param name="height">世界尺寸的高（对应贴图的纵向）。</param>
    /// <param name="thickness">厚度。</param>
    /// <param name="alphaCutoff">透明度阈值（0–1）。</param>
    /// <param name="smoothSilhouette">
    /// 是否用双线性采样 + 低通把轮廓取到亚格子精度。默认关闭以保持卡牌原有行为；
    /// 美术拍摄这类需要平滑边缘的场景打开它，并把 gridW/gridH 提到接近贴图分辨率。
    /// </param>
    /// <param name="preserveAspect">
    /// 是否按贴图自身宽高比等比缩放后放进 width × height 的框里（居中，可能留透明边）。
    /// 打开后网格不会再被拉伸变形；默认关闭以保持 PhotoStudio 等已有行为。
    /// </param>
    public static Mesh Build(
        Texture2D tex,
        float width,
        float height,
        float thickness,
        int gridW = 48,
        int gridH = 54,
        float alphaCutoff = 0.5f,
        bool smoothSilhouette = false,
        bool preserveAspect = false) =>
        Build(tex, width, height, thickness, out _, gridW, gridH, alphaCutoff, smoothSilhouette, preserveAspect);

    internal static Mesh Build(Texture2D tex, float width, float height, float thickness,
        out FaceMask mask, int gridW, int gridH, float alphaCutoff,
        bool smoothSilhouette = false, bool preserveAspect = false)
    {
        bool[,] solid = SampleSolidMask(tex, gridW, gridH, alphaCutoff, smoothSilhouette);

        // 每格上下两面，只有外轮廓和孔洞有侧面。一次分配，避免发牌时反复扩容。
        int quads = 0;
        for (int y = 0; y < gridH; y++)
        {
            for (int x = 0; x < gridW; x++)
            {
                if (!solid[x, y]) continue;
                quads += 6;
                // 每对相邻格子共享的两面都不生成。
                if (x > 0 && solid[x - 1, y]) quads -= 2;
                if (y > 0 && solid[x, y - 1]) quads -= 2;
            }
        }
        var verts = new List<Vector3>(quads * 4);
        var uvs = new List<Vector2>(quads * 4);
        var tris = new List<int>(quads * 6);
        var normals = new List<Vector3>(quads * 4);

        float drawWidth = width;
        float drawHeight = height;
        if (preserveAspect && tex != null && tex.width > 0 && tex.height > 0)
        {
            float textureAspect = tex.width / (float)tex.height;
            float boxAspect = width / Mathf.Max(0.0001f, height);
            if (textureAspect > boxAspect)
            {
                drawHeight = width / textureAspect;
            }
            else
            {
                drawWidth = height * textureAspect;
            }
        }

        mask = new FaceMask(solid, drawWidth, drawHeight);
        float cw = drawWidth / gridW;
        float ch = drawHeight / gridH;
        float hx = drawWidth * 0.5f;
        float hz = drawHeight * 0.5f;
        float hy = thickness * 0.5f;

        for (int gy = 0; gy < gridH; gy++)
        {
            for (int gx = 0; gx < gridW; gx++)
            {
                if (!solid[gx, gy])
                {
                    continue;
                }

                float x0 = gx * cw - hx;
                float x1 = (gx + 1) * cw - hx;
                float z0 = gy * ch - hz;
                float z1 = (gy + 1) * ch - hz;
                float u0 = (float)gx / gridW;
                float u1 = (float)(gx + 1) / gridW;
                float v0 = (float)gy / gridH;
                float v1 = (float)(gy + 1) / gridH;

                // 顶面（朝 +Y）
                AddQuad(verts, uvs, tris, normals,
                    new Vector3(x0, hy, z0), new Vector3(x0, hy, z1),
                    new Vector3(x1, hy, z1), new Vector3(x1, hy, z0),
                    new Vector2(u0, v0), new Vector2(u0, v1),
                    new Vector2(u1, v1), new Vector2(u1, v0),
                    Vector3.up);

                // 底面（朝 -Y）
                AddQuad(verts, uvs, tris, normals,
                    new Vector3(x0, -hy, z0), new Vector3(x1, -hy, z0),
                    new Vector3(x1, -hy, z1), new Vector3(x0, -hy, z1),
                    new Vector2(u0, v0), new Vector2(u1, v0),
                    new Vector2(u1, v1), new Vector2(u0, v1),
                    Vector3.down);

                // 四个侧面：只有邻居不实心时才需要
                if (!Neighbor(solid, gx, gy - 1, gridW, gridH))
                {
                    AddQuad(verts, uvs, tris, normals,
                        new Vector3(x0, -hy, z0), new Vector3(x1, -hy, z0),
                        new Vector3(x1, hy, z0), new Vector3(x0, hy, z0),
                        new Vector2(u0, v0), new Vector2(u1, v0),
                        new Vector2(u1, v0), new Vector2(u0, v0),
                        Vector3.back);
                }
                if (!Neighbor(solid, gx, gy + 1, gridW, gridH))
                {
                    AddQuad(verts, uvs, tris, normals,
                        new Vector3(x1, -hy, z1), new Vector3(x0, -hy, z1),
                        new Vector3(x0, hy, z1), new Vector3(x1, hy, z1),
                        new Vector2(u1, v1), new Vector2(u0, v1),
                        new Vector2(u0, v1), new Vector2(u1, v1),
                        Vector3.forward);
                }
                if (!Neighbor(solid, gx - 1, gy, gridW, gridH))
                {
                    AddQuad(verts, uvs, tris, normals,
                        new Vector3(x0, -hy, z1), new Vector3(x0, -hy, z0),
                        new Vector3(x0, hy, z0), new Vector3(x0, hy, z1),
                        new Vector2(u0, v1), new Vector2(u0, v0),
                        new Vector2(u0, v0), new Vector2(u0, v1),
                        Vector3.left);
                }
                if (!Neighbor(solid, gx + 1, gy, gridW, gridH))
                {
                    AddQuad(verts, uvs, tris, normals,
                        new Vector3(x1, -hy, z0), new Vector3(x1, -hy, z1),
                        new Vector3(x1, hy, z1), new Vector3(x1, hy, z0),
                        new Vector2(u1, v0), new Vector2(u1, v1),
                        new Vector2(u1, v1), new Vector2(u1, v0),
                        Vector3.right);
                }
            }
        }

        var mesh = new Mesh { name = tex.name + "_Extruded" };
        mesh.indexFormat = verts.Count > 65000
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetNormals(normals);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    // 与挤出网格共用采样结果，鼠标移动时无需重新读贴图。坐标是正面或背面自身的 XZ。
    internal readonly struct FaceMask
    {
        private readonly bool[,] _solid;
        private readonly float _width, _height;

        public FaceMask(bool[,] solid, float width, float height)
        {
            _solid = solid;
            _width = width;
            _height = height;
        }

        public bool Contains(Vector3 point)
        {
            if (_solid == null) return true;
            float u = point.x / _width + 0.5f;
            float v = point.z / _height + 0.5f;
            if (u < 0 || u >= 1 || v < 0 || v >= 1) return false;
            return _solid[(int)(u * _solid.GetLength(0)), (int)(v * _solid.GetLength(1))];
        }
    }

    private static bool[,] SampleSolidMask(
        Texture2D tex,
        int gridW,
        int gridH,
        float alphaCutoff,
        bool smooth)
    {
        // RGBA32 与 Color32 布局一致，可直接读取 mip 0。其他格式仍由 Unity 转换。
        System.ReadOnlySpan<Color32> pixels = tex.format == TextureFormat.RGBA32
            ? tex.GetPixelData<Color32>(0).AsReadOnlySpan()
            : tex.GetPixels32();
        int tw = tex.width;
        int th = tex.height;

        var solid = new bool[gridW, gridH];

        if (!smooth)
        {
            for (int gy = 0; gy < gridH; gy++)
            {
                for (int gx = 0; gx < gridW; gx++)
                {
                    int sx = Mathf.Clamp((int)((gx + 0.5f) / gridW * tw), 0, tw - 1);
                    int sy = Mathf.Clamp((int)((gy + 0.5f) / gridH * th), 0, th - 1);
                    solid[gx, gy] = pixels[sy * tw + sx].a > alphaCutoff * 255f;
                }
            }

            return solid;
        }

        // 平滑路径：先双线性采样出浮点 alpha（贴图自身的抗锯齿过渡带被保下来），
        // 再跑一遍 3x3 低通，最后按阈值二值化。这样边界落在双线性过渡带里，
        // 不再被吸附到格子边界，挤出后的侧墙就看不到“楼梯”。
        var alpha = new float[gridW, gridH];
        for (int gy = 0; gy < gridH; gy++)
        {
            float v = (gy + 0.5f) / gridH;
            for (int gx = 0; gx < gridW; gx++)
            {
                float u = (gx + 0.5f) / gridW;
                alpha[gx, gy] = SampleAlphaBilinear(pixels, tw, th, u, v);
            }
        }

        var blurred = new float[gridW, gridH];
        for (int gy = 0; gy < gridH; gy++)
        {
            for (int gx = 0; gx < gridW; gx++)
            {
                float sum = 0f;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int y = Mathf.Clamp(gy + dy, 0, gridH - 1);
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = Mathf.Clamp(gx + dx, 0, gridW - 1);
                        sum += alpha[x, y];
                    }
                }

                blurred[gx, gy] = sum / 9f;
            }
        }

        float cutoff = Mathf.Clamp(alphaCutoff, 0.02f, 0.98f);
        for (int gy = 0; gy < gridH; gy++)
        {
            for (int gx = 0; gx < gridW; gx++)
            {
                solid[gx, gy] = blurred[gx, gy] > cutoff;
            }
        }

        return solid;
    }

    private static float SampleAlphaBilinear(System.ReadOnlySpan<Color32> pixels, int tw, int th, float u, float v)
    {
        float x = Mathf.Clamp(u * tw - 0.5f, 0f, tw - 1f);
        float y = Mathf.Clamp(v * th - 0.5f, 0f, th - 1f);
        int x0 = (int)x;
        int y0 = (int)y;
        int x1 = Mathf.Min(x0 + 1, tw - 1);
        int y1 = Mathf.Min(y0 + 1, th - 1);
        float fx = x - x0;
        float fy = y - y0;

        float a00 = pixels[y0 * tw + x0].a;
        float a10 = pixels[y0 * tw + x1].a;
        float a01 = pixels[y1 * tw + x0].a;
        float a11 = pixels[y1 * tw + x1].a;

        float top = Mathf.Lerp(a00, a10, fx);
        float bottom = Mathf.Lerp(a01, a11, fx);
        return Mathf.Lerp(top, bottom, fy) / 255f;
    }

    private static bool Neighbor(bool[,] solid, int x, int y, int w, int h)
    {
        return x >= 0 && y >= 0 && x < w && y < h && solid[x, y];
    }

    private static void AddQuad(
        List<Vector3> verts,
        List<Vector2> uvs,
        List<int> tris,
        List<Vector3> normals,
        Vector3 a, Vector3 b, Vector3 c, Vector3 d,
        Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud,
        Vector3 normal)
    {
        int i = verts.Count;
        verts.Add(a);
        verts.Add(b);
        verts.Add(c);
        verts.Add(d);
        uvs.Add(ua);
        uvs.Add(ub);
        uvs.Add(uc);
        uvs.Add(ud);
        normals.Add(normal);
        normals.Add(normal);
        normals.Add(normal);
        normals.Add(normal);
        tris.Add(i);
        tris.Add(i + 1);
        tris.Add(i + 2);
        tris.Add(i);
        tris.Add(i + 2);
        tris.Add(i + 3);
    }
}
