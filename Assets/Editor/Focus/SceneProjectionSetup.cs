using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using CoolingGame.Runtime.Art;
using CoolingGame.Runtime.Presentation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FocusTest.EditorTools
{
    /// <summary>
    /// 一键生成场景投影资产、把 Director 装进 Main/FocusLab，并补齐背景美术目录。
    ///
    /// 菜单：Tools/策划/场景投影/生成配置并安装到场景
    /// 批处理：FocusTest.EditorTools.SceneProjectionSetup.ConfigureAll
    /// </summary>
    public static class SceneProjectionSetup
    {
        private const string MaterialPath = "Assets/Art/Environment/Shadow/Projection/SceneProjectionCutout.mat";
        private const string ShaderName = "CoolingGame/SceneProjectionCutout";
        private const string LegacyMaterialPath = "Assets/Art/Environment/Shadow/Projection/SceneProjectionShadow.mat";
        private const string ProfilePath = "Assets/Data/SceneProjectionProfile.asset";
        private const string CatalogPath = "Assets/Art/ArtCatalog.asset";
        private const string SceneDataPath = "Assets/Resources/Cases/Chapter1/scenes.json";
        private const string MainScenePath = "Assets/Scenes/Main.unity";
        private const string FocusLabScenePath = "Assets/Scenes/FocusLab.unity";

        private const string MaskFolder = "Assets/Art/Environment/Shadow/输出/gobo遮罩/";
        private const string AlphaFolder = "Assets/Art/Environment/Shadow/输出/透明发光/";
        private const string BackgroundFolder = "Assets/Art/Environment/Background/";

        private static readonly string[] BackgroundKeys =
        {
            "scene/S02", "scene/S03", "scene/S04",
            "信封", "打开的信件", "染血的衣服", "祭坛彩绘", "两张尸体照片",
        };

        // TableEnvironment 里旧显示名和 cards.json 不一致，地点切换提示会喊错名字；
        // 以地点卡（scenes.json 的权威名称）为准同步一次。
        private static readonly Dictionary<string, string> SceneDisplayNames = new Dictionary<string, string>
        {
            { "S00", "警察局" },
            { "S01", "砖瓦巷街道" },
            { "S02", "私人俱乐部" },
            { "S03", "青年读书沙龙" },
            { "S04", "教堂" },
        };

        [MenuItem("Tools/策划/场景投影/生成配置并安装到场景", false, 40)]
        public static void ConfigureFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            string previousScene = SceneManager.GetActiveScene().path;
            ConfigureAll();

            if (!string.IsNullOrEmpty(previousScene)
                && previousScene != MainScenePath
                && previousScene != FocusLabScenePath)
            {
                EditorSceneManager.OpenScene(previousScene, OpenSceneMode.Single);
            }
        }

        /// <summary>批处理入口；不弹任何对话框。</summary>
        public static void ConfigureAll()
        {
            PopulateBackgroundsAndSceneData();
            MigrateProjectionAssets();
        }

        /// <summary>只重建场景投影资产与 Main 里的 Director，不碰背景美术目录。</summary>
        public static void MigrateProjectionAssets()
        {
            SceneProjectionProfile profile = CreateOrUpdateProjectionAssets();
            if (profile == null)
            {
                return;
            }

            if (File.Exists(LegacyMaterialPath))
            {
                AssetDatabase.DeleteAsset(LegacyMaterialPath);
            }

            InstallDirector(MainScenePath, profile);
            // FocusLab 是纯 UI 试炼场景，没有 KeyLight / TableEnvironment，也没有 3D 桌面；
            // 不在这里挂 Director，避免留下一个永远不工作的空组件（投影预览用菜单渲染五场景预览）。
            RemoveDirectors(FocusLabScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[场景投影] 配置完成：" + ProfilePath);
        }

        private static SceneProjectionProfile CreateOrUpdateProjectionAssets()
        {
            EnsureFolder("Assets/Art/Environment/Shadow/Projection");
            EnsureFolder("Assets/Data");

            Shader shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                Debug.LogError("[场景投影] 找不到着色器 " + ShaderName + "，先导入 Assets/Shaders/Focus。");
                return null;
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            material.shader = shader;
            material.SetFloat("_Cutoff", 0.5f);
            material.SetFloat("_UseAlpha", 0f);
            material.SetFloat("_WhiteIsOpaque", 1f);
            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", new Color(0.85f, 0.92f, 1f, 1f));
            }

            EditorUtility.SetDirty(material);

            SceneProjectionProfile profile = AssetDatabase.LoadAssetAtPath<SceneProjectionProfile>(ProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<SceneProjectionProfile>();
                AssetDatabase.CreateAsset(profile, ProfilePath);
            }

            profile.CutoutMaterial = material;

            // 版本号 0 是旧的“桌面乘法阴影贴图”配置，必须重建为剪影板数据；
            // 版本号已达到当前版本的摆位是设计师成果，不覆盖。
            if (profile.LayoutVersion >= SceneProjectionProfile.CurrentLayoutVersion
                && profile.Scenes != null
                && profile.Scenes.Count > 0)
            {
                if (profile.Scenes[0].Layers == null)
                {
                    profile.Scenes[0].Layers = new List<SceneProjectionProfile.Layer>();
                }

                ProjectionSceneAssetLibrary.EnsureProfileFolders(profile, true);
                EditorUtility.SetDirty(profile);
                Debug.Log("[场景投影] 保留现有剪影板摆位配置（" + profile.Scenes.Count + " 个地点）。");
                return profile;
            }

            profile.LayoutVersion = SceneProjectionProfile.CurrentLayoutVersion;
            if (profile.Scenes == null)
            {
                profile.Scenes = new List<SceneProjectionProfile.SceneConfig>();
            }

            profile.Scenes.Clear();

            // 以下坐标描述“影子最终落在桌面上的位置和大小”，生成器再按默认光位
            // 反推出剪影板的位置与尺寸。所有影子仍只摆在屏幕左上角的安全区
            // （桌面坐标 x -1.60..-0.55，y 0.15..0.86），右侧和下方留给看牌、拖牌。

            // S00 警察局·案件室：百叶窗作为左上角底纹，卷宗书堆、台灯、茶杯压在其上。
            profile.Scenes.Add(Scene(
                "S00", "警察局·案件室",
                Mask("S00-百叶窗影", "mask_13_百叶窗.png", true, new Vector2(-1.05f, 0.52f), new Vector2(1.00f, 0.62f), 0f, 0.58f),
                Mask("S00-书堆A", "mask_01_书堆A.png", false, new Vector2(-1.37f, 0.62f), new Vector2(0.34f, 0.34f), -14f),
                Cutout("S00-红花台灯", "alpha_03_红花台灯.png", new Vector2(-1.39f, 0.34f), new Vector2(0.24f, 0.32f), 8f),
                Mask("S00-瓷茶杯", "mask_08_瓷茶杯.png", false, new Vector2(-0.73f, 0.32f), new Vector2(0.20f, 0.20f), -22f)));

            // S01 砖瓦巷街道：两幅小帷幕收成临街橱窗，垂幔、帆船和落地灯都缩在角落。
            profile.Scenes.Add(Scene(
                "S01", "砖瓦巷街道",
                Mask("S01-绿绒帷幕", "mask_04_帷幕_绿绒.png", false, new Vector2(-1.40f, 0.44f), new Vector2(0.30f, 0.46f), 0f, 0.60f),
                Mask("S01-红绒帷幕", "mask_05_帷幕_红绒.png", false, new Vector2(-0.71f, 0.44f), new Vector2(0.28f, 0.44f), 0f, 0.60f),
                Mask("S01-垂幔", "mask_06_帷幕_垂幔.png", false, new Vector2(-1.05f, 0.75f), new Vector2(0.90f, 0.18f), 0f, 0.60f),
                Mask("S01-帆船模型", "mask_17_帆船模型.png", false, new Vector2(-1.05f, 0.33f), new Vector2(0.26f, 0.26f), -8f),
                Cutout("S01-绿灯落地灯", "alpha_04_绿灯落地灯.png", new Vector2(-0.70f, 0.345f), new Vector2(0.20f, 0.35f), 0f)));

            // S02 私人俱乐部：红帷幕靠左，双吊灯和留声机在上，台灯与茶杯在下。
            profile.Scenes.Add(Scene(
                "S02", "私人俱乐部",
                Mask("S02-红绒帷幕", "mask_05_帷幕_红绒.png", false, new Vector2(-1.42f, 0.46f), new Vector2(0.28f, 0.44f), 0f, 0.60f),
                Mask("S02-留声机", "mask_09_留声机.png", false, new Vector2(-0.72f, 0.63f), new Vector2(0.26f, 0.26f), -18f),
                Mask("S02-水晶吊灯", "mask_10_吊灯_水晶.png", false, new Vector2(-1.15f, 0.67f), new Vector2(0.28f, 0.28f), 0f),
                Mask("S02-铜艺吊灯", "mask_11_吊灯_铜艺.png", false, new Vector2(-1.04f, 0.40f), new Vector2(0.22f, 0.22f), 10f),
                Cutout("S02-红花台灯", "alpha_03_红花台灯.png", new Vector2(-1.39f, 0.34f), new Vector2(0.24f, 0.32f), 4f),
                Mask("S02-瓷茶杯", "mask_08_瓷茶杯.png", false, new Vector2(-0.73f, 0.30f), new Vector2(0.18f, 0.18f), -12f)));

            // S03 青年读书沙龙：三摞书并排，垂幔在上，台灯与楼梯扶手收在下方。
            profile.Scenes.Add(Scene(
                "S03", "青年读书沙龙",
                Mask("S03-书堆A", "mask_01_书堆A.png", false, new Vector2(-1.40f, 0.48f), new Vector2(0.26f, 0.26f), -18f),
                Mask("S03-书堆B", "mask_02_书堆B.png", false, new Vector2(-1.13f, 0.48f), new Vector2(0.24f, 0.24f), 8f),
                Mask("S03-书堆C", "mask_03_书堆C.png", false, new Vector2(-0.85f, 0.48f), new Vector2(0.25f, 0.25f), 16f),
                Mask("S03-线稿垂幔", "mask_12_帷幕_线稿垂幔.png", false, new Vector2(-1.05f, 0.75f), new Vector2(0.90f, 0.18f), 0f, 0.60f),
                Mask("S03-楼梯扶手", "mask_07_楼梯扶手.png", false, new Vector2(-0.73f, 0.30f), new Vector2(0.26f, 0.26f), 0f),
                Cutout("S03-金花布罩台灯", "alpha_05_金花布罩台灯.png", new Vector2(-1.34f, 0.30f), new Vector2(0.24f, 0.24f), 0f)));

            // S04 教堂：哥特窗棂缩成左上角主影，玫瑰窗、尖拱窗和两扇彩窗剪影贴在四周。
            profile.Scenes.Add(Scene(
                "S04", "教堂",
                Mask("S04-哥特石框窗", "mask_14_哥特石框窗.png", true, new Vector2(-1.03f, 0.56f), new Vector2(0.86f, 0.48f), 5f, 0.62f),
                Mask("S04-玫瑰彩窗", "mask_15_玫瑰彩窗.png", true, new Vector2(-1.43f, 0.43f), new Vector2(0.26f, 0.26f), -8f, 0.62f),
                Mask("S04-尖拱彩窗", "mask_16_尖拱彩窗.png", true, new Vector2(-0.70f, 0.32f), new Vector2(0.25f, 0.25f), 4f, 0.62f),
                Cutout("S04-玫瑰彩窗剪影", "alpha_01_玫瑰彩窗.png", new Vector2(-0.72f, 0.62f), new Vector2(0.20f, 0.35f), 0f),
                Cutout("S04-尖拱彩窗剪影", "alpha_02_尖拱彩窗.png", new Vector2(-1.37f, 0.33f), new Vector2(0.21f, 0.315f), 0f)));

            ProjectionSceneAssetLibrary.EnsureProfileFolders(profile, true);
            EditorUtility.SetDirty(profile);
            return profile;
        }

        private static SceneProjectionProfile.SceneConfig Scene(
            string sceneId,
            string displayName,
            params SceneProjectionProfile.Layer[] layers)
        {
            var config = new SceneProjectionProfile.SceneConfig
            {
                SceneId = sceneId,
                DisplayName = displayName,
                LightPosition = new Vector3(-2.6f, 3f, 2.2f),
                LightTarget = new Vector3(0f, 0f, 0.05f),
                Layers = new List<SceneProjectionProfile.Layer>(layers)
            };
            return config;
        }

        private static SceneProjectionProfile.Layer Mask(
            string label,
            string fileName,
            bool whiteIsOpaque,
            Vector2 shadowPosition,
            Vector2 shadowSize,
            float rotation,
            float legacyHeight = 0.56f)
        {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(MaskFolder + fileName);
            if (texture == null)
            {
                Debug.LogWarning("[场景投影] 找不到遮罩：" + MaskFolder + fileName);
            }

            return BoardFromShadow(new SceneProjectionProfile.Layer
            {
                Label = label,
                Mask = texture,
                UseAlpha = false,
                WhiteIsOpaque = whiteIsOpaque,
                Cutoff = 0.5f
            }, shadowPosition, shadowSize, rotation);
        }

        private static SceneProjectionProfile.Layer Cutout(
            string label,
            string fileName,
            Vector2 shadowPosition,
            Vector2 shadowSize,
            float rotation,
            float legacyHeight = 0.56f)
        {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(AlphaFolder + fileName);
            if (texture == null)
            {
                Debug.LogWarning("[场景投影] 找不到透明抠图：" + AlphaFolder + fileName);
            }

            return BoardFromShadow(new SceneProjectionProfile.Layer
            {
                Label = label,
                Mask = texture,
                UseAlpha = true,
                WhiteIsOpaque = true,
                Cutoff = 0.5f
            }, shadowPosition, shadowSize, rotation);
        }

        /// <summary>
        /// 按默认光位把“影子落点/大小”反推成竖直剪影板的中心、宽高与朝向。
        /// 设光位 L、板中心高度 yB、影子中心 S：板中心 B = L + (1 - yB/L.y) * (S - L)，
        /// 板宽 = 影子宽 * (1 - yB/L.y)，板高 = 影子纵深 * (L.y - yB) / 水平距离(L, S)。
        /// </summary>
        private static SceneProjectionProfile.Layer BoardFromShadow(
            SceneProjectionProfile.Layer layer,
            Vector2 shadowPosition,
            Vector2 shadowSize,
            float rotation)
        {
            Vector3 light = new Vector3(-2.6f, 3f, 2.2f);
            float boardHeight = SceneProjectionProfile.DefaultBoardHeight;
            Vector3 shadowCenter = new Vector3(shadowPosition.x, 0f, shadowPosition.y);
            float t = 1f - boardHeight / light.y;
            float horizontalDistance = Vector2.Distance(
                new Vector2(light.x, light.z),
                new Vector2(shadowCenter.x, shadowCenter.z));

            layer.BoardPosition = light + (shadowCenter - light) * t;
            layer.BoardSize = new Vector2(
                Mathf.Max(0.02f, shadowSize.x * t),
                Mathf.Max(0.02f, shadowSize.y * (light.y - boardHeight) / Mathf.Max(0.01f, horizontalDistance)));
            layer.YawOffsetDegrees = rotation;
            return layer;
        }

        private const string ProjectionLightName = "Projection Light";

        private static Light EnsureProjectionLight()
        {
            GameObject lightObject = GameObject.Find(ProjectionLightName);
            if (lightObject == null)
            {
                lightObject = new GameObject(ProjectionLightName);
            }

            Light light = lightObject.GetComponent<Light>();
            if (light == null)
            {
                light = lightObject.AddComponent<Light>();
            }

            light.type = LightType.Spot;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.9f;
            light.range = 9f;
            light.spotAngle = 60f;
            light.innerSpotAngle = 36f;
            light.color = new Color(1f, 0.93f, 0.82f, 1f);
            light.intensity = 2f;
            return light;
        }

        private static LightType ToUnityLightType(SceneProjectionProfile.ProjectionLightKind kind)
        {
            switch (kind)
            {
                case SceneProjectionProfile.ProjectionLightKind.Point:
                    return LightType.Point;
                case SceneProjectionProfile.ProjectionLightKind.Directional:
                    return LightType.Directional;
                default:
                    return LightType.Spot;
            }
        }

        private static void ApplyLightPreview(Light light, SceneProjectionProfile.SceneConfig config)
        {
            light.type = ToUnityLightType(config.LightKind);
            light.shadows = LightShadows.Soft;
            light.color = config.LightColor;
            light.intensity = Mathf.Max(0f, config.LightIntensity);
            light.range = Mathf.Max(1f, config.LightRange);
            light.spotAngle = Mathf.Clamp(config.SpotAngle, 5f, 179f);
            light.innerSpotAngle = Mathf.Clamp(config.InnerSpotAngle, 1f, light.spotAngle - 1f);
            light.shadowStrength = Mathf.Clamp01(config.ShadowStrength);

            Vector3 direction = config.LightTarget - config.LightPosition;
            if (direction.sqrMagnitude < 0.000001f)
            {
                return;
            }

            light.transform.position = config.LightPosition;
            light.transform.rotation = Mathf.Abs(direction.normalized.y) > 0.9995f
                ? Quaternion.LookRotation(direction.normalized, Vector3.forward)
                : Quaternion.LookRotation(direction.normalized, Vector3.up);
        }

        private static void InstallDirector(string scenePath, SceneProjectionProfile profile)
        {
            if (!File.Exists(scenePath))
            {
                Debug.LogError("[场景投影] 找不到场景：" + scenePath);
                return;
            }

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            List<SceneProjectionDirector> existing = FindDirectors(scene);
            SceneProjectionDirector director = existing.Count > 0 ? existing[0] : null;

            for (int i = 1; i < existing.Count; i++)
            {
                if (existing[i] != null)
                {
                    Undo.DestroyObjectImmediate(existing[i].gameObject);
                }
            }

            if (director == null)
            {
                var go = new GameObject("Scene Projection");
                director = go.AddComponent<SceneProjectionDirector>();
                Undo.RegisterCreatedObjectUndo(go, "Install Scene Projection Director");
            }

            Light keyLight = GameObject.Find("KeyLight") != null
                ? GameObject.Find("KeyLight").GetComponent<Light>()
                : Object.FindAnyObjectByType<Light>(FindObjectsInactive.Include);
            Light projectionLight = EnsureProjectionLight();
            TableEnvironment environment =
                Object.FindAnyObjectByType<TableEnvironment>(FindObjectsInactive.Include);
            SyncSceneDisplayNames(environment);

            if (keyLight != null)
            {
                // KeyLight 恢复为最初的桌面主光；投影交给自己那一盏 Projection Light。
                keyLight.transform.position = new Vector3(0f, 1.6f, -0.1f);
                keyLight.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                keyLight.range = 4f;
                keyLight.spotAngle = 120f;
                keyLight.innerSpotAngle = 40f;
                keyLight.cullingMask &= ~(1 << 2);
            }

            SceneProjectionProfile.SceneConfig preview = null;
            if (profile.Scenes != null && profile.Scenes.Count > 0)
            {
                preview = profile.FindScene("S00") ?? profile.Scenes[0];
            }

            // 编辑模式打开 Main 时也能看到 S00 的摆位效果；运行时 Director 会按地点重新摆灯。
            if (projectionLight != null && preview != null)
            {
                ApplyLightPreview(projectionLight, preview);
            }

            if (projectionLight != null)
            {
                projectionLight.cullingMask |= 1 << 2;
            }

            var serialized = new SerializedObject(director);
            serialized.FindProperty("profile").objectReferenceValue = profile;
            serialized.FindProperty("projectionLight").objectReferenceValue = projectionLight;
            serialized.FindProperty("environment").objectReferenceValue = environment;
            serialized.FindProperty("forcedSceneId").stringValue = "";
            serialized.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(director);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[场景投影] 已安装到 {scenePath}（KeyLight={(keyLight != null)}, ProjectionLight={(projectionLight != null)}, TableEnvironment={(environment != null)}）。");
        }

        private static List<SceneProjectionDirector> FindDirectors(Scene scene)
        {
            var found = new List<SceneProjectionDirector>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                found.AddRange(root.GetComponentsInChildren<SceneProjectionDirector>(true));
            }

            return found;
        }

        /// <summary>把只属于 3D 桌面场景的组件从纯 UI 试炼场景里清掉。</summary>
        private static void RemoveDirectors(string scenePath)
        {
            if (!File.Exists(scenePath))
            {
                return;
            }

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            List<SceneProjectionDirector> existing = FindDirectors(scene);
            if (existing.Count == 0)
            {
                return;
            }

            for (int i = 0; i < existing.Count; i++)
            {
                if (existing[i] != null)
                {
                    Undo.DestroyObjectImmediate(existing[i].gameObject);
                }
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[场景投影] 已清理 {scenePath} 中无灯光/无桌面的 Director（该场景仅测试 UI）。");
        }

        private static void SyncSceneDisplayNames(TableEnvironment environment)
        {
            if (environment == null)
            {
                return;
            }

            var serialized = new SerializedObject(environment);
            SerializedProperty places = serialized.FindProperty("places");
            if (places == null || !places.isArray)
            {
                return;
            }

            bool changed = false;
            for (int i = 0; i < places.arraySize; i++)
            {
                SerializedProperty entry = places.GetArrayElementAtIndex(i);
                SerializedProperty id = entry.FindPropertyRelative("SceneId");
                SerializedProperty name = entry.FindPropertyRelative("DisplayName");
                if (id == null || name == null)
                {
                    continue;
                }

                if (SceneDisplayNames.TryGetValue(id.stringValue, out string label) && name.stringValue != label)
                {
                    name.stringValue = label;
                    changed = true;
                }
            }

            if (changed)
            {
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(environment);
                Debug.Log("[场景投影] 已按地点卡名称同步 TableEnvironment 的 DisplayName。");
            }
        }

        private static void PopulateBackgroundsAndSceneData()
        {
            ArtCatalog catalog = AssetDatabase.LoadAssetAtPath<ArtCatalog>(CatalogPath);
            if (catalog == null)
            {
                Debug.LogWarning("[背景] 找不到 ArtCatalog：" + CatalogPath);
            }
            else
            {
                var keys = new HashSet<string>(BackgroundKeys);
                catalog.Backgrounds.RemoveAll(entry => entry != null && keys.Contains(entry.Key));

                AddBackground(catalog, "scene/S02", BackgroundFolder + "维多利亚卡巴莱后台化妆间空景·纯黑白钢笔漫画风.png");
                AddBackground(catalog, "scene/S03", BackgroundFolder + "维多利亚上流社会私人客厅夜景·黑白钢笔漫画风.png");
                AddBackground(catalog, "scene/S04", BackgroundFolder + "哥特教堂夜景背景·粗糙虚焦版.png");

                AddBackground(catalog, "信封", "Assets/Art/Cards/信.png");
                AddBackground(catalog, "打开的信件", "Assets/Art/Cards/打开的信.png");
                AddBackground(catalog, "染血的衣服", "Assets/Art/Photos/Photo_I13_染血的衣服_450x480.png");
                AddBackground(catalog, "祭坛彩绘", "Assets/Art/Photos/Photo_I11_祭坛彩绘_450x480.png");
                AddBackground(catalog, "两张尸体照片", "Assets/Art/Photos/Photo_两张尸体照片_组合.png");

                EditorUtility.SetDirty(catalog);
            }

            UpdateSceneData("S02", "scene/S02");
            UpdateSceneData("S03", "scene/S03");
            UpdateSceneData("S04", "scene/S04");
            AssetDatabase.ImportAsset(SceneDataPath);
        }

        private static void AddBackground(ArtCatalog catalog, string key, string path)
        {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null)
            {
                Debug.LogWarning($"[背景] {key} 的贴图不存在：{path}");
                return;
            }

            catalog.Backgrounds.Add(new ArtCatalog.KeyedArt { Key = key, Texture = texture });
        }

        private static void UpdateSceneData(string sceneId, string backgroundKey)
        {
            if (!File.Exists(SceneDataPath))
            {
                Debug.LogWarning("[背景] 找不到场景数据：" + SceneDataPath);
                return;
            }

            string json = File.ReadAllText(SceneDataPath);
            string pattern = "(\"Id\"\\s*:\\s*\"" + Regex.Escape(sceneId)
                             + "\"\\s*,\\s*\"BackgroundArtKey\"\\s*:\\s*\")([^\"]*)(\")";
            string updated = Regex.Replace(json, pattern, match => match.Groups[1].Value + backgroundKey + match.Groups[3].Value);
            if (updated != json)
            {
                File.WriteAllText(SceneDataPath, updated, new UTF8Encoding(false));
                Debug.Log($"[背景] {sceneId} 的 BackgroundArtKey 设为 {backgroundKey}");
            }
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
    }
}
