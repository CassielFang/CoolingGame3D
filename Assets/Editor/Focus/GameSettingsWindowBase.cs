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
    /// 游戏设置窗口（菜单：Tools/策划/游戏设置（Config））。
    /// 把当前场景 TableConfig 上的全部可序列化参数按 [Header] 分组：
    /// 每个子类对应一个模块（一个独立的窗口选项卡），窗口内再用第二排子选项卡切换参数组；
    /// 顶部的「保存到场景」把窗口里的值写入场景中的 config 组件并标脏场景，
    /// 「读取」则把场景 config 的值重新读回窗口；窗口打开时自动读取当前场景的 config。
    ///
    /// 窗口里的编辑只存在于缓存里，点保存才落到场景组件上（类比 Inspector 的延迟提交）。
    /// 光晕分组（见 TableConfig.TutorGlowTabHeader）底部额外提供预设的保存 / 读取。
    /// </summary>
    public abstract class GameSettingsWindowBase : EditorWindow
    {
        private const string ToolbarButtonStyle = "toolbarButton";
        private const string PlaceLightsPropertyName = "placeLights";

        private sealed class Group
        {
            public string Name;
            public readonly List<string> PropertyPaths = new List<string>();
        }


        /// <summary>顶层模块及其子选项卡（参数组）的固定归属。未列出的组会落到“其他”。</summary>
        private static readonly (string Name, string[] Groups)[] ModuleLayout =
        {
            ("场景与光照", new[]
            {
                "引用", "主光", "闪烁", "环境", TableConfig.PlaceLightTabHeader, TableConfig.SceneProjectionTabHeader,
            }),
            ("卡牌与交互", new[]
            {
                "卡牌手感", "卡牌尺寸", "盖章", TableConfig.CardSlotTabHeader, TableConfig.TutorGlowTabHeader,
            }),
            ("桌面与流程", new[]
            {
                "桌面物件出场（报纸 / 笔记本）", "发牌牌堆（调试）", "右下角按钮（退出）",
                TableConfig.EndingCreditsTabHeader,
            }),
            ("界面调试", new[]
            {
                TableConfig.NotebookBackgroundTabHeader,
                TableConfig.NotebookHintTabHeader,
            }),
        };

        private readonly List<Group> _groups = new List<Group>();
        private readonly List<Group> _moduleGroups = new List<Group>();
        private int _groupTab;
        private TableConfig.PlaceId _placeLightTab = TableConfig.PlaceId.S00;
        private Vector2 _scroll;

        private TableConfig _config;
        private SerializedObject _serializedObject;

        /// <summary>子类提供的模块名，同时也是窗口选项卡标题。</summary>
        protected abstract string ModuleName { get; }

        private void OnEnable()
        {
            titleContent = new GUIContent(ModuleName);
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

            if (_moduleGroups.Count == 0)
            {
                EditorGUILayout.HelpBox("这个 TableConfig 上没有可显示的序列化参数。", MessageType.Info);
                return;
            }

            _groupTab = Mathf.Clamp(_groupTab, 0, _moduleGroups.Count - 1);
            Group group = _moduleGroups[_groupTab];

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.Space(4f);
            foreach (string path in group.PropertyPaths)
            {
                SerializedProperty property = _serializedObject.FindProperty(path);
                if (property == null)
                {
                    continue;
                }

                if (group.Name == TableConfig.PlaceLightTabHeader && path == PlaceLightsPropertyName)
                {
                    DrawPlaceLights(property);
                }
                else
                {
                    EditorGUILayout.PropertyField(property, true);
                }
            }

            EditorGUILayout.Space(4f);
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
            else if (group.Name == TableConfig.NotebookBackgroundTabHeader)
            {
                DrawNotebookBackgroundExtras();
            }
            else if (group.Name == TableConfig.NotebookHintTabHeader)
            {
                DrawNotebookHintExtras();
            }

            EditorGUILayout.HelpBox(
                "窗口里的改动在点「保存到场景」之前不会写入场景。\n" +
                "保存会写入「" + _config.gameObject.name + "」上的 TableConfig，并标记场景未保存。",
                MessageType.None);
        }

        /// <summary>
        /// 分地点灯光：先用地点枚举选一个地点，只显示该地点的覆盖参数。
        /// 底层仍是 TableConfig.placeLights 数组，所以 Inspector 里也能看到同一份数据。
        /// </summary>
        private void DrawPlaceLights(SerializedProperty placeLights)
        {
            if (placeLights == null || !placeLights.isArray)
            {
                EditorGUILayout.HelpBox("TableConfig 上找不到 placeLights 数组。", MessageType.Warning);
                return;
            }

            EditorGUILayout.Space(2f);
            EditorGUILayout.LabelField("地点枚举", EditorStyles.boldLabel);
            _placeLightTab = (TableConfig.PlaceId)EditorGUILayout.EnumPopup("地点", _placeLightTab);

            SerializedProperty element = null;
            for (int i = 0; i < placeLights.arraySize; i++)
            {
                SerializedProperty candidate = placeLights.GetArrayElementAtIndex(i);
                SerializedProperty place = candidate.FindPropertyRelative("place");
                if (place != null && place.enumValueIndex == (int)_placeLightTab)
                {
                    element = candidate;
                    break;
                }
            }

            if (element == null)
            {
                EditorGUILayout.HelpBox(
                    "placeLights 里没有 " + _placeLightTab + " 的配置。\n" +
                    "请在 TableConfig Inspector 的数组里新增一条，或把 place 改成 " + _placeLightTab + "。",
                    MessageType.Warning);
                return;
            }

            EditorGUILayout.HelpBox(
                "这里只显示所选地点的灯光参数；S00 是全局中心亮度基准。\n" +
                "Play 中保存后，若当前正在该地点会立刻生效；否则切换/截图到该地点时生效。",
                MessageType.Info);

            DrawRelativeProperty(element, "lightColor", "主光颜色");
            DrawRelativeProperty(element, "lightIntensity", "主光强度");
            DrawRelativeProperty(element, "lightRange", "主光范围");
            DrawRelativeProperty(element, "shadowStrength", "阴影强度");
            DrawRelativeProperty(element, "spotAngle", "聚光灯外角");
            DrawRelativeProperty(element, "innerSpotAngle", "聚光灯内角");
            DrawRelativeProperty(element, "ambientColor", "环境光颜色");
        }

        private static void DrawRelativeProperty(
            SerializedProperty parent, string relativeName, string label)
        {
            SerializedProperty property = parent.FindPropertyRelative(relativeName);
            if (property != null)
            {
                EditorGUILayout.PropertyField(property, new GUIContent(label));
            }
        }

        /// <summary>笔记本底图分组底部的说明与「恢复默认」按钮。</summary>
        private void DrawNotebookBackgroundExtras()
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.HelpBox(
                "图片留空 = 使用预制体默认底图；位置为 Book 的 AnchoredPosition（0,0 为原位置），缩放 (1,1) 为原大小。\n" +
                "编辑模式下点「保存到场景」即可在 Game 视图预览，不必进入 Play。",
                MessageType.Info);

            if (GUILayout.Button("恢复默认底图 / 位置 / 缩放", GUILayout.Height(26f)))
            {
                SerializedProperty sprite = _serializedObject.FindProperty("notebookBackgroundSprite");
                if (sprite != null)
                {
                    sprite.objectReferenceValue = null;
                }

                SerializedProperty offset = _serializedObject.FindProperty("notebookBackgroundOffset");
                if (offset != null)
                {
                    offset.vector2Value = Vector2.zero;
                }

                SerializedProperty scale = _serializedObject.FindProperty("notebookBackgroundScale");
                if (scale != null)
                {
                    scale.vector2Value = Vector2.one;
                }

                SaveToScene();
            }
        }

        /// <summary>笔记本提示文本分组底部的说明与「恢复默认」按钮。</summary>
        private void DrawNotebookHintExtras()
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.HelpBox(
                "字号与对齐作用于左下角提示文本；位置是对齐基准点相对屏幕左下角的偏移：\n" +
                "左对齐取文本左边缘，居中取文本中心，右对齐取文本右边缘。\n" +
                "编辑模式下点「保存到场景」即可在 Game 视图预览，不必进入 Play。",
                MessageType.Info);

            if (GUILayout.Button("恢复默认提示文本（字号 / 对齐 / 位置）", GUILayout.Height(26f)))
            {
                SerializedProperty fontSize = _serializedObject.FindProperty("notebookHintFontSize");
                if (fontSize != null)
                {
                    fontSize.floatValue = 14f;
                }

                SerializedProperty alignment = _serializedObject.FindProperty("notebookHintAlignment");
                if (alignment != null)
                {
                    alignment.enumValueIndex = (int)NotebookHintAlignment.Left;
                }

                SerializedProperty position = _serializedObject.FindProperty("notebookHintPosition");
                if (position != null)
                {
                    position.vector2Value = new Vector2(58f, 22f);
                }

                SaveToScene();
            }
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

                if (GUILayout.Button(new GUIContent("恢复默认配置", "把所有可调参数恢复为代码默认值，保留场景引用"),
                        EditorStyles.toolbarButton, GUILayout.Width(96f)))
                {
                    ResetAllToDefaults();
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
            if (_moduleGroups.Count == 0)
            {
                return;
            }

            // 窗口内只保留第二排子选项卡：每个子选项卡对应一个参数组。
            string[] groupNames = _moduleGroups.ConvertAll(g => g.Name).ToArray();
            int oldGroup = _groupTab;
            DrawTabRows(groupNames, ref _groupTab, groupNames.Length);
            if (oldGroup != _groupTab)
            {
                _scroll = Vector2.zero;
            }
        }

        private static void DrawTabRows(string[] names, ref int selected, int perRow)
        {
            perRow = Mathf.Max(1, perRow);
            for (int start = 0; start < names.Length; start += perRow)
            {
                int count = Mathf.Min(perRow, names.Length - start);
                string[] rowNames = new string[count];
                Array.Copy(names, start, rowNames, 0, count);

                int current = selected >= start && selected < start + count ? selected - start : -1;
                int clicked = GUILayout.Toolbar(current, rowNames);
                if (clicked >= 0)
                {
                    selected = start + clicked;
                }
            }
        }

        /// <summary>把场景 TableConfig 上的所有可调参数恢复为默认值（保留场景对象引用）。</summary>
        private void ResetAllToDefaults()
        {
            if (_config == null || _serializedObject == null)
            {
                return;
            }

            bool confirmed = EditorUtility.DisplayDialog(
                "恢复默认配置",
                "将把「" + _config.gameObject.name + "」上的所有参数恢复为默认值。\n" +
                "场景引用（主光、相机、光晕预设）会保留。\n\n" +
                "当前修改会被覆盖，可用 Ctrl+Z 撤销。",
                "恢复默认",
                "取消");
            if (!confirmed)
            {
                return;
            }

            // 先把窗口缓存里的改动落到对象上，撤销时恢复的是点击按钮前看到的画面。
            _serializedObject.ApplyModifiedProperties();
            Undo.RecordObject(_config, "恢复默认游戏配置");
            _config.ResetToDefaults();

            EditorUtility.SetDirty(_config);
            if (!Application.isPlaying)
            {
                EditorSceneManager.MarkSceneDirty(_config.gameObject.scene);
            }

            _serializedObject.Update();
            Repaint();
        }

        private void LoadFromScene()
        {
            _config = FindConfigInScene();
            _serializedObject = _config != null ? new SerializedObject(_config) : null;
            _groupTab = 0;
            _scroll = Vector2.zero;
            _placeLightTab = TableConfig.PlaceId.S00;

            TableEnvironment environment = FindAnyObjectByType<TableEnvironment>(FindObjectsInactive.Include);
            if (environment != null &&
                TableConfig.TryParsePlaceId(environment.CurrentSceneId, out TableConfig.PlaceId currentPlace))
            {
                _placeLightTab = currentPlace;
            }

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
            _moduleGroups.Clear();
            _groupTab = 0;

            if (_serializedObject == null)
            {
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

            BuildModuleGroups();
        }

        /// <summary>按 ModuleLayout 把当前模块的参数组按固定顺序取出；未列出的组只在最后一个模块里显示。</summary>
        private void BuildModuleGroups()
        {
            _moduleGroups.Clear();

            // 先统计所有已经归入某个模块的组，剩下的才是真正未归类的组。
            var knownGroupNames = new HashSet<string>(StringComparer.Ordinal);
            foreach ((string moduleName, string[] groupNames) in ModuleLayout)
            {
                foreach (string groupName in groupNames)
                {
                    if (_groups.Exists(g => g.Name == groupName))
                    {
                        knownGroupNames.Add(groupName);
                    }
                }
            }

            foreach ((string moduleName, string[] groupNames) in ModuleLayout)
            {
                if (moduleName != ModuleName)
                {
                    continue;
                }

                foreach (string groupName in groupNames)
                {
                    Group group = _groups.Find(g => g.Name == groupName);
                    if (group != null && !_moduleGroups.Contains(group))
                    {
                        _moduleGroups.Add(group);
                    }
                }

                break;
            }

            // 以后新增但还没写进 ModuleLayout 的参数，只在最后一个模块中列出，避免丢设置。
            if (ModuleName == ModuleLayout[ModuleLayout.Length - 1].Name)
            {
                foreach (Group group in _groups)
                {
                    if (!knownGroupNames.Contains(group.Name) && !_moduleGroups.Contains(group))
                    {
                        _moduleGroups.Add(group);
                    }
                }
            }

            _groupTab = Mathf.Clamp(_groupTab, 0, Mathf.Max(0, _moduleGroups.Count - 1));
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
