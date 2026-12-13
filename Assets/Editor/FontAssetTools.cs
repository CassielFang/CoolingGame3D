using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace CoolingGame.EditorTools
{
    /// <summary>
    /// 用交付的中文字体生成 TMP 动态字体资产。
    ///
    /// 为什么必须是 Dynamic：中文字符太多，静态图集会爆；Dynamic 会在运行时
    /// 按需把用到的字加进图集，只导入 ttf 就够。
    ///
    /// 字体来源是 Assets/Art/Fonts 下三个中文名子文件夹（寒蝉活仿宋0.100 /
    /// 油茶馓子体 / 香萃积雪宋）。根目录的 ttf 与它们中有几份是同一份字节，
    /// 所以这里只登记子文件夹里的文件；已存在的资产会跳过，重复执行安全。
    /// </summary>
    public static class FontAssetTools
    {
        private const string FontFolder = "Assets/Art/Fonts";

        // 字体文件（相对 FontFolder）→ TMP 字体资产名。
        private static readonly (string FontFile, string AssetName)[] Fonts =
        {
            ("寒蝉活仿宋0.100/ChillHuoFangSong_Regular.ttf", "ChillHuoFangSong SDF"),
            ("寒蝉活仿宋0.100/ChillHuoFangSong-ConBold.ttf", "ChillHuoFangSongBold SDF"),
            ("寒蝉活仿宋0.100/ChillHuoFangSong_ConRegular.ttf", "ChillHuoFangSongCon SDF"),
            ("油茶馓子体/油茶饊子體.ttf", "YouchaSanzLight SDF"),
            ("香萃积雪宋/XIANGCUIJIXUESONG Regular.ttf", "XiangCuiJiXueSong SDF"),
        };

        [MenuItem("Tools/美术/生成中文字体资产", false, 10)]
        public static void BuildFontAssets()
        {
            // 新拷进来的 ttf 可能还没被 Unity 导入（没有 .meta），先刷新一次。
            AssetDatabase.Refresh();

            int created = 0;
            foreach (var font in Fonts)
            {
                if (BuildOne(font.FontFile, font.AssetName))
                {
                    created++;
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[字体] 完成，新生成 " + created + " 个字体资产。");
        }

        private static bool BuildOne(string fontFile, string assetName)
        {
            string fontPath = FontFolder + "/" + fontFile;
            var font = AssetDatabase.LoadAssetAtPath<Font>(fontPath);
            if (font == null)
            {
                Debug.LogWarning("[字体] 找不到 " + fontPath);
                return false;
            }

            string assetPath = FontFolder + "/" + assetName + ".asset";
            if (AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(assetPath) != null)
            {
                Debug.Log("[字体] 已存在，跳过：" + assetPath);
                return false;
            }

            TMP_FontAsset fontAsset = TMP_FontAsset.CreateFontAsset(
                font,
                samplingPointSize: 48,
                atlasPadding: 5,
                GlyphRenderMode.SDFAA,
                atlasWidth: 1024,
                atlasHeight: 1024,
                AtlasPopulationMode.Dynamic,
                enableMultiAtlasSupport: true);

            if (fontAsset == null)
            {
                Debug.LogError("[字体] 生成失败：" + fontPath);
                return false;
            }

            fontAsset.name = assetName;
            AssetDatabase.CreateAsset(fontAsset, assetPath);

            // 图集与材质是子资产，不存进去引用会丢
            foreach (Texture2D atlas in fontAsset.atlasTextures)
            {
                if (atlas != null && !AssetDatabase.Contains(atlas))
                {
                    atlas.name = assetName + " Atlas";
                    AssetDatabase.AddObjectToAsset(atlas, fontAsset);
                }
            }

            if (fontAsset.material != null && !AssetDatabase.Contains(fontAsset.material))
            {
                fontAsset.material.name = assetName + " Material";
                AssetDatabase.AddObjectToAsset(fontAsset.material, fontAsset);
            }

            EditorUtility.SetDirty(fontAsset);
            Debug.Log("[字体] 已生成 " + assetPath);
            return true;
        }
    }
}
