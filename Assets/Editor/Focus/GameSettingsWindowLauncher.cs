using System;
using UnityEditor;
using UnityEngine;

namespace FocusTest.EditorTools
{
    /// <summary>
    /// 游戏设置的入口：四个模块各自是一个 EditorWindow，
    /// 打开时尽量并排停靠成同一组窗口选项卡；每个窗口内部保留第二排子选项卡。
    /// </summary>
    public static class GameSettingsWindowLauncher
    {
        [MenuItem("Tools/策划/游戏设置（Config）")]
        private static void OpenAll()
        {
            GameSettingsLightingWindow lighting = OpenDocked<GameSettingsLightingWindow>(
                "场景与光照", new[] { typeof(GameSettingsCardsWindow), typeof(GameSettingsTableWindow), typeof(GameSettingsUiWindow) });
            OpenDocked<GameSettingsCardsWindow>("卡牌与交互", new[] { typeof(GameSettingsLightingWindow) });
            OpenDocked<GameSettingsTableWindow>("桌面与流程", new[] { typeof(GameSettingsLightingWindow) });
            OpenDocked<GameSettingsUiWindow>("界面调试", new[] { typeof(GameSettingsLightingWindow) });
            lighting.Focus();
        }

        private static T OpenDocked<T>(string title, Type[] dockNextTo) where T : EditorWindow
        {
            T window = EditorWindow.GetWindow<T>(title, false, dockNextTo);
            window.minSize = new Vector2(480f, 460f);
            return window;
        }
    }
}
