using System.IO;
using UnityEditor;
using UnityEngine;

namespace FocusTest
{
    /// <summary>照片工坊的编辑器侧存取：创建/读取 Profile、把成片存成 PNG 并设好导入参数。</summary>
    public static class PhotoStudioIO
    {
        public const string ProfileFolder = "Assets/Data";
        public const string ProfilePath = "Assets/Data/PhotoStudioProfile.asset";
        public const string DefaultsPath = "Assets/Data/PhotoStudioDefaults.asset";

        public static PhotoStudioProfile LoadOrCreateProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<PhotoStudioProfile>(ProfilePath);
            if (profile != null)
            {
                return profile;
            }

            EnsureFolder(ProfileFolder);

            profile = ScriptableObject.CreateInstance<PhotoStudioProfile>();
            profile.name = "PhotoStudioProfile";
            profile.filmFrame = AssetDatabase.LoadAssetAtPath<Texture2D>(PhotoStudio.DefaultFramePath);
            profile.groundMaterial = AssetDatabase.LoadAssetAtPath<Material>(PhotoStudio.DefaultGroundMaterialPath);
            profile.windowRect = new Rect(0f, 0f, 0f, 0f);

            AssetDatabase.CreateAsset(profile, ProfilePath);
            AssetDatabase.SaveAssets();
            Debug.Log("[照片工坊] 已创建参数资产 " + ProfilePath);
            return profile;
        }

        /// <summary>读取「原始设定」资产；不存在就按当前默认胶片创建一份。只读，不会被工具改写。</summary>
        public static PhotoStudioDefaults LoadOrCreateDefaults()
        {
            var defaults = AssetDatabase.LoadAssetAtPath<PhotoStudioDefaults>(DefaultsPath);
            if (defaults != null)
            {
                return defaults;
            }

            EnsureFolder(ProfileFolder);

            defaults = ScriptableObject.CreateInstance<PhotoStudioDefaults>();
            defaults.name = "PhotoStudioDefaults";
            defaults.frame = AssetDatabase.LoadAssetAtPath<Texture2D>(PhotoStudio.DefaultFramePath);
            defaults.windowRect = new Rect(0f, 0f, 0f, 0f);

            AssetDatabase.CreateAsset(defaults, DefaultsPath);
            AssetDatabase.SaveAssets();
            Debug.Log("[照片工坊] 已创建原始设定资产 " + DefaultsPath);
            return defaults;
        }

        /// <summary>保存成片，返回资源路径。文件夹会自动创建。</summary>
        public static string Save(Texture2D texture, string folder, string fileName)
        {
            if (texture == null) throw new System.ArgumentNullException(nameof(texture));

            EnsureFolder(folder);

            string path = folder + "/" + fileName + ".png";
            File.WriteAllBytes(path, texture.EncodeToPNG());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.textureShape = TextureImporterShape.Texture2D;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = true;
                importer.isReadable = true;
                importer.mipmapEnabled = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.maxTextureSize = 1024;
                importer.SaveAndReimport();
            }

            return path;
        }

        public static string SafeName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "Photo";
            }

            foreach (char invalid in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(invalid, '_');
            }

            return name.Trim();
        }

        public static void EnsureFolder(string folder)
        {
            folder = folder.Replace('\\', '/').TrimEnd('/');
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder))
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
    }
}
