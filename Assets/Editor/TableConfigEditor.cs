using CoolingGame.Runtime.Presentation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// TableConfig 的 Inspector：在默认面板底下加「保存当前光晕设置」和「重置闪烁曲线」按钮。
/// Play 里调好参数后点保存，参数就会写进 Assets/Data/TutorGlowProfile.asset，
/// 下次 Play 时 TableConfig 自动加载。
/// </summary>
[CustomEditor(typeof(TableConfig))]
public sealed class TableConfigEditor : Editor
{
    private const string PresetPath = "Assets/Data/TutorGlowProfile.asset";

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        var config = (TableConfig)target;

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("教学光晕预设", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "进 Play 后在「开局教学高亮」里调参数（会实时生效）。\n" +
            "「闪烁模式」选「自定义曲线」后，BlinkCurve 的横轴是一次闪烁的相位 0→1，纵轴 0=AlphaMin、1=AlphaMax。\n" +
            "调好后点下面的按钮保存到 " + PresetPath + "，下次进 Play 自动加载。",
            MessageType.Info);

        if (GUILayout.Button("保存当前光晕设置", GUILayout.Height(28f)))
        {
            SavePreset();
        }

        if (GUILayout.Button("重置闪烁曲线为正弦"))
        {
            config.ResetBlinkCurve();
            EditorUtility.SetDirty(config);
        }
    }

    private void SavePreset()
    {
        var config = (TableConfig)target;
        TutorGlowProfile profile = LoadOrCreateProfile();

        profile.Settings = config.TutorGlow;
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();

        // 场景里的引用也挂上，退出 Play 后场景保存一次就不用再靠自动查找
        config.AssignTutorGlowProfile(profile);
        EditorUtility.SetDirty(config);

        if (!Application.isPlaying)
        {
            EditorSceneManager.MarkSceneDirty(config.gameObject.scene);
        }

        Debug.Log("[教学光晕] 已保存当前参数到 " + PresetPath);
    }

    private static TutorGlowProfile LoadOrCreateProfile()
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
