using System;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace FocusTest.EditorTools
{
    /// <summary>
    /// Unity 顶端菜单的辅助工具入口。
    /// 优先启动项目里的 Tools/logic-editor；如果团队是通过 Unity 包导入的，
    /// 工具位于 Assets/LogicTool，也会自动找到。
    /// </summary>
    public static class LogicToolLauncher
    {
        private const string MenuPath = "辅助工具/打开配置工具";

        [MenuItem(MenuPath, false, 1)]
        public static void OpenTool()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string toolDir = FindToolDirectory(projectRoot);
            if (toolDir == null)
            {
                EditorUtility.DisplayDialog(
                    "辅助工具",
                    "没有找到逻辑编辑器。\n\n请确认项目根目录下存在 Tools/logic-editor，"
                    + "或已经导入包含 Assets/LogicTool 的辅助工具 Unity 包。",
                    "确定");
                return;
            }

            string launcher = Path.Combine(toolDir, "run-editor.bat");
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = launcher,
                    WorkingDirectory = toolDir,
                    UseShellExecute = true,
                };
                Process.Start(startInfo);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogException(ex);
                EditorUtility.DisplayDialog(
                    "辅助工具",
                    "启动失败：\n" + ex.Message,
                    "确定");
            }
        }

        private static string FindToolDirectory(string projectRoot)
        {
            string[] candidates =
            {
                Path.Combine(projectRoot, "Tools", "logic-editor"),
                Path.Combine(projectRoot, "Assets", "LogicTool"),
            };
            foreach (string candidate in candidates)
            {
                if (File.Exists(Path.Combine(candidate, "run-editor.bat")))
                {
                    return candidate;
                }
            }
            return null;
        }
    }
}
