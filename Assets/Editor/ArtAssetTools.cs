using System.Collections.Generic;
using System.IO;
using CoolingGame.Core;
using CoolingGame.Runtime.Art;
using CoolingGame.Runtime.Data;
using CoolingGame.Runtime.Presentation;
using UnityEditor;
using UnityEngine;

namespace CoolingGame.EditorTools
{
    /// <summary>
    /// 美术资产的初始化与自动填充。
    ///
    /// 自动填充只是给个起点：按 cards.json 的 DisplayName 去 Assets/Art/Cards、Portraits
    /// 里找同名 / 包含关系的图。匹配不上的留空，等人手工拖——
    /// 这正是「少写硬编码，多留手调」的意思。
    /// </summary>
    public static class ArtAssetTools
    {
        private const string CatalogPath = "Assets/Art/ArtCatalog.asset";
        private const string ProfilePath = "Assets/Art/CardVisualProfile.asset";
        private const string CardsFolder = "Assets/Art/Cards";
        private const string PortraitsFolder = "Assets/Art/Portraits";
        private const string GeneratedFolder = "Assets/Generated/Cards";
        private const string CaseDirectory = "Assets/Resources/Cases/Chapter1";

        [MenuItem("Tools/美术/初始化美术资产（创建 + 自动填充）", false, 1)]
        public static void InitializeArtAssets()
        {
            ArtCatalog catalog = LoadOrCreate<ArtCatalog>(CatalogPath);
            CardVisualProfile profile = LoadOrCreate<CardVisualProfile>(ProfilePath);

            catalog.DefaultCardBack = Load<Texture2D>(CardsFolder + "/胶片卡背.png");
            catalog.FallbackCardShape = null;
            catalog.FallbackLocationShape = null;
            catalog.FallbackItemShape = null;
            catalog.FallbackPersonShape = null;

            profile.FaceMaterial = Load<Material>("Assets/Materials/M_CaseFile.mat");
            profile.BackMaterial = Load<Material>("Assets/Materials/M_CardFrame.mat");
            profile.FrameTexture = catalog.DefaultCardBack;
            profile.SurfacePhysics = Load<PhysicsMaterial>("Assets/Physics/Card_NoBounce.physicMaterial");

            const string uiFolder = "Assets/Art/UI/";
            catalog.ActionPanelSprite = Load<Sprite>(uiFolder + "操作框.png");
            catalog.CardSlotSprite = Load<Sprite>(uiFolder + "交互槽位.png");
            catalog.DialogueBoxSprite = Load<Sprite>(uiFolder + "对话框.png");
            catalog.NotebookSprite = Load<Sprite>(uiFolder + "笔记本.png");
            catalog.NewspaperSprite = Load<Sprite>(uiFolder + "报纸背景.png");

            int matched = FillCards(catalog);
            FillPortraits(catalog);

            EditorUtility.SetDirty(catalog);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            Debug.Log($"[美术] 目录已填充：{matched}/{catalog.Cards.Count} 张卡找到卡面图。"
                      + "其余请在 ArtCatalog 里手工拖图。");
            Selection.activeObject = catalog;
        }

        [MenuItem("Tools/美术/重新按卡名填充卡面", false, 2)]
        public static void RefillCards()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ArtCatalog>(CatalogPath);
            if (catalog == null)
            {
                Debug.LogError("找不到 " + CatalogPath + "，先跑「初始化美术资产」。");
                return;
            }

            int matched = FillCards(catalog);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            Debug.Log($"[美术] 卡面重新匹配：{matched}/{catalog.Cards.Count} 张有图。");
        }

        /// <summary>把运行/编辑模式下生成的卡牌网格与材质存成资产，否则保存场景会丢。</summary>
        public static void PersistGeneratedCard(CardView view)
        {
            if (view == null || Application.isPlaying)
            {
                return;
            }

            var filter = view.GetComponent<MeshFilter>();
            var renderer = view.GetComponent<MeshRenderer>();
            if (filter == null || filter.sharedMesh == null || renderer == null)
            {
                return;
            }

            EnsureFolder(GeneratedFolder);

            if (!AssetDatabase.Contains(filter.sharedMesh))
            {
                string meshPath = GeneratedFolder + "/" + filter.sharedMesh.name + ".asset";
                AssetDatabase.DeleteAsset(meshPath);
                AssetDatabase.CreateAsset(filter.sharedMesh, meshPath);
            }

            Material material = renderer.sharedMaterial;
            if (material != null && !AssetDatabase.Contains(material))
            {
                string materialPath = GeneratedFolder + "/" + material.name + ".mat";
                AssetDatabase.DeleteAsset(materialPath);
                AssetDatabase.CreateAsset(material, materialPath);
            }
        }

        [MenuItem("Tools/美术/清理生成的卡牌资产", false, 3)]
        public static void CleanGenerated()
        {
            if (AssetDatabase.IsValidFolder(GeneratedFolder))
            {
                AssetDatabase.DeleteAsset(GeneratedFolder);
                AssetDatabase.Refresh();
                Debug.Log("[美术] 已清理 " + GeneratedFolder);
            }
        }

        private static int FillCards(ArtCatalog catalog)
        {
            if (!Directory.Exists(CaseDirectory))
            {
                Debug.LogError("找不到案件目录：" + CaseDirectory);
                return 0;
            }

            CaseBundle bundle;
            try
            {
                bundle = CaseJsonLoader.LoadFromDirectory(CaseDirectory);
            }
            catch (System.Exception ex)
            {
                Debug.LogError("读案件数据失败：" + ex.Message);
                return 0;
            }

            var cardsPool = LoadPool(new[] { CardsFolder });
            var portraitsPool = LoadPool(new[] { PortraitsFolder });

            catalog.Cards.Clear();
            int matched = 0;

            foreach (CardData card in bundle.Cards)
            {
                var entry = new ArtCatalog.CardArt { CardId = card.Id };

                // 先按卡名在「道具图」里找卡面
                entry.Face = Match(card.DisplayName, cardsPool);

                // 人物卡如果卡面没找到，退一步找立绘（立绘同样是这张脸）
                if (entry.Face == null && card.Category == CardCategory.Person)
                {
                    entry.Face = MatchPortrait(card.DisplayName, portraitsPool);
                }

                if (entry.Face != null)
                {
                    matched++;
                }

                catalog.Cards.Add(entry);
            }

            return matched;
        }

        private static void FillPortraits(ArtCatalog catalog)
        {
            catalog.Portraits.Clear();

            // dialogues.json 里的 ArtKey 命名很规整：char/<角色>_<表情>
            AddPortrait(catalog, "char/mp01_default", "莫里森-默认psd");
            AddPortrait(catalog, "char/mp01_smile", "莫里森-微笑psd");
            AddPortrait(catalog, "char/mp01_question", "莫里森-质问psd");
            AddPortrait(catalog, "char/mp02_default", "雪莉-默认psd");
            AddPortrait(catalog, "char/mp02_smile", "雪莉-微笑psd");
            AddPortrait(catalog, "char/mp02_question", "雪莉-质问psd");
            AddPortrait(catalog, "char/sp01_default", "SP01_绅士_半身_450x480");
            AddPortrait(catalog, "char/sp02_default", "SP02_警员_半身_450x480");
            AddPortrait(catalog, "char/sp03_default", "SP03_女路人剪影_半身_450x480");
            AddPortrait(catalog, "char/sp04_default", "SP04_路人女2_半身_450x480");
            AddPortrait(catalog, "char/p06_default", "P06_舞女_半身_450x480");
            AddPortrait(catalog, "char/p07_default", "P07_沙龙女主人_半身_450x480");
        }

        private static void AddPortrait(ArtCatalog catalog, string key, string fileName)
        {
            Texture2D texture = Load<Texture2D>(PortraitsFolder + "/Silhouettes/" + fileName + ".png")
                                ?? Load<Texture2D>(PortraitsFolder + "/" + fileName + ".png");
            if (texture != null)
            {
                catalog.Portraits.Add(new ArtCatalog.KeyedArt { Key = key, Texture = texture });
            }
        }

        private static List<NamedTexture> LoadPool(string[] folders)
        {
            var pool = new List<NamedTexture>();
            var seen = new HashSet<string>();

            foreach (string folder in folders)
            {
                foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { folder }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!seen.Add(path))
                    {
                        continue;
                    }

                    var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                    if (texture != null)
                    {
                        pool.Add(new NamedTexture(Path.GetFileNameWithoutExtension(path), texture));
                    }
                }
            }

            return pool;
        }

        private static Texture2D Match(string displayName, List<NamedTexture> pool)
        {
            if (string.IsNullOrEmpty(displayName))
            {
                return null;
            }

            // 卡背不是卡面
            const string backName = "胶片卡背";

            NamedTexture best = null;
            int bestScore = 0;

            foreach (NamedTexture candidate in pool)
            {
                if (candidate.Name == backName)
                {
                    continue;
                }

                int score = MatchScore(displayName, candidate.Name);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }

            return bestScore > 0 ? best.Texture : null;
        }

        private static Texture2D MatchPortrait(string displayName, List<NamedTexture> pool)
        {
            NamedTexture best = null;
            int bestScore = 0;

            foreach (NamedTexture candidate in pool)
            {
                // 立绘两种命名：莫里森-默认psd / P06_舞女_半身_450x480
                if (!candidate.Name.Contains("psd") && !candidate.Name.Contains("半身"))
                {
                    continue;
                }

                int score = MatchScore(displayName, candidate.Name);
                if (score <= 0)
                {
                    continue;
                }

                // 同一角色有几张表情时，先用「默认」
                if (candidate.Name.Contains("默认"))
                {
                    score += 10;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }

            return bestScore > 0 ? best.Texture : null;
        }

        /// <summary>名字重叠越多越像；0 表示没关系。</summary>
        private static int MatchScore(string displayName, string fileName)
        {
            if (fileName == displayName)
            {
                return 1000;
            }

            if (fileName.StartsWith(displayName) || displayName.StartsWith(fileName))
            {
                return 500 + Mathf.Min(fileName.Length, displayName.Length);
            }

            if (fileName.Contains(displayName) || displayName.Contains(fileName))
            {
                return 100 + Mathf.Min(fileName.Length, displayName.Length);
            }

            return 0;
        }

        private static T LoadOrCreate<T>(string path) where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null)
            {
                return asset;
            }

            asset = ScriptableObject.CreateInstance<T>();
            string folder = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(folder))
            {
                EnsureFolder(folder);
            }

            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            return asset;
        }

        private static T Load<T>(string path) where T : Object
        {
            return AssetDatabase.LoadAssetAtPath<T>(path);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string leaf = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent))
            {
                EnsureFolder(parent);
                AssetDatabase.CreateFolder(parent, leaf);
            }
        }

        private sealed class NamedTexture
        {
            public readonly string Name;
            public readonly Texture2D Texture;

            public NamedTexture(string name, Texture2D texture)
            {
                Name = name;
                Texture = texture;
            }
        }
    }
}
