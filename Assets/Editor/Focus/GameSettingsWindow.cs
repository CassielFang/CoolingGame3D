using System;
using System.Collections.Generic;
using System.Reflection;
using CoolingGame.Runtime.Presentation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FocusTest.EditorTools
{
    /// <summary>
    /// 游戏设定窗口（菜单：Tools/游戏设定）。
    /// 把当前场景 TableConfig 上的全部可序列化参数按 [Header] 分组，每组一个子选项卡；
    /// 顶部的「保存到场景」把窗口里的值写入场景中的 config 组件并标脏场景，
    /// 「读取」则把场景 config 的值重新读回窗口；窗口打开时自动读取当前场景的 config。
    ///
    /// 窗口里的编辑只存在于缓存里，点保存才落到场景组件上（类比 Inspector 的延迟提交）。
    /// 光晕分组（见 TableConfig.TutorGlowTabHeader）底部额外提供预设的保存 / 读取。
    /// </summary>
    public sealed class GameSettingsWindow : EditorWindow
    {
        private const string ToolbarButtonStyle = "toolbarButton";

        private sealed class Group
        {
            public string Name;
            public readonly List<string> PropertyPaths = new List<string>();
        }

        private readonly List<Group> _groups = new List<Group>();
        private string[] _tabNames = Array.Empty<string>();
        private int _tab;
        private Vector2 _scroll;

        private TableConfig _config;
        private SerializedObject _serializedObject;

        [MenuItem("Tools/策划/游戏设置（Config）")]
        private static void Open()
        {
            GameSettingsWindow window = GetWindow<GameSettingsWindow>("游戏设置");
            window.minSize = new Vector2(380f, 460f);
            window.Show();
        }

        private void OnEnable()
        {
            EditorSceneManager.activeSceneChangedInEditMode += OnActiveSceneChanged;
            LoadFromScene();
        }

        private void OnDisable()
        {
            EditorSceneManager.activeSceneChangedInEditMode -= OnActiveSceneChanged;
        }

        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            // 切场景时如果当前没绑定 config，就自动重新找；已经绑定且还活着就不打断输入。
            if (_config == null || _config.gameObject == null)
            {
                LoadFromScene();
            }
        }

        private void OnGUI()
        {
            DrawToolbar();

            if (_config == null || _serializedObject == null)
            {
                EditorGUILayout.HelpBox(
                    "当前场景里没找到 TableConfig 组件。\n" +
                    "打开含桌面（如 Assets/Scenes/Main.unity）的场景后再点「读取」。",
                    MessageType.Warning);
                return;
            }

            DrawTabs();

            if (_groups.Count == 0 || _tab >= _groups.Count)
            {
                EditorGUILayout.HelpBox("这个 TableConfig 上没有可显示的序列化参数。", MessageType.Info);
                return;
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            Group group = _groups[_tab];
            foreach (string path in group.PropertyPaths)
            {
                SerializedProperty property = _serializedObject.FindProperty(path);
                if (property != null)
                {
                    EditorGUILayout.PropertyField(property, true);
                }
            }

            EditorGUILayout.EndScrollView();

            // Play 中让改动立刻生效（滑条/颜色改完就刷新光晕），不用每次点「保存到场景」。
            // 编辑模式保持延迟提交：只有点保存才写进场景组件。
            if (Application.isPlaying && _serializedObject.ApplyModifiedProperties())
            {
                _config.Apply();
            }

            if (group.Name == TableConfig.TutorGlowTabHeader)
            {
                DrawTutorGlowPreset();
            }

            EditorGUILayout.HelpBox(
                "窗口里的改动在点「保存到场景」之前不会写入场景。\n" +
                "保存会写入「" + _config.gameObject.name + "」上的 TableConfig，并标记场景未保存。",
                MessageType.None);
        }

        /// <summary>光晕分组底部的预设区：保存 / 读取 Assets/Data/TutorGlowProfile.asset。</summary>
        private void DrawTutorGlowPreset()
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("教学光晕预设", EditorStyles.boldLabel);

            TutorGlowProfile profile = TutorGlowPresetUtility.Load(_config);
            string presetPath = profile != null
                ? AssetDatabase.GetAssetPath(profile)
                : TutorGlowPresetUtility.PresetPath + "（尚未创建）";
            EditorGUILayout.LabelField("预设资产", presetPath);

            EditorGUILayout.HelpBox(
                "改完参数点「保存到场景」立刻生效（Play 中实时刷新）；\n" +
                "要让下次进 Play 仍保持，再点「保存为光晕预设」写进上面的资产。",
                MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("保存为光晕预设", GUILayout.Height(26f)))
                {
                    // 先把窗口缓存的改动落到 config 上，存的是当前看到的值
                    _serializedObject.ApplyModifiedProperties();
                    TutorGlowPresetUtility.Save(_config);
                    _serializedObject.Update();
                    Repaint();
                }

                using (new EditorGUI.DisabledScope(profile == null))
                {
                    if (GUILayout.Button("从预设读取", GUILayout.Height(26f)))
                    {
                        if (TutorGlowPresetUtility.LoadInto(_config))
                        {
                            _serializedObject.Update();
                            Repaint();
                        }
                    }
                }

                if (GUILayout.Button("重置闪烁曲线", GUILayout.Height(26f)))
                {
                    _serializedObject.ApplyModifiedProperties();
                    _config.ResetBlinkCurve();
                    EditorUtility.SetDirty(_config);
                    if (!Application.isPlaying)
                    {
                        EditorSceneManager.MarkSceneDirty(_config.gameObject.scene);
                    }

                    _serializedObject.Update();
                    Repaint();
                }
            }
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("保存到场景", EditorStyles.toolbarButton, GUILayout.Width(90f)))
                {
                    SaveToScene();
                }

                if (GUILayout.Button("读取", EditorStyles.toolbarButton, GUILayout.Width(60f)))
                {
                    LoadFromScene();
                }

                // 两件物件各有触发条件，调参数时等不到线索 / 报纸，给两个重播按钮。
                TablePropIntro intro = Application.isPlaying
                    ? FindAnyObjectByType<TablePropIntro>(FindObjectsInactive.Include)
                    : null;
                using (new EditorGUI.DisabledScope(intro == null))
                {
                    if (GUILayout.Button(new GUIContent("重播笔记本", "把笔记本藏回去，再播一遍滑入"),
                            EditorStyles.toolbarButton, GUILayout.Width(80f)))
                    {
                        intro.Replay(TableProp.PropKind.Notebook);
                    }

                    if (GUILayout.Button(new GUIContent("重播报纸", "把报纸藏回去，再播一遍滑入"),
                            EditorStyles.toolbarButton, GUILayout.Width(70f)))
                    {
                        intro.Replay(TableProp.PropKind.Newspaper);
                    }
                }

                GUILayout.FlexibleSpace();

                string state = _config == null
                    ? "未找到场景配置"
                    : Application.isPlaying ? "Play 中（可直接看效果）" : "场景配置：" + _config.gameObject.name;
                GUILayout.Label(state, EditorStyles.miniLabel);
            }
        }

        private void DrawTabs()
        {
            if (_groups.Count == 0)
            {
                return;
            }

            // 参数组多，一行塞不下就按每行 4 个换行。
            const int perRow = 4;
            for (int start = 0; start < _tabNames.Length; start += perRow)
            {
                int count = Mathf.Min(perRow, _tabNames.Length - start);
                string[] rowNames = new string[count];
                Array.Copy(_tabNames, start, rowNames, 0, count);

                int selected = _tab >= start && _tab < start + count ? _tab - start : -1;
                int clicked = GUILayout.Toolbar(selected, rowNames);
                if (clicked >= 0)
                {
                    _tab = start + clicked;
                }
            }
        }

        private void LoadFromScene()
        {
            _config = FindConfigInScene();
            _serializedObject = _config != null ? new SerializedObject(_config) : null;
            _tab = 0;
            _scroll = Vector2.zero;
            BuildGroups();
            Repaint();
        }

        private void SaveToScene()
        {
            if (_config == null || _serializedObject == null)
            {
                return;
            }

            Undo.RecordObject(_config, "游戏设定");

            // 把窗口缓存写进场景组件，然后让组件自己把值应用到手感/光照上。
            _serializedObject.ApplyModifiedProperties();
            _config.Apply();

            EditorUtility.SetDirty(_config);
            if (!Application.isPlaying)
            {
                EditorSceneManager.MarkSceneDirty(_config.gameObject.scene);
            }

            _serializedObject.Update();
            Repaint();
        }

        private void BuildGroups()
        {
            _groups.Clear();
            _tab = 0;

            if (_serializedObject == null)
            {
                _tabNames = Array.Empty<string>();
                return;
            }

            Dictionary<string, string> headers = CollectHeaders(typeof(TableConfig));
            SerializedProperty iterator = _serializedObject.GetIterator();
            bool enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = false;

                if (iterator.name == "m_Script")
                {
                    continue;
                }

                string header = headers.TryGetValue(iterator.name, out string value) ? value : "其他";
                Group group = _groups.Find(g => g.Name == header);
                if (group == null)
                {
                    group = new Group { Name = header };
                    _groups.Add(group);
                }

                group.PropertyPaths.Add(iterator.propertyPath);
            }

            _tabNames = _groups.ConvertAll(g => g.Name).ToArray();
            _tab = Mathf.Clamp(_tab, 0, Mathf.Max(0, _groups.Count - 1));
        }

        /// <summary>
        /// 把字段名映射到它所属的分组名。Header 在 Inspector 里是「从出现处往下管到下一个 Header」，
        /// 并不是每个字段都带 [Header]，所以要按声明顺序往下继承。
        /// </summary>
        private static Dictionary<string, string> CollectHeaders(Type configType)
        {
            var result = new Dictionary<string, string>();
            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            string current = "其他";

            for (Type type = configType; type != null && type != typeof(MonoBehaviour); type = type.BaseType)
            {
                FieldInfo[] fields = type.GetFields(Flags);
                foreach (FieldInfo field in fields)
                {
                    if (field.IsDefined(typeof(HideInInspector), true) || result.ContainsKey(field.Name))
                    {
                        continue;
                    }

                    var header = (HeaderAttribute)Attribute.GetCustomAttribute(field, typeof(HeaderAttribute));
                    if (header != null)
                    {
                        current = header.header;
                    }

                    result[field.Name] = current;
                }
            }

            return result;
        }

        private static TableConfig FindConfigInScene()
        {
            TableConfig[] configs = FindObjectsByType<TableConfig>(FindObjectsInactive.Include);
            if (configs.Length == 0)
            {
                return null;
            }

            Scene active = SceneManager.GetActiveScene();
            foreach (TableConfig config in configs)
            {
                if (config.gameObject.scene == active)
                {
                    return config;
                }
            }

            // 当前场景没有就退而用任意已加载场景里的配置（比如叠加加载的场景）。
            return configs[0];
        }
    }
}
