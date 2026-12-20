using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CoolingGame.Runtime.Presentation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace FocusTest.EditorTools
{
    /// <summary>
    /// 创建独立的投影摆位测试场景。它从 Main 复制桌面镜头、桌面、灯光和环境，
    /// 但不复制玩法 UI、卡牌和 FocusLab 的内容；投影数据使用单独的草稿资产，
    /// 用户在 Play Mode 里摆好后再显式写回游戏的 SceneProjectionProfile。
    /// </summary>
    public static class ProjectionLabSetup
    {
        public const string LabScenePath = "Assets/Scenes/SceneProjectionLab.unity";
        public const string LabProfilePath = "Assets/Data/SceneProjectionLab.asset";
        public const string GameProfilePath = "Assets/Data/SceneProjectionProfile.asset";
        public const string MainScenePath = "Assets/Scenes/Main.unity";

        private static readonly string[] FixtureRootNames =
        {
            "Desk",
            "Main Camera",
            "KeyLight",
            "Projection Light",
            "Directional Light",
            "TableProp Light",
            "Global Volume",
            "Environment"
        };

        [MenuItem("Tools/策划/场景投影/打开投影摆位测试场景", false, 41)]
        public static void OpenLabSceneFromMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("投影摆位场景", "请先退出 Play Mode 再打开投影摆位场景。", "好");
                return;
            }

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            if (!OpenLabSceneInternal(rebuild: false))
                return;

            Selection.activeGameObject = GameObject.Find("Projection Studio");
            Debug.Log("[投影摆位] 已打开 SceneProjectionLab。按 Play 后，拖动剪影板和投影光摆位；草稿不会自动覆盖游戏配置。");
        }

        [MenuItem("Tools/策划/场景投影/重建投影摆位测试场景", false, 42)]
        public static void RebuildLabSceneFromMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("投影摆位场景", "请先退出 Play Mode 再重建投影摆位场景。", "好");
                return;
            }

            if (!EditorUtility.DisplayDialog(
                    "重建投影摆位测试场景",
                    "将重新从 Main 复制桌面和灯光，生成新的测试场景。\n\n" +
                    "已保存的投影摆位草稿 SceneProjectionLab.asset 不会被清空。\n" +
                    "当前测试场景中尚未保存的临时改动会丢失。是否继续？",
                    "重建", "取消"))
                return;

            bool activeIsLab = SceneManager.GetActiveScene().path == LabScenePath;
            if (!activeIsLab && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            if (!OpenLabSceneInternal(rebuild: true))
                return;

            Selection.activeGameObject = GameObject.Find("Projection Studio");
            Debug.Log("[投影摆位] 已重建 SceneProjectionLab，投影草稿保持不变。");
        }

        /// <summary>给管线脚本 / 批处理调用的入口，不弹保存提示。</summary>
        public static void BuildLabSceneFromBatch()
        {
            Scene active = SceneManager.GetActiveScene();
            if (active.IsValid() && active.isDirty)
            {
                // OpenScene(Single) 遇到未保存场景会弹出 Windows 保存对话框，
                // 在无界面的批处理里会把整个 Editor 卡住。这里直接拒绝，由用户先处理场景。
                Debug.LogError("[投影摆位] 当前场景有未保存改动，已取消自动构建。请先保存当前场景，再使用菜单重建。");
                return;
            }

            EnsureLabProfile();
            BuildLabScene();
        }

        /// <summary>给管线脚本 / 批处理调用的入口，只打开已存在的测试场景并修复引用。</summary>
        public static void OpenLabSceneFromBatch()
        {
            OpenLabSceneInternal(rebuild: false);
        }

        private static bool OpenLabSceneInternal(bool rebuild)
        {
            SceneProjectionProfile draft = EnsureLabProfile();
            if (draft == null)
                return false;

            bool hasScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(LabScenePath) != null;
            if (!hasScene || rebuild)
            {
                BuildLabScene();
                return AssetDatabase.LoadAssetAtPath<SceneAsset>(LabScenePath) != null;
            }

            Scene labScene = EditorSceneManager.OpenScene(LabScenePath, OpenSceneMode.Single);
            if (!labScene.IsValid())
            {
                Debug.LogError("[投影摆位] 无法打开 " + LabScenePath + "。");
                return false;
            }

            return WireLabScene(labScene, draft);
        }

        private static SceneProjectionProfile EnsureLabProfile()
        {
            SceneProjectionProfile game =
                AssetDatabase.LoadAssetAtPath<SceneProjectionProfile>(GameProfilePath);
            if (game == null)
            {
                Debug.LogError("[投影摆位] 找不到游戏投影配置：" + GameProfilePath);
                return null;
            }

            if (game.LayoutVersion < SceneProjectionProfile.CurrentLayoutVersion)
            {
                Debug.LogError("[投影摆位] 游戏投影配置还是桌面阴影旧版，请先执行 Tools/策划/场景投影/生成配置并安装到场景。");
                return null;
            }

            SceneProjectionProfile draft =
                AssetDatabase.LoadAssetAtPath<SceneProjectionProfile>(LabProfilePath);
            bool created = draft == null;
            bool upgraded = draft != null && draft.LayoutVersion < SceneProjectionProfile.CurrentLayoutVersion;
            if (created)
            {
                draft = ScriptableObject.CreateInstance<SceneProjectionProfile>();
                AssetDatabase.CreateAsset(draft, LabProfilePath);
            }

            if (created || upgraded || draft.CutoutMaterial == null)
            {
                EditorUtility.CopySerialized(game, draft);
                draft.name = "SceneProjectionLab";

                EditorUtility.SetDirty(draft);
                AssetDatabase.SaveAssets();
                // 重新从磁盘取一次：CopySerialized/刷新之后继续引用旧的内存对象，
                // 在保存场景时可能被序列化成空引用。以 AssetDatabase 实际加载的资产为准。
                SceneProjectionProfile persisted =
                    AssetDatabase.LoadAssetAtPath<SceneProjectionProfile>(LabProfilePath);
                Debug.Log(created
                    ? "[投影摆位] 已建立独立投影草稿：" + LabProfilePath + "（从游戏配置复制，后续摆位只改草稿）"
                    : "[投影摆位] 草稿布局过旧，已从游戏配置重建：" + LabProfilePath);
                return persisted != null ? persisted : draft;
            }

            return draft;
        }

        private static void BuildLabScene()
        {
            SceneProjectionProfile draft = EnsureLabProfile();
            if (draft == null)
                return;

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(MainScenePath) == null)
            {
                Debug.LogError("[投影摆位] 找不到主场景：" + MainScenePath);
                return;
            }

            try
            {
                EditorUtility.DisplayProgressBar("投影摆位", "读取 Main 的桌面与灯光…", 0.2f);

                Scene mainScene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);
                var sources = new List<GameObject>();
                foreach (string rootName in FixtureRootNames)
                {
                    GameObject source = FindRoot(mainScene, rootName);
                    if (source == null)
                        Debug.LogWarning("[投影摆位] Main 中缺少可复制节点：" + rootName);
                    else
                        sources.Add(source);
                }

                if (FindRoot(mainScene, "KeyLight") == null ||
                    FindRoot(mainScene, "Projection Light") == null ||
                    FindRoot(mainScene, "Main Camera") == null)
                {
                    Debug.LogError("[投影摆位] Main 缺少 KeyLight、Projection Light 或 Main Camera，无法构建测试场景。");
                    return;
                }

                Scene labScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);

                foreach (GameObject source in sources)
                {
                    GameObject clone = UnityEngine.Object.Instantiate(source);
                    clone.name = source.name;
                    clone.transform.SetParent(null, true);
                    SceneManager.MoveGameObjectToScene(clone, labScene);
                }

                EditorSceneManager.CloseScene(mainScene, true);
                SceneManager.SetActiveScene(labScene);

                RenderSettings.skybox = null;
                RenderSettings.fog = false;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.26f, 0.26f, 0.27f, 1f);

                if (!WireLabScene(labScene, draft))
                    return;

                EditorSceneManager.SaveScene(labScene, LabScenePath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("[投影摆位] 已构建 " + LabScenePath + "。");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private static bool WireLabScene(Scene labScene, SceneProjectionProfile draft)
        {
            // 始终优先使用磁盘上的资产。传入的内存对象在 CreateAsset/Refresh 后可能已经失效，
            // 直接写进场景会变成 fileID: 0。
            draft = AssetDatabase.LoadAssetAtPath<SceneProjectionProfile>(LabProfilePath) ?? draft;
            SceneProjectionProfile game =
                AssetDatabase.LoadAssetAtPath<SceneProjectionProfile>(GameProfilePath);
            if (game == null)
            {
                Debug.LogError("[投影摆位] 找不到游戏投影配置：" + GameProfilePath);
                return false;
            }

            GameObject keyLightRoot = FindRoot(labScene, "KeyLight");
            Light keyLight = keyLightRoot != null ? keyLightRoot.GetComponent<Light>() : null;
            GameObject projectionLightRoot = FindRoot(labScene, "Projection Light");
            Light projectionLight = projectionLightRoot != null ? projectionLightRoot.GetComponent<Light>() : null;

            Camera tableCamera = null;
            GameObject cameraRoot = FindRoot(labScene, "Main Camera");
            if (cameraRoot != null)
                tableCamera = cameraRoot.GetComponent<Camera>();
            if (tableCamera == null)
                tableCamera = FindInScene<Camera>(labScene);

            TableEnvironment environment = FindInScene<TableEnvironment>(labScene);

            if (keyLight == null || projectionLight == null || tableCamera == null || environment == null)
            {
                Debug.LogError("[投影摆位] 测试场景缺少必要引用：" +
                               (keyLight == null ? " KeyLight" : "") +
                               (projectionLight == null ? " Projection Light" : "") +
                               (tableCamera == null ? " Main Camera" : "") +
                               (environment == null ? " TableEnvironment" : ""));
                return false;
            }

            if (draft.CutoutMaterial == null)
            {
                draft.CutoutMaterial = game.CutoutMaterial;
                EditorUtility.SetDirty(draft);
            }

            bool changed = false;

            // 调试镜头要能看到整张桌面之外的剪影板和投影光，所以视角比游戏镜头大；
            // 游戏镜头组件保留在场景里但禁用，工具用它计算并画出真正的游戏画面范围。
            Camera debugCamera = EnsureLabDebugCamera(labScene, tableCamera, ref changed);
            if (tableCamera.enabled)
            {
                tableCamera.enabled = false;
                changed = true;
            }

            SceneProjectionDirector director = FindInScene<SceneProjectionDirector>(labScene);
            if (director == null)
            {
                GameObject directorObject = new GameObject("Scene Projection");
                SceneManager.MoveGameObjectToScene(directorObject, labScene);
                director = directorObject.AddComponent<SceneProjectionDirector>();
                changed = true;
            }

            SerializedObject directorSerialized = new SerializedObject(director);
            changed |= SetObjectReference(directorSerialized, "profile", draft);
            changed |= SetObjectReference(directorSerialized, "projectionLight", projectionLight);
            changed |= SetObjectReference(directorSerialized, "environment", environment);
            SerializedProperty forcedScene = directorSerialized.FindProperty("forcedSceneId");
            if (forcedScene != null && !string.IsNullOrEmpty(forcedScene.stringValue))
            {
                forcedScene.stringValue = "";
                changed = true;
            }
            directorSerialized.ApplyModifiedPropertiesWithoutUndo();

            SceneProjectionLabController tool = FindInScene<SceneProjectionLabController>(labScene);
            if (tool == null)
            {
                GameObject studioObject = new GameObject("Projection Studio");
                SceneManager.MoveGameObjectToScene(studioObject, labScene);
                tool = studioObject.AddComponent<SceneProjectionLabController>();
                changed = true;
            }

            SerializedObject toolSerialized = new SerializedObject(tool);
            changed |= SetObjectReference(toolSerialized, "profile", draft);
            changed |= SetObjectReference(toolSerialized, "gameProfile", game);
            changed |= SetObjectReference(toolSerialized, "environment", environment);
            changed |= SetObjectReference(toolSerialized, "director", director);
            changed |= SetObjectReference(toolSerialized, "tableCamera", tableCamera);
            changed |= SetObjectReference(toolSerialized, "debugCamera", debugCamera);
            toolSerialized.ApplyModifiedPropertiesWithoutUndo();

            if (changed)
            {
                EditorSceneManager.MarkSceneDirty(labScene);
                EditorSceneManager.SaveScene(labScene);
                AssetDatabase.SaveAssets();
            }

            return true;
        }

        private static Camera EnsureLabDebugCamera(Scene labScene, Camera tableCamera, ref bool changed)
        {
            const string cameraName = "Projection Debug Camera";
            GameObject cameraObject = FindRoot(labScene, cameraName);
            if (cameraObject == null)
            {
                cameraObject = new GameObject(cameraName);
                SceneManager.MoveGameObjectToScene(cameraObject, labScene);
                changed = true;
            }

            Camera camera = cameraObject.GetComponent<Camera>();
            if (camera == null)
            {
                camera = cameraObject.AddComponent<Camera>();
                changed = true;
            }

            // 调试镜头不需要 AudioListener 或 MainCamera 标签，避免和游戏镜头抢 Camera.main。
            AudioListener listener = cameraObject.GetComponent<AudioListener>();
            if (listener != null)
            {
                UnityEngine.Object.DestroyImmediate(listener);
                changed = true;
            }

            if (cameraObject.CompareTag("MainCamera"))
            {
                cameraObject.tag = "Untagged";
                changed = true;
            }

            if (cameraObject.transform.position != new Vector3(0f, 5f, 0.35f) ||
                Quaternion.Angle(cameraObject.transform.rotation, Quaternion.Euler(90f, 0f, 0f)) > 0.01f)
            {
                cameraObject.transform.position = new Vector3(0f, 5f, 0.35f);
                cameraObject.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                changed = true;
            }

            if (!camera.orthographic || Mathf.Abs(camera.orthographicSize - 2f) > 0.001f ||
                camera.clearFlags != CameraClearFlags.SolidColor ||
                camera.backgroundColor != new Color(0.02f, 0.028f, 0.045f, 1f) ||
                camera.nearClipPlane != 0.1f || camera.farClipPlane != 50f ||
                camera.cullingMask != tableCamera.cullingMask)
            {
                camera.orthographic = true;
                camera.orthographicSize = 2f;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 50f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.02f, 0.028f, 0.045f, 1f);
                camera.cullingMask = tableCamera.cullingMask;
                camera.targetTexture = null;
                camera.allowMSAA = true;
                camera.useOcclusionCulling = false;
                changed = true;
            }

            if (!camera.enabled)
            {
                camera.enabled = true;
                changed = true;
            }

            return camera;
        }

        private static bool SetObjectReference(SerializedObject serialized, string propertyName,
            UnityEngine.Object value)
        {
            SerializedProperty property = serialized.FindProperty(propertyName);
            if (property == null)
            {
                Debug.LogError("[投影摆位] 无法写入字段 " + serialized.targetObject.GetType().Name +
                               "." + propertyName);
                return false;
            }

            if (property.objectReferenceValue == value)
                return false;

            property.objectReferenceValue = value;
            return true;
        }

        private static GameObject FindRoot(Scene scene, string rootName)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                return null;

            return scene.GetRootGameObjects()
                .FirstOrDefault(root => root != null && root.name == rootName);
        }

        private static T FindInScene<T>(Scene scene) where T : Component
        {
            if (!scene.IsValid() || !scene.isLoaded)
                return null;

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T found = root.GetComponentInChildren<T>(true);
                if (found != null)
                    return found;
            }

            return null;
        }
    }
}
