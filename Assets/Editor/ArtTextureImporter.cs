using UnityEditor;
using UnityEngine;

namespace CoolingGame.EditorTools
{
    /// <summary>
    /// 美术导入规则。放在 Assets/Art 下的贴图走这里，保证：
    /// - 卡面不压缩、保留 alpha（CardMeshBuilder 要按 alpha 采样形状，必须 Read/Write）；
    /// - 不被 NPOT 缩放，保持原图纵横比；
    /// - 开 mipmap + 各向异性过滤，斜视角看卡面不闪。
    ///
    /// 只在导入时生效。已有资源用菜单「Tools/美术/重新应用导入设置」批量刷一遍。
    /// </summary>
    public sealed class ArtTextureImporter : AssetPostprocessor
    {
        private const string ArtRoot = "Assets/Art/";

        private void OnPreprocessTexture()
        {
            string path = assetPath.Replace('\\', '/');
            if (!path.StartsWith(ArtRoot))
            {
                return;
            }

            var importer = (TextureImporter)assetImporter;

            bool isCardSurface = path.StartsWith(ArtRoot + "Cards/")
                                 || path.StartsWith(ArtRoot + "Shapes/")
                                 || path.StartsWith(ArtRoot + "Photos/")
                                 || path.StartsWith(ArtRoot + "Test/Photos/")
                                 || path.StartsWith(ArtRoot + "Test/Cards/")
                                 || IsLegacyCardTexture(path);

            bool isPortrait = path.StartsWith(ArtRoot + "Portraits/");
            bool isUi = path.StartsWith(ArtRoot + "UI/")
                        || path.StartsWith(ArtRoot + "Test/UI/");

            if (isUi)
            {
                // UI 素材要当 Sprite 用（Image.sprite），不挤网格、不读像素
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = 100f;
                importer.alphaIsTransparency = true;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.sRGBTexture = true;
                importer.maxTextureSize = 2048;
                importer.isReadable = false;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;

                // 对话框是九宫格：框线保持原样、只拉伸中间，否则整张图（含透明边）会被压扁
                if (path.EndsWith("对话框.png"))
                {
                    var settings = new TextureImporterSettings();
                    importer.ReadTextureSettings(settings);
                    settings.spriteBorder = new Vector4(46f, 26f, 46f, 26f);
                    importer.SetTextureSettings(settings);
                }

                return;
            }

            importer.textureType = TextureImporterType.Default;
            importer.textureShape = TextureImporterShape.Texture2D;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 4;
            importer.sRGBTexture = true;
            importer.maxTextureSize = isCardSurface ? 2048 : 1024;

            // 卡面 / 形状图要在运行时按 alpha 挤网格，必须保留 CPU 副本。
            // 立绘也会被当成人物卡面用（挤出人形卡），所以同样要可读；
            // 桌面木纹这类纯材质贴图保持不可读，省内存。
            importer.isReadable = isCardSurface || isPortrait;

            // 卡面与立绘都不压缩：立绘在放大展示/挤出人形卡面时要保持原图精度。
            importer.textureCompression = isCardSurface || isPortrait
                ? TextureImporterCompression.Uncompressed
                : TextureImporterCompression.CompressedHQ;
        }

        /// <summary>早期的 Card_*.png / Shape_*.png 直接放在 Assets/Art 根目录。</summary>
        private static bool IsLegacyCardTexture(string path)
        {
            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            if (path.IndexOf('/', ArtRoot.Length) >= 0)
            {
                return false;
            }

            return name.StartsWith("Card_") || name.StartsWith("Shape_");
        }

        [MenuItem("Tools/美术/重新应用导入设置")]
        private static void ReimportArt()
        {
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Art" });
            try
            {
                AssetDatabase.StartAssetEditing();
                foreach (string guid in guids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                AssetDatabase.Refresh();
            }

            Debug.Log($"[美术] 已重新应用 {guids.Length} 张贴图的导入设置。");
        }
    }
}
