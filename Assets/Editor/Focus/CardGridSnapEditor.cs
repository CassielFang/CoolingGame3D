using CoolingGame.Runtime.Presentation;
using UnityEditor;
using UnityEngine;

namespace FocusTest.EditorTools
{
    /// <summary>
    /// CardGridSnap 的 Inspector：显示换算后的卡牌尺寸、格子和行列数，并提供重建/整桌吸附按钮。
    /// </summary>
    [CustomEditor(typeof(CardGridSnap))]
    public sealed class CardGridSnapEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var grid = (CardGridSnap)target;

            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("实时计算结果", EditorStyles.boldLabel);

            if (!Application.isPlaying)
            {
                grid.RebuildGrid();
            }

            if (!grid.IsGridBuilt)
            {
                EditorGUILayout.HelpBox("网格还没有生成。运行场景或点下面的按钮。", MessageType.Info);
            }
            else
            {
                EditorGUILayout.LabelField(
                    "卡牌世界尺寸（含缩放）",
                    $"{grid.CardWidth:0.####} × {grid.CardHeight:0.####}");
                EditorGUILayout.LabelField(
                    "单格尺寸",
                    $"{grid.CellWidth:0.####} × {grid.CellHeight:0.####}");
                EditorGUILayout.LabelField(
                    "网格数量",
                    $"{grid.Columns} 列 × {grid.Rows} 行");
                EditorGUILayout.LabelField(
                    "左上角原点（世界 XZ）",
                    $"{grid.GridOrigin.x:0.###}, {grid.GridOrigin.z:0.###}");
            }

            EditorGUILayout.HelpBox(
                "吸附规则：\n" +
                "· 单格 = 胶片卡背尺寸 × 0.5（长宽各半，面积约 1/4）\n" +
                "· 按卡牌左上角（-X / +Z）对齐格点\n" +
                "· 同一格只能有一张牌；目标格被占时吸到最近的空格\n" +
                "· 只修正松手时的 XZ，Y 叠放仍由 CardInteract 处理",
                MessageType.None);

            EditorGUILayout.Space(4f);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("重建网格", GUILayout.Height(26f)))
                {
                    grid.RebuildGrid();
                    SceneView.RepaintAll();
                }

                using (new EditorGUI.DisabledScope(
                           !Application.isPlaying || CardInteract.Dragged != null))
                {
                    if (GUILayout.Button("把所有牌吸到网格", GUILayout.Height(26f)))
                    {
                        grid.SnapAllCards();
                        SceneView.RepaintAll();
                    }
                }
            }
        }
    }
}
