using CoolingGame.Runtime.Art;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace CoolingGame.Tests
{
    /// <summary>
    /// 场景投影配置、摆位工具草稿与背景目录的冒烟测试。
    /// 投影位置由设计师在 SceneProjectionLab 中自由摆位并显式写回，这里只守住
    /// “能渲染、贴图/尺寸有效、五个地点都有配置、剪影板底边不贴桌、草稿与正式配置互相独立”等数据完整性，
    /// 不再用固定的安全区或坐标限制摆位。
    /// 说明：FocusTest 脚本在默认 Assembly-CSharp，程序集测试不能直接引用，所以用 SerializedObject 读配置。
    /// </summary>
    public class SceneProjectionTests
    {
        private const string ProfilePath = "Assets/Data/SceneProjectionProfile.asset";
        private const string CatalogPath = "Assets/Art/ArtCatalog.asset";

        [Test]
        public void SceneProjectionProfile_CoversAllLocationsWithValidLayers()
        {
            ScriptableObject profile = AssetDatabase.LoadAssetAtPath<ScriptableObject>(ProfilePath);
            Assert.IsNotNull(profile, "找不到场景投影配置：" + ProfilePath);

            var serialized = new SerializedObject(profile);
            SerializedProperty materialProperty = serialized.FindProperty("CutoutMaterial");
            Assert.IsNotNull(materialProperty);
            Material cutoutMaterial = materialProperty.objectReferenceValue as Material;
            Assert.IsNotNull(cutoutMaterial, "配置没有指定剪影板材质");
            Assert.AreEqual("CoolingGame/SceneProjectionCutout", cutoutMaterial.shader.name);
            Assert.GreaterOrEqual(serialized.FindProperty("LayoutVersion").intValue, 2,
                "配置还没有升级到独立投影光的剪影板布局");

            SerializedProperty scenes = serialized.FindProperty("Scenes");
            Assert.IsNotNull(scenes);
            Assert.AreEqual(5, scenes.arraySize, "第一章五个地点都应有投影配置");

            string[] expected = { "S00", "S01", "S02", "S03", "S04" };
            for (int i = 0; i < expected.Length; i++)
            {
                SerializedProperty found = null;
                for (int sceneIndex = 0; sceneIndex < scenes.arraySize; sceneIndex++)
                {
                    SerializedProperty candidate = scenes.GetArrayElementAtIndex(sceneIndex);
                    if (candidate.FindPropertyRelative("SceneId").stringValue == expected[i])
                    {
                        found = candidate;
                        break;
                    }
                }

                Assert.IsNotNull(found, "缺少地点投影：" + expected[i]);

                Vector3 lightPosition = found.FindPropertyRelative("LightPosition").vector3Value;
                Assert.Greater(lightPosition.y, 0.5f, $"{expected[i]} 的投影光高度异常");
                Vector3 lightTarget = found.FindPropertyRelative("LightTarget").vector3Value;
                Assert.Greater(Vector3.Distance(lightPosition, lightTarget), 0.1f,
                    $"{expected[i]} 的投影光缺少有效瞄准方向");

                Color lightColor = found.FindPropertyRelative("LightColor").colorValue;
                Assert.Greater(lightColor.r + lightColor.g + lightColor.b, 0.01f,
                    $"{expected[i]} 的投影光颜色无效");
                Assert.Greater(found.FindPropertyRelative("LightIntensity").floatValue, 0f,
                    $"{expected[i]} 的投影光强度必须大于 0");
                Assert.Greater(found.FindPropertyRelative("LightRange").floatValue, 0f,
                    $"{expected[i]} 的投影光范围必须大于 0");
                float spot = found.FindPropertyRelative("SpotAngle").floatValue;
                float inner = found.FindPropertyRelative("InnerSpotAngle").floatValue;
                Assert.Greater(spot, inner, $"{expected[i]} 的投影光内角必须小于外角");
                Assert.That(found.FindPropertyRelative("ShadowStrength").floatValue, Is.InRange(0.01f, 1f));

                SerializedProperty layers = found.FindPropertyRelative("Layers");
                Assert.IsNotNull(layers);
                Assert.Greater(layers.arraySize, 0, $"{expected[i]} 没有剪影板图层");

                for (int layerIndex = 0; layerIndex < layers.arraySize; layerIndex++)
                {
                    SerializedProperty layer = layers.GetArrayElementAtIndex(layerIndex);
                    string label = layer.FindPropertyRelative("Label").stringValue;
                    Assert.IsNotNull(layer.FindPropertyRelative("Mask").objectReferenceValue, $"{expected[i]} / {label} 没有遮罩贴图");
                    Vector2 size = layer.FindPropertyRelative("BoardSize").vector2Value;
                    Assert.Greater(size.x, 0f, $"{expected[i]} / {label} 宽度必须大于 0");
                    Assert.Greater(size.y, 0f, $"{expected[i]} / {label} 高度必须大于 0");
                    Vector3 position = layer.FindPropertyRelative("BoardPosition").vector3Value;
                    Assert.Greater(position.y - size.y * 0.5f, 0f,
                        $"{expected[i]} / {label} 剪影板底边必须离开桌面");
                    Assert.That(layer.FindPropertyRelative("Cutoff").floatValue, Is.InRange(0f, 1f));
                }
            }
        }

        [Test]
        public void ProjectionLab_HasDedicatedDraftProfileAndScene()
        {
            const string labScenePath = "Assets/Scenes/SceneProjectionLab.unity";
            const string labProfilePath = "Assets/Data/SceneProjectionLab.asset";

            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(labScenePath),
                "找不到独立的投影摆位测试场景：" + labScenePath);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/Main.unity"),
                "找不到主场景：Assets/Scenes/Main.unity");

            ScriptableObject game = AssetDatabase.LoadAssetAtPath<ScriptableObject>(ProfilePath);
            ScriptableObject draft = AssetDatabase.LoadAssetAtPath<ScriptableObject>(labProfilePath);
            Assert.IsNotNull(game, "找不到正式投影配置：" + ProfilePath);
            Assert.IsNotNull(draft, "找不到投影摆位草稿：" + labProfilePath);
            Assert.AreNotSame(game, draft, "摆位草稿必须是独立资产，不能直接改正式配置");

            var serialized = new SerializedObject(draft);
            Assert.IsNotNull(serialized.FindProperty("CutoutMaterial").objectReferenceValue,
                "摆位草稿缺少剪影板材质");
            Assert.GreaterOrEqual(serialized.FindProperty("LayoutVersion").intValue, 2,
                "摆位草稿还没有升级到独立投影光的剪影板布局");
            SerializedProperty scenes = serialized.FindProperty("Scenes");
            Assert.IsNotNull(scenes);
            Assert.Greater(scenes.arraySize, 0, "摆位草稿中还没有任何地点配置");
        }

        [Test]
        public void BackgroundCatalog_HasTalkBackdropsAndDialogueIllustrations()
        {
            ArtCatalog catalog = AssetDatabase.LoadAssetAtPath<ArtCatalog>(CatalogPath);
            Assert.IsNotNull(catalog, "找不到美术目录：" + CatalogPath);

            string[] required =
            {
                "scene/S02", "scene/S03", "scene/S04",
                "信封", "打开的信件", "染血的衣服", "祭坛彩绘", "两张尸体照片",
            };

            foreach (string key in required)
            {
                bool found = false;
                foreach (ArtCatalog.KeyedArt entry in catalog.Backgrounds)
                {
                    if (entry == null || entry.Key != key)
                    {
                        continue;
                    }

                    found = true;
                    Assert.IsNotNull(entry.Texture, "背景条目缺贴图：" + key);
                    break;
                }

                Assert.IsTrue(found, "美术目录缺少背景：" + key);
            }
        }
    }
}
