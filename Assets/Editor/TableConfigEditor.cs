using CoolingGame.Runtime.Presentation;
using FocusTest.EditorTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// TableConfig 的 Inspector：在默认面板底下加「保存当前光晕设置」和「重置闪烁曲线」按钮。
/// Play 里调好参数后点保存，参数就会写进 Assets/Data/TutorGlowProfile.asset，
/// 下次 Play 时 TableConfig 自动加载。与「游戏设置」窗口共用同一套预设读写逻辑。
/// </summary>
[CustomEditor(typeof(TableConfig))]
public sealed class TableConfigEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        var config = (TableConfig)target;

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("教学光晕预设", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "进 Play 后在「" + TableConfig.TutorGlowTabHeader + "」里调参数（会实时生效），\n" +
            "也可以打开菜单 Tools/策划/游戏设置（Config）在同一个分组里调。\n" +
            "「闪烁模式」选「自定义曲线」后，BlinkCurve 的横轴是一次闪烁的相位 0→1，纵轴 0=AlphaMin、1=AlphaMax。\n" +
            "调好后点下面的按钮保存到 " + TutorGlowPresetUtility.PresetPath + "，下次进 Play 自动加载。",
            MessageType.Info);

        if (GUILayout.Button("保存当前光晕设置", GUILayout.Height(28f)))
        {
            TutorGlowPresetUtility.Save(config);
        }

        if (GUILayout.Button("从预设读取"))
        {
            TutorGlowPresetUtility.LoadInto(config);
        }

        if (GUILayout.Button("重置闪烁曲线为正弦"))
        {
            config.ResetBlinkCurve();
            EditorUtility.SetDirty(config);
            if (!Application.isPlaying)
            {
                EditorSceneManager.MarkSceneDirty(config.gameObject.scene);
            }
        }
    }
}
