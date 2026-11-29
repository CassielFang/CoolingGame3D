using System.IO;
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
    /// </summary>
    public static class FontAssetTools
    {
        private const string FontFolder = "Assets/Art/Fonts";

        [MenuItem("Tools/美术/生成中文字体资产", false, 10)]
        public static void BuildFontAssets()
        {
            BuildOne("ChillHuoFangSong-Regular.ttf", "ChillHuoFangSong SDF");
            BuildOne("ChillHuoFangSong-Bold.ttf", "ChillHuoFangSongBold SDF");
            BuildOne("XiangCuiJiXueSong-Regular.ttf", "XiangCuiJiXueSong SDF");
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static void BuildOne(string fileName, string assetName)
        {
            string fontPath = FontFolder + "/" + fileName;
            var font = AssetDatabase.LoadAssetAtPath<Font>(fontPath);
            if (font == null)
            {
                Debug.LogWarning("[字体] 找不到 " + fontPath);
                return;
            }

            string assetPath = FontFolder + "/" + assetName + ".asset";
            if (AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(assetPath) != null)
            {
                Debug.Log("[字体] 已存在，跳过：" + assetPath);
                return;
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
                Debug.LogError("[字体] 生成失败：" + fileName);
                return;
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
        }
    }
}
