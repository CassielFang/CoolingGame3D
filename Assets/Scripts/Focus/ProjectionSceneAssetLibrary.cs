using System;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace FocusTest
{
    /// <summary>
    /// 每个地点一个独立的投影资产目录：该地点用到的剪影遮罩会复制到自己的目录里，
    /// Project 视图可以直接看到、替换；摆位工作室切到该地点时也只会引用这个目录里的副本。
    /// </summary>
    public static class ProjectionSceneAssetLibrary
    {
        public const string ScenesRoot = "Assets/Art/Environment/Shadow/Projection/Scenes";

        public static string ResolveFolder(SceneProjectionProfile.SceneConfig scene)
        {
            if (scene == null)
            {
                return ScenesRoot;
            }

            if (!string.IsNullOrEmpty(scene.AssetFolder))
            {
                return scene.AssetFolder.Replace('\\', '/').TrimEnd('/');
            }

            string sceneId = SanitizeFileName(string.IsNullOrEmpty(scene.SceneId) ? "Scene" : scene.SceneId);
            string displayName = SanitizeFileName(string.IsNullOrEmpty(scene.DisplayName) ? scene.SceneId : scene.DisplayName);
            return ScenesRoot + "/" + sceneId + "_" + displayName;
        }

        public static string SanitizeFileName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "Scene";
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder builder = new StringBuilder(value.Length);
            foreach (char character in value.Trim())
            {
                bool bad = character == '/' || character == '\\' || char.IsWhiteSpace(character) ||
                           Array.IndexOf(invalid, character) >= 0;
                builder.Append(bad ? '_' : character);
            }

            string result = builder.ToString().Trim('_', '.');
            return string.IsNullOrEmpty(result) ? "Scene" : result;
        }

#if UNITY_EDITOR
        /// <summary>确保该地点目录存在；copyMasks=true 时把该地点当前引用的遮罩复制进目录。</summary>
        public static string EnsureSceneAssets(SceneProjectionProfile profile,
            SceneProjectionProfile.SceneConfig scene, bool copyMasks = true)
        {
            if (scene == null)
            {
                return null;
            }

            string folder = ResolveFolder(scene);
            EnsureFolderPath(folder);

            bool changed = false;
            if (scene.AssetFolder != folder)
            {
                scene.AssetFolder = folder;
                changed = true;
            }

            if (copyMasks && scene.Layers != null)
            {
                foreach (SceneProjectionProfile.Layer layer in scene.Layers)
                {
                    if (layer == null || layer.Mask == null)
                    {
                        continue;
                    }

                    Texture2D copy = CopyMaskToFolder(folder, layer.Mask);
                    if (copy != null && copy != layer.Mask)
                    {
                        layer.Mask = copy;
                        changed = true;
                    }
                }
            }

            if (changed && profile != null)
            {
                EditorUtility.SetDirty(profile);
            }

            return folder;
        }

        /// <summary>为整个配置的每个地点补齐资产目录，并保存。</summary>
        public static void EnsureProfileFolders(SceneProjectionProfile profile, bool copyMasks = true)
        {
            if (profile == null || profile.Scenes == null)
            {
                return;
            }

            foreach (SceneProjectionProfile.SceneConfig scene in profile.Scenes)
            {
                if (scene != null)
                {
                    EnsureSceneAssets(profile, scene, copyMasks);
                }
            }

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
        }

        /// <summary>把一张遮罩复制到当前地点的资产目录，返回目录里的副本。</summary>
        public static Texture2D CopyMaskIntoScene(SceneProjectionProfile profile,
            SceneProjectionProfile.SceneConfig scene, Texture2D mask)
        {
            if (scene == null || mask == null)
            {
                return mask;
            }

            string folder = EnsureSceneAssets(profile, scene, false);
            return CopyMaskToFolder(folder, mask);
        }

        /// <summary>在 Project 视图里显示该地点目录，并实际打开目录内容。</summary>
        public static void RevealFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder))
            {
                return;
            }

            AssetDatabase.SaveAssets();
            UnityEngine.Object folderAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(folder);
            EditorUtility.FocusProjectWindow();
            if (folderAsset == null)
            {
                return;
            }

            Selection.activeObject = folderAsset;
            EditorGUIUtility.PingObject(folderAsset);
            TryOpenFolderContents(folderAsset);
        }

        private static Texture2D CopyMaskToFolder(string folder, Texture2D mask)
        {
            if (mask == null)
            {
                return null;
            }

            string source = AssetDatabase.GetAssetPath(mask);
            if (string.IsNullOrEmpty(source) || !source.StartsWith("Assets/", StringComparison.Ordinal))
            {
                return mask;
            }

            folder = folder.Replace('\\', '/').TrimEnd('/');
            string sourceFolder = Path.GetDirectoryName(source);
            if (!string.IsNullOrEmpty(sourceFolder))
            {
                sourceFolder = sourceFolder.Replace('\\', '/').TrimEnd('/');
                if (sourceFolder == folder || sourceFolder.StartsWith(folder + "/", StringComparison.Ordinal))
                {
                    return mask;
                }
            }

            string baseName = Path.GetFileNameWithoutExtension(source);
            if (string.IsNullOrEmpty(baseName))
            {
                baseName = "Mask";
            }

            baseName = SanitizeFileName(baseName);
            string extension = Path.GetExtension(source);
            if (string.IsNullOrEmpty(extension))
            {
                extension = ".png";
            }

            string destination = folder + "/" + baseName + extension;
            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(destination) == null)
            {
                if (AssetDatabase.CopyAsset(source, destination))
                {
                    return AssetDatabase.LoadAssetAtPath<Texture2D>(destination) ?? mask;
                }

                return mask;
            }

            if (SameFileContent(source, destination))
            {
                return AssetDatabase.LoadAssetAtPath<Texture2D>(destination) ?? mask;
            }

            // 同一目录已有同名但内容不同的贴图：用源资源 GUID 区分，避免串图。
            string sourceGuid = AssetDatabase.AssetPathToGUID(source);
            string suffix = string.IsNullOrEmpty(sourceGuid)
                ? "copy"
                : sourceGuid.Substring(0, Math.Min(8, sourceGuid.Length));
            destination = folder + "/" + baseName + "_" + suffix + extension;
            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(destination) == null)
            {
                if (AssetDatabase.CopyAsset(source, destination))
                {
                    return AssetDatabase.LoadAssetAtPath<Texture2D>(destination) ?? mask;
                }

                return mask;
            }

            if (SameFileContent(source, destination))
            {
                return AssetDatabase.LoadAssetAtPath<Texture2D>(destination) ?? mask;
            }

            return mask;
        }

        private static bool SameFileContent(string pathA, string pathB)
        {
            try
            {
                byte[] a = File.ReadAllBytes(pathA);
                byte[] b = File.ReadAllBytes(pathB);
                if (a.Length != b.Length)
                {
                    return false;
                }

                for (int i = 0; i < a.Length; i++)
                {
                    if (a[i] != b[i])
                    {
                        return false;
                    }
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void EnsureFolderPath(string folder)
        {
            folder = folder.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            string[] parts = folder.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }

        private static void TryOpenFolderContents(UnityEngine.Object folderAsset)
        {
            try
            {
                Type browserType = typeof(EditorWindow).Assembly.GetType("UnityEditor.ProjectBrowser");
                if (browserType == null)
                {
                    return;
                }

                EditorWindow browser = EditorWindow.GetWindow(browserType);
                if (browser == null)
                {
                    return;
                }

                foreach (MethodInfo method in browserType.GetMethods(
                             BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (method.Name != "ShowFolderContents")
                    {
                        continue;
                    }

                    ParameterInfo[] parameters = method.GetParameters();
                    if (parameters.Length != 2 || parameters[1].ParameterType != typeof(bool))
                    {
                        continue;
                    }

                    object firstArgument;
                    if (parameters[0].ParameterType == typeof(string))
                    {
                        firstArgument = AssetDatabase.GetAssetPath(folderAsset);
                    }
                    else if (parameters[0].ParameterType.Name == "EntityId")
                    {
                        firstArgument = folderAsset.GetEntityId();
                    }
                    else
                    {
                        continue;
                    }

                    method.Invoke(browser, new[] { firstArgument, (object)true });
                    browser.Focus();
                    return;
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[场景投影] 打开资产目录失败，已在 Project 视图定位：" + exception.Message);
            }
        }
#endif
    }
}
