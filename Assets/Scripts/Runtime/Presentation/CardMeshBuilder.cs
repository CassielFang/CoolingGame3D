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
    public static Mesh Build(
        Texture2D tex,
        float width,
        float height,
        float thickness,
        int gridW = 48,
        int gridH = 54,
        float alphaCutoff = 0.5f)
    {
        bool[,] solid = SampleSolidMask(tex, gridW, gridH, alphaCutoff);

        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        var normals = new List<Vector3>();

        float cw = width / gridW;
        float ch = height / gridH;
        float hx = width * 0.5f;
        float hz = height * 0.5f;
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

    private static bool[,] SampleSolidMask(Texture2D tex, int gridW, int gridH, float alphaCutoff)
    {
        Color32[] pixels = tex.GetPixels32();
        int tw = tex.width;
        int th = tex.height;

        var solid = new bool[gridW, gridH];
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
