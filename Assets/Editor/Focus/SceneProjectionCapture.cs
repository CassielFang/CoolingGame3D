using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace FocusTest.EditorTools
{
    /// <summary>
    /// 在编辑模式下把五个地点的桌面投影实际渲染成 PNG，用于美术验收。
    /// 菜单：Tools/Focus/场景投影/渲染五场景预览
    /// 批处理：FocusTest.EditorTools.SceneProjectionCapture.CaptureAll
    ///
    /// 输出：Screenshots/SceneProjection/S00..S04.png，以及 S00..S04_无投影.png 对照。
    /// </summary>
    public static class SceneProjectionCapture
    {
        private const string ScenePath = "Assets/Scenes/Main.unity";
        private const string ProfilePath = "Assets/Data/SceneProjectionProfile.asset";
        private const int Width = 1280;
        private const int Height = 720;
        private const string OutputDir = "Screenshots/SceneProjection";

        private static readonly string[] SceneIds = { "S00", "S01", "S02", "S03", "S04" };

        [MenuItem("Tools/Focus/场景投影/渲染五场景预览", false, 41)]
        public static void CaptureFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            string previousScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
            CaptureAll();
            if (!string.IsNullOrEmpty(previousScene) && previousScene != ScenePath)
            {
                EditorSceneManager.OpenScene(previousScene, OpenSceneMode.Single);
            }
        }

        /// <summary>批处理入口；Main 场景必须已被安装 Director 和 Profile。</summary>
        public static void CaptureAll()
        {
            string outputRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", OutputDir));
            Directory.CreateDirectory(outputRoot);

            SceneProjectionProfile profile = AssetDatabase.LoadAssetAtPath<SceneProjectionProfile>(ProfilePath);
            if (profile == null)
            {
                Debug.LogError("[场景投影] 找不到 Profile：" + ProfilePath + "；请先生成配置。");
                return;
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            SceneProjectionDirector director =
                UnityEngine.Object.FindAnyObjectByType<SceneProjectionDirector>(FindObjectsInactive.Include);
            Camera camera = Camera.main != null
                ? Camera.main
                : UnityEngine.Object.FindAnyObjectByType<Camera>(FindObjectsInactive.Exclude);
            if (director == null || camera == null)
            {
                Debug.LogError($"[场景投影] 场景缺少 Director({director != null}) 或 Camera({camera != null})。");
                return;
            }

            director.Configure(profile, director.KeyLight, director.EnvironmentReference);

            // 预览必须使用与正式切换地点相同的灯光、环境光和桌面贴图，
            // 否则会把“室内暗光”误判成“投影太弱”或反过来。
            var environment = director.EnvironmentReference;
            PrepareEnvironmentForPreview(environment);
            string originalSceneId = environment != null ? environment.CurrentSceneId : "";
            for (int i = 0; i < SceneIds.Length; i++)
            {
                string sceneId = SceneIds[i];
                if (environment != null)
                {
                    environment.ApplyById(sceneId);
                }

                director.SetForcedScene(sceneId);
                Render(camera, Path.Combine(outputRoot, sceneId + ".png"));
                Debug.Log($"[场景投影] 已渲染 {sceneId} 投影版，图层数={profile.FindScene(sceneId)?.Layers.Count ?? 0}，阴影投射体={director.CasterCount}。");

                director.SetForcedScene("__none__");
                Render(camera, Path.Combine(outputRoot, sceneId + "_无投影.png"));
            }

            director.ClearForcedScene();
            if (environment != null)
            {
                environment.ApplyById(originalSceneId);
            }

            // 预览结束后把主光/环境光还给场景的基准配置（TableConfig），避免编辑器里一直停在最后一个地点。
            TableConfig tableConfig = UnityEngine.Object.FindAnyObjectByType<TableConfig>(FindObjectsInactive.Include);
            if (tableConfig != null)
            {
                tableConfig.Apply();
            }

            AssetDatabase.Refresh();
            Debug.Log("[场景投影] 预览输出目录：" + outputRoot);
        }

        /// <summary>
        /// 编辑模式下不会自动执行 MonoBehaviour.Awake，TableEnvironment 的灯光/相机/桌面引用
        /// 以及 _deskMaterial 缓存会一直是空，预览就会错误地使用场景基准光而不是地点光。
        /// 这里仅为预览显式执行一次它的 Awake，保证截图和游戏内切地点后的外观一致。
        /// </summary>
        private static void PrepareEnvironmentForPreview(Behaviour environment)
        {
            if (environment == null)
            {
                return;
            }

            MethodInfo awake = environment.GetType().GetMethod(
                "Awake", BindingFlags.Instance | BindingFlags.NonPublic);
            if (awake == null)
            {
                Debug.LogWarning("[场景投影] TableEnvironment.Awake 不存在，预览可能不会使用地点灯光。");
                return;
            }

            awake.Invoke(environment, null);
        }

        private static void Render(Camera camera, string filePath)
        {
            var descriptor = new RenderTextureDescriptor(Width, Height, RenderTextureFormat.ARGB32, 24)
            {
                sRGB = true,
                msaaSamples = 1,
                useMipMap = false
            };
            RenderTexture destination = RenderTexture.GetTemporary(descriptor);
            destination.Create();

            var request = new RenderPipeline.StandardRequest { destination = destination };
            if (RenderPipeline.SupportsRenderRequest(camera, request))
            {
                RenderPipeline.SubmitRenderRequest(camera, request);
            }
            else
            {
                // 极旧管线兜底（本工程不会走到）。
                RenderTexture previous = camera.targetTexture;
                camera.targetTexture = destination;
                camera.Render();
                camera.targetTexture = previous;
            }

            RenderTexture previousActive = RenderTexture.active;
            RenderTexture.active = destination;
            var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false, false);
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            texture.Apply(false, false);
            RenderTexture.active = previousActive;

            File.WriteAllBytes(filePath, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            RenderTexture.ReleaseTemporary(destination);
        }
    }
}
