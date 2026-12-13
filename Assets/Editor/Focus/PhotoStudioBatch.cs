using System;
using UnityEditor;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 命令行驱动拍摄，用来在 Unity 没打开时验证工具链（也给以后的批量出图留入口）。
    ///
    /// Unity.exe -batchmode -quit -projectPath &lt;项目&gt; \
    ///   -executeMethod FocusTest.PhotoStudioBatch.CaptureOne
    /// </summary>
    public static class PhotoStudioBatch
    {
        private const string DefaultPropPath = "Assets/Art/Cards/裁布刀.png";

        public static void CaptureOne()
        {
            try
            {
                PhotoStudioProfile profile = PhotoStudioIO.LoadOrCreateProfile();
                Texture2D prop = AssetDatabase.LoadAssetAtPath<Texture2D>(DefaultPropPath);
                if (prop == null)
                {
                    throw new InvalidOperationException("找不到道具贴图 " + DefaultPropPath);
                }

                Texture2D photo = PhotoStudio.Shoot(profile, prop);
                try
                {
                    string path = PhotoStudioIO.Save(photo, profile.outputFolder, "Photo_" + PhotoStudioIO.SafeName(prop.name));
                    Debug.Log("[照片工坊·batch] OK " + path);
                }
                finally
                {
                    PhotoStudio.Release(photo);
                }

                AssetDatabase.SaveAssets();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            }
        }
    }
}
