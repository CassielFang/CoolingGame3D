using CoolingGame.Runtime.Presentation;
using UnityEditor;
using UnityEngine;

namespace FocusTest.EditorTools
{
    /// <summary>
    /// 没进 Play 时也能在 Scene 视图里看到报纸 / 笔记本的滑入轨迹。
    /// 运行期的 TablePropIntro 在 Play 时才存在，编辑模式下靠这里接管；
    /// 开关是 TableConfig 的「显示滑入轨迹（Prop Intro Show Path）」。
    /// </summary>
    internal static class TablePropIntroGizmoDrawer
    {
        private static TableConfig _config;

        [DrawGizmo(GizmoType.Selected | GizmoType.NonSelected)]
        private static void DrawTableProp(TableProp prop, GizmoType gizmoType)
        {
            if (prop == null || Application.isPlaying)
            {
                return;
            }

            if (_config == null)
            {
                _config = Object.FindFirstObjectByType<TableConfig>(FindObjectsInactive.Include);
            }

            if (_config == null || !_config.PropIntroShowPath)
            {
                return;
            }

            TablePropIntro.DrawIntroPath(_config, prop, prop.transform.position);
        }
    }
}
