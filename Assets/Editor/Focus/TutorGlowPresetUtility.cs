using CoolingGame.Runtime.Presentation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace FocusTest.EditorTools
{
    /// <summary>
    /// 教学光晕预设的读写工具：TableConfig 的 Inspector 按钮和「游戏设置」窗口共用，
    /// 保证两处保存出来的结果一致（都写 Assets/Data/TutorGlowProfile.asset）。
    /// </summary>
    public static class TutorGlowPresetUtility
    {
        public const string PresetPath = "Assets/Data/TutorGlowProfile.asset";

        /// <summary>把当前 config 上的光晕参数写进预设资产，并把资产引用挂回场景 config。</summary>
        public static void Save(TableConfig config)
        {
            if (config == null)
            {
                return;
            }

            TutorGlowProfile profile = LoadOrCreate();
            profile.Settings = config.TutorGlow;
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            config.AssignTutorGlowProfile(profile);
            EditorUtility.SetDirty(config);

            if (!Application.isPlaying)
            {
                EditorSceneManager.MarkSceneDirty(config.gameObject.scene);
            }

            Debug.Log("[教学光晕] 已保存当前参数到 " + PresetPath);
        }

        /// <summary>读预设资产；场景 config 没挂资产时也回退到默认路径。</summary>
        public static TutorGlowProfile Load(TableConfig config)
        {
            if (config != null && config.TutorGlowProfile != null)
            {
                return config.TutorGlowProfile;
            }

            return AssetDatabase.LoadAssetAtPath<TutorGlowProfile>(PresetPath);
        }

        /// <summary>把预设资产里的参数读回 config，并立刻刷新场景里的配置 / Play 中的光晕。</summary>
        public static bool LoadInto(TableConfig config)
        {
            if (config == null)
            {
                return false;
            }

            TutorGlowProfile profile = Load(config);
            if (profile == null)
            {
                return false;
            }

            config.AssignTutorGlowProfile(profile);
            config.Apply();
            EditorUtility.SetDirty(config);

            if (!Application.isPlaying)
            {
                EditorSceneManager.MarkSceneDirty(config.gameObject.scene);
            }

            return true;
        }

        public static TutorGlowProfile LoadOrCreate()
        {
            TutorGlowProfile profile = AssetDatabase.LoadAssetAtPath<TutorGlowProfile>(PresetPath);
            if (profile != null)
            {
                return profile;
            }

            if (!AssetDatabase.IsValidFolder("Assets/Data"))
            {
                AssetDatabase.CreateFolder("Assets", "Data");
            }

            profile = ScriptableObject.CreateInstance<TutorGlowProfile>();
            AssetDatabase.CreateAsset(profile, PresetPath);
            return profile;
        }
    }
}
