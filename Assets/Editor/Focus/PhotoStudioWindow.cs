using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 「照片工坊」窗口。左侧：选道具、拍摄、看预览；右侧：直接调参数并实时重拍。
    /// 菜单：Tools/Focus/照片工坊。
    /// </summary>
    public sealed class PhotoStudioWindow : EditorWindow
    {
        private const string LabScenePath = "Assets/Scenes/FocusLab.unity";
        private const string DefaultPropPath = "Assets/Art/Cards/裁布刀.png";

        private PhotoStudioProfile profile;
        private SerializedObject profileObject;
        private Texture2D prop;
        private Texture2D preview;
        private Vector2 leftScroll;
        private Vector2 rightScroll;
        private bool rememberProp = true;

        private bool autoCapture = true;
        private bool pendingRecapture;
        private bool captureQueued;
        private string lastError;

        private bool foldLens = true;
        private bool foldProp = true;
        private bool foldStage;
        private bool foldLight;
        private bool foldFilm = true;
        private bool foldImage = true;

        [MenuItem("Tools/Focus/照片工坊")]
        public static void Open()
        {
            var window = GetWindow<PhotoStudioWindow>(false, "照片工坊", true);
            window.minSize = new Vector2(900f, 640f);
            window.Show();
        }

        [MenuItem("Tools/Focus/打开 FocusLab 场景")]
        private static void OpenLabScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            EditorSceneManager.OpenScene(LabScenePath);
            Open();
        }

        private void OnEnable()
        {
            profile = PhotoStudioIO.LoadOrCreateProfile();
            if (prop == null && rememberProp)
            {
                prop = AssetDatabase.LoadAssetAtPath<Texture2D>(DefaultPropPath);
            }

            RebindProfile();
        }

        private void OnDisable()
        {
            PhotoStudio.Release(preview);
            preview = null;

            if (profile != null)
            {
                AssetDatabase.SaveAssetIfDirty(profile);
            }
        }

        private void OnFocus()
        {
            if (profileObject != null)
            {
                profileObject.Update();
            }
        }

        private void OnGUI()
        {
            // 自动重拍只在两种明确的“操作结束”时机触发：鼠标松开、输入框里按下回车。
            Event currentEvent = Event.current;
            bool commitEvent = currentEvent != null &&
                (currentEvent.type == EventType.MouseUp ||
                 (currentEvent.type == EventType.KeyDown &&
                  (currentEvent.keyCode == KeyCode.Return || currentEvent.keyCode == KeyCode.KeypadEnter)));

            if (profile == null)
            {
                EditorGUILayout.HelpBox("找不到参数资产，请先新建一个 PhotoStudioProfile。", MessageType.Warning);
                if (GUILayout.Button("新建参数资产"))
                {
                    profile = PhotoStudioIO.LoadOrCreateProfile();
                    RebindProfile();
                }

                return;
            }

            float leftWidth = Mathf.Clamp(position.width * 0.36f, 320f, 460f);

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical(GUILayout.Width(leftWidth), GUILayout.ExpandHeight(true));
            DrawLeftColumn();
            EditorGUILayout.EndVertical();

            Rect divider = GUILayoutUtility.GetRect(1f, 1f, GUILayout.Width(1f), GUILayout.ExpandHeight(true));
            EditorGUI.DrawRect(divider, new Color(0.15f, 0.15f, 0.15f, 0.6f));

            EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawParameters();
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();

            if (pendingRecapture && autoCapture && commitEvent)
            {
                pendingRecapture = false;
                QueueAutoCapture();
            }
        }

        // ── 左侧：选择 + 拍摄 + 预览 ───────────────────────────────────

        private void DrawLeftColumn()
        {
            leftScroll = EditorGUILayout.BeginScrollView(leftScroll, false, false);

            PhotoStudioProfile selected = (PhotoStudioProfile)EditorGUILayout.ObjectField(
                new GUIContent("参数 Profile", "右侧面板直接改的就是这个资产。"),
                profile,
                typeof(PhotoStudioProfile),
                false);

            if (selected != profile)
            {
                profile = selected != null ? selected : profile;
                RebindProfile();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("新建参数资产"))
                {
                    CreateProfileAsset();
                }

                if (GUILayout.Button("定位资产"))
                {
                    EditorGUIUtility.PingObject(profile);
                }
            }

            EditorGUILayout.Space(4f);

            prop = (Texture2D)EditorGUILayout.ObjectField(
                new GUIContent("道具贴图", "带透明通道的 PNG。alpha 决定剪影形状。"),
                prop,
                typeof(Texture2D),
                false);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("用 Project 中选中的贴图", GUILayout.Height(22f)))
                {
                    Texture2D selectedTexture = Selection.activeObject as Texture2D;
                    if (selectedTexture != null)
                    {
                        prop = selectedTexture;
                    }
                }
            }

            rememberProp = EditorGUILayout.ToggleLeft("重开窗口时记住这张贴图", rememberProp);

            EditorGUILayout.Space(6f);

            using (new EditorGUI.DisabledScope(prop == null))
            {
                if (GUILayout.Button("拍摄预览", GUILayout.Height(30f)))
                {
                    pendingRecapture = false;
                    Capture(false);
                }

                if (GUILayout.Button("拍摄并保存", GUILayout.Height(30f)))
                {
                    pendingRecapture = false;
                    if (Capture(false))
                    {
                        SavePreview();
                    }
                }
            }

            EditorGUILayout.Space(2f);
            autoCapture = EditorGUILayout.ToggleLeft(
                new GUIContent(
                    "改参数后自动重拍",
                    "勾选后：拖动滑杆松开鼠标、或在输入框里按回车时，才重拍一次；拖动过程中不会连续拍。"),
                autoCapture);

            if (profile != null)
            {
                EditorGUILayout.LabelField("输出目录", profile.outputFolder, EditorStyles.miniLabel);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("打开输出目录", EditorStyles.miniButton))
                {
                    PhotoStudioIO.EnsureFolder(profile.outputFolder);
                    EditorUtility.RevealInFinder(profile.outputFolder);
                }

                if (GUILayout.Button("全部拍摄", EditorStyles.miniButton))
                {
                    CaptureSelection();
                }
            }

            if (!string.IsNullOrEmpty(lastError))
            {
                EditorGUILayout.HelpBox(lastError, MessageType.Error);
            }

            if (pendingRecapture)
            {
                EditorGUILayout.LabelField(
                    autoCapture ? "参数已改，松开鼠标或按回车后重拍" : "参数已改（自动重拍已关闭）",
                    EditorStyles.miniLabel);
            }

            EditorGUILayout.Space(4f);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("打开 FocusLab 场景", EditorStyles.miniButton))
                {
                    if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                    {
                        EditorSceneManager.OpenScene(LabScenePath);
                    }
                }
            }

            EditorGUILayout.Space(6f);
            DrawPreview();

            EditorGUILayout.EndScrollView();
        }

        private void DrawPreview()
        {
            if (preview == null)
            {
                EditorGUILayout.HelpBox("还没有预览。选好道具贴图后点『拍摄预览』。", MessageType.None);
                return;
            }

            EditorGUILayout.LabelField(
                "预览  " + preview.width + " × " + preview.height,
                EditorStyles.boldLabel);

            float width = Mathf.Min(position.width * 0.36f - 28f, 460f);
            float height = Mathf.Min(width * preview.height / Mathf.Max(1f, preview.width), 420f);
            Rect rect = GUILayoutUtility.GetRect(width, height);
            EditorGUI.DrawRect(rect, new Color(0.13f, 0.13f, 0.13f));
            EditorGUI.DrawTextureTransparent(rect, preview, ScaleMode.ScaleToFit);
        }

        // ── 右侧：参数面板 ─────────────────────────────────────────────

        private void DrawParameters()
        {
            EditorGUILayout.LabelField("拍摄参数（松开鼠标 / 回车后重拍）", EditorStyles.boldLabel);
            EditorGUILayout.Space(2f);

            rightScroll = EditorGUILayout.BeginScrollView(rightScroll);

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            foldLens = EditorGUILayout.BeginFoldoutHeaderGroup(foldLens, "镜头 / 构图");
            if (foldLens)
            {
                DrawField("focalLength");
                DrawField("elevation");
                DrawField("azimuth");
                DrawField("roll");
                DrawField("fill");
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
            EditorGUILayout.EndVertical();

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            foldProp = EditorGUILayout.BeginFoldoutHeaderGroup(foldProp, "道具");
            if (foldProp)
            {
                DrawField("propHeight");
                DrawField("propScale");
                DrawField("propThickness");
                DrawField("propYaw");
                DrawField("propOffset");
                DrawField("alphaCutoff");
                DrawField("gridWidth");
                DrawField("gridHeight");
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
            EditorGUILayout.EndVertical();

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            foldStage = EditorGUILayout.BeginFoldoutHeaderGroup(foldStage, "拍摄台");
            if (foldStage)
            {
                DrawField("stageRotation");
                DrawField("framingOffset");
                DrawField("groundMaterial");
                DrawField("groundSize");
                DrawField("ambientColor");
                DrawField("clearColor");
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
            EditorGUILayout.EndVertical();

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            foldLight = EditorGUILayout.BeginFoldoutHeaderGroup(foldLight, "灯光");
            if (foldLight)
            {
                DrawField("keyColor");
                DrawField("keyIntensity");
                DrawField("keyOffset");
                DrawField("keySpotAngle");
                DrawField("fillIntensity");
                DrawField("fillOffset");
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
            EditorGUILayout.EndVertical();

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            foldFilm = EditorGUILayout.BeginFoldoutHeaderGroup(foldFilm, "胶片 / 输出");
            if (foldFilm)
            {
                DrawField("filmFrame");
                DrawField("windowRect");
                DrawField("outputFolder");

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("自动检测白色窗口", EditorStyles.miniButton))
                    {
                        var windowProperty = profileObject.FindProperty("windowRect");
                        windowProperty.rectValue = new Rect(0f, 0f, 0f, 0f);
                        profileObject.ApplyModifiedProperties();
                        EditorUtility.SetDirty(profile);
                        pendingRecapture = false;
                        Capture(true);
                    }

                    if (GUILayout.Button("按当前值重新取景", EditorStyles.miniButton))
                    {
                        pendingRecapture = false;
                        Capture(true);
                    }
                }

                if (profile.filmFrame != null)
                {
                    try
                    {
                        RectInt resolved = PhotoFilmCompositor.ResolveWindow(profile, profile.filmFrame);
                        EditorGUILayout.LabelField(
                            "当前照片窗口",
                            resolved.width + " × " + resolved.height + "  @ (" + resolved.x + ", " + resolved.y + ")",
                            EditorStyles.miniLabel);
                    }
                    catch (Exception exception)
                    {
                        EditorGUILayout.LabelField("窗口检测失败：" + exception.Message, EditorStyles.miniLabel);
                    }
                }
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
            EditorGUILayout.EndVertical();

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            foldImage = EditorGUILayout.BeginFoldoutHeaderGroup(foldImage, "成像 / 调色");
            if (foldImage)
            {
                DrawField("exposure");
                DrawField("contrast");
                DrawField("grain");
                DrawField("vignette");
                DrawField("blackLift");
                DrawField("blackAndWhite");
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
            EditorGUILayout.EndVertical();

            bool serializedChanged = profileObject.ApplyModifiedProperties();
            if (serializedChanged)
            {
                EditorUtility.SetDirty(profile);
                ScheduleCapture();
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawField(string propertyName)
        {
            SerializedProperty property = profileObject.FindProperty(propertyName);
            if (property == null)
            {
                return;
            }

            EditorGUILayout.PropertyField(property, true);
        }

        // ── 工具方法 ───────────────────────────────────────────────────

        private void RebindProfile()
        {
            profileObject = profile != null ? new SerializedObject(profile) : null;
        }

        private void ScheduleCapture()
        {
            if (profile == null || prop == null)
            {
                return;
            }

            pendingRecapture = true;
            Repaint();
        }

        /// <summary>把重拍排到当前 GUI 事件处理完之后，确保刚提交的输入值已经写进资产。</summary>
        private void QueueAutoCapture()
        {
            if (captureQueued)
            {
                return;
            }

            captureQueued = true;
            EditorApplication.delayCall += () =>
            {
                captureQueued = false;
                if (this == null)
                {
                    return;
                }

                pendingRecapture = false;
                Capture(true);
            };
        }

        private bool Capture(bool quiet)
        {
            if (profile == null || prop == null)
            {
                return false;
            }

            try
            {
                Texture2D result = PhotoStudio.Shoot(profile, prop);
                PhotoStudio.Release(preview);
                preview = result;
                lastError = null;
                AssetDatabase.SaveAssetIfDirty(profile);
                Repaint();
                return true;
            }
            catch (Exception exception)
            {
                lastError = exception.Message;
                Debug.LogWarning("[照片工坊] 拍摄失败：" + exception);
                if (!quiet)
                {
                    EditorUtility.DisplayDialog("拍摄失败", exception.Message, "好");
                }

                Repaint();
                return false;
            }
        }

        private void SavePreview()
        {
            if (preview == null || profile == null || prop == null)
            {
                return;
            }

            string fileName = "Photo_" + PhotoStudioIO.SafeName(prop.name);
            string path = PhotoStudioIO.Save(preview, profile.outputFolder, fileName);
            AssetDatabase.Refresh();
            EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<Texture2D>(path));
            Debug.Log("[照片工坊] 已保存 " + path);
        }

        private void CreateProfileAsset()
        {
            string path = EditorUtility.SaveFilePanelInProject(
                "新建拍摄参数",
                "PhotoStudioProfile",
                "asset",
                "选择保存位置",
                PhotoStudioIO.ProfileFolder);

            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            var created = ScriptableObject.CreateInstance<PhotoStudioProfile>();
            if (profile != null)
            {
                created.filmFrame = profile.filmFrame;
                created.groundMaterial = profile.groundMaterial;
            }

            AssetDatabase.CreateAsset(created, path);
            AssetDatabase.SaveAssets();
            profile = created;
            RebindProfile();
        }

        private void CaptureSelection()
        {
            Texture2D[] textures = Selection.GetFiltered<Texture2D>(SelectionMode.Assets | SelectionMode.DeepAssets);
            if (textures.Length == 0)
            {
                EditorUtility.DisplayDialog("没有选中贴图", "在 Project 窗口里选中一张或多张道具贴图再点。", "好");
                return;
            }

            string folder = profile.outputFolder;
            int saved = 0;

            try
            {
                for (int i = 0; i < textures.Length; i++)
                {
                    Texture2D texture = textures[i];
                    if (texture == null)
                    {
                        continue;
                    }

                    if (AssetDatabase.GetAssetPath(texture).StartsWith(folder))
                    {
                        continue;
                    }

                    EditorUtility.DisplayProgressBar(
                        "照片工坊",
                        "正在拍 " + texture.name + "（" + (i + 1) + "/" + textures.Length + "）",
                        (i + 1f) / textures.Length);

                    try
                    {
                        Texture2D result = PhotoStudio.Shoot(profile, texture);
                        try
                        {
                            PhotoStudioIO.Save(result, folder, "Photo_" + PhotoStudioIO.SafeName(texture.name));
                            saved++;
                        }
                        finally
                        {
                            PhotoStudio.Release(result);
                        }
                    }
                    catch (Exception exception)
                    {
                        Debug.LogWarning("[照片工坊] " + texture.name + " 拍摄失败：" + exception.Message);
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            AssetDatabase.Refresh();
            Debug.Log("[照片工坊] 批量拍摄完成，共保存 " + saved + " 张到 " + folder);
        }
    }
}
