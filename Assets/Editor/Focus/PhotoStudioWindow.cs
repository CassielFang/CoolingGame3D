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
        private PhotoStudioDefaults defaultsAsset;
        private Texture2D prop;
        private Texture2D preview;
        private Vector2 leftScroll;
        private Vector2 rightScroll;
        private Vector2 frameScroll;
        private bool rememberProp = true;
        private int tabIndex;

        private RectInt windowCache;
        private Texture2D windowCacheFrame;
        private Vector4 windowCacheRect;

        private RectInt detectedCache;
        private Texture2D detectedCacheFrame;

        private bool autoCapture = true;
        private bool pendingRecapture;
        private bool captureQueued;
        private bool parametersChanged;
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

        [MenuItem("Tools/Focus/照片工坊原始设定")]
        private static void SelectDefaults()
        {
            PhotoStudioDefaults defaults = PhotoStudioIO.LoadOrCreateDefaults();
            EditorGUIUtility.PingObject(defaults);
            Selection.activeObject = defaults;
        }

        private void OnEnable()
        {
            profile = PhotoStudioIO.LoadOrCreateProfile();
            defaultsAsset = PhotoStudioIO.LoadOrCreateDefaults();
            if (prop == null && rememberProp)
            {
                prop = AssetDatabase.LoadAssetAtPath<Texture2D>(DefaultPropPath);
            }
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
                }

                return;
            }

            tabIndex = GUILayout.Toolbar(tabIndex, new[] { "拍摄", "画幅 / 胶片" }, GUILayout.Height(24f));
            EditorGUILayout.Space(2f);

            if (tabIndex == 1)
            {
                frameScroll = EditorGUILayout.BeginScrollView(frameScroll);
                DrawFrameTab();
                EditorGUILayout.EndScrollView();
            }
            else
            {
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
            }

            if (pendingRecapture && autoCapture && commitEvent)
            {
                pendingRecapture = false;
                QueueAutoCapture();
            }
        }

        // ── 画幅页：换底图 + 预览 / 配置照片窗口 ──────────────────────

        private void DrawFrameTab()
        {
            EditorGUILayout.BeginHorizontal();

            EditorGUILayout.BeginVertical(GUILayout.Width(Mathf.Clamp(position.width * 0.5f, 380f, 560f)));
            DrawFramePreview();
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(6f);

            EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            DrawFrameSettings();
            EditorGUILayout.EndVertical();

            EditorGUILayout.EndHorizontal();
        }

        private void DrawFramePreview()
        {
            Texture2D frame = profile.filmFrame;
            if (frame == null)
            {
                EditorGUILayout.HelpBox("还没有底图。在右侧指定一张，或点「复原默认」。", MessageType.Info);
                return;
            }

            EditorGUILayout.LabelField($"底图预览　{frame.width} × {frame.height}", EditorStyles.boldLabel);

            float maxWidth = Mathf.Clamp(position.width * 0.5f - 60f, 240f, 500f);
            float maxHeight = Mathf.Clamp(position.height - 220f, 240f, 540f);
            float aspect = frame.width / (float)frame.height;
            float width = maxWidth;
            float height = width / aspect;
            if (height > maxHeight)
            {
                height = maxHeight;
                width = height * aspect;
            }

            Rect imageRect = GUILayoutUtility.GetRect(width, height);
            EditorGUI.DrawRect(imageRect, new Color(0.08f, 0.08f, 0.08f, 1f));
            EditorGUI.DrawTextureTransparent(imageRect, frame, ScaleMode.ScaleToFit);

            RectInt window = GetWindow(frame);
            RectInt detected = GetDetected(frame);
            bool hasWindow = window.width >= 8 && window.height >= 8;
            if (hasWindow)
            {
                DrawWindowOverlay(imageRect, frame.width, frame.height, window, new Color(0.35f, 1f, 0.7f, 0.95f));
            }

            if (detected.width >= 8 && detected.height >= 8 && detected != window)
            {
                DrawWindowOverlay(imageRect, frame.width, frame.height, detected, new Color(1f, 0.62f, 0.2f, 0.9f));
            }

            if (hasWindow)
            {
                EditorGUILayout.LabelField(
                    $"画幅 {window.width} × {window.height} px　起点 ({window.x}, {window.y})　" +
                    $"占比 {window.width / (float)frame.width:P1} × {window.height / (float)frame.height:P1}",
                    EditorStyles.miniLabel);
            }
            else
            {
                EditorGUILayout.LabelField("没检测到照片窗口，请在右侧手动填写画幅范围。", EditorStyles.miniLabel);
            }

            if (detected.width >= 8 && detected.height >= 8)
            {
                EditorGUILayout.LabelField(
                    $"橙框 = 自动检测到的窗口 {detected.width} × {detected.height} px　起点 ({detected.x}, {detected.y})",
                    EditorStyles.miniLabel);
            }

            EditorGUILayout.LabelField($"输出尺寸 {frame.width} × {frame.height}", EditorStyles.miniLabel);
        }

        private static void DrawWindowOverlay(Rect imageRect, int textureWidth, int textureHeight, RectInt window, Color edge)
        {
            float x = imageRect.x + window.x / (float)textureWidth * imageRect.width;
            float w = window.width / (float)textureWidth * imageRect.width;
            float h = window.height / (float)textureHeight * imageRect.height;
            float y = imageRect.y + (1f - (window.y + window.height) / (float)textureHeight) * imageRect.height;
            var rect = new Rect(x, y, Mathf.Max(1f, w), Mathf.Max(1f, h));

            EditorGUI.DrawRect(rect, new Color(edge.r, edge.g, edge.b, 0.10f));
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1.5f), edge);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1.5f, rect.width, 1.5f), edge);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 1.5f, rect.height), edge);
            EditorGUI.DrawRect(new Rect(rect.xMax - 1.5f, rect.y, 1.5f, rect.height), edge);
        }

        private void DrawFrameSettings()
        {
            RectInt detected = GetDetected(profile.filmFrame);

            EditorGUILayout.LabelField("底图", EditorStyles.boldLabel);

            EditorGUI.BeginChangeCheck();
            var frame = (Texture2D)EditorGUILayout.ObjectField(
                new GUIContent("背景贴图", "任意底图：胶片框、纸卡、票据、广告版式。输出尺寸 = 这张贴图的尺寸。"),
                profile.filmFrame,
                typeof(Texture2D),
                false);
            if (EditorGUI.EndChangeCheck())
            {
                profile.filmFrame = EnsureFrameReadable(frame);
                EditorUtility.SetDirty(profile);
                ScheduleCapture();
            }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("用选中的贴图", "在 Project 里点选一张贴图，再点这里。"), GUILayout.Height(22f)))
            {
                var selected = Selection.activeObject as Texture2D;
                if (selected != null)
                {
                    profile.filmFrame = EnsureFrameReadable(selected);
                    EditorUtility.SetDirty(profile);
                    ScheduleCapture();
                }
            }

            if (GUILayout.Button(new GUIContent("在 Project 里定位", "选中当前底图。"), GUILayout.Height(22f)) && profile.filmFrame != null)
            {
                EditorGUIUtility.PingObject(profile.filmFrame);
                Selection.activeObject = profile.filmFrame;
            }

            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("画幅范围（照片窗口）", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("窗口坐标是底图像素、左下原点；宽或高填 0 表示自动检测中间的白色区域。", MessageType.None);

            EditorGUI.BeginChangeCheck();
            Rect rect = EditorGUILayout.RectField(new GUIContent("窗口 Rect"), profile.windowRect);
            if (EditorGUI.EndChangeCheck())
            {
                profile.windowRect = rect;
                EditorUtility.SetDirty(profile);
                ScheduleCapture();
            }

            RectInt configured = PhotoFilmCompositor.ResolveWindow(profile, profile.filmFrame);
            if (detected.width >= 8 && detected.height >= 8 &&
                configured.width >= 8 && configured.height >= 8 &&
                configured != detected)
            {
                EditorGUILayout.HelpBox(
                    "当前画幅和自动检测到的窗口不一致：照片可能只盖住一部分窗口（露边），或盖到胶片边框上。",
                    MessageType.Warning);
            }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("自动检测白色窗口", GUILayout.Height(24f)))
            {
                profile.windowRect = new Rect(0f, 0f, 0f, 0f);
                EditorUtility.SetDirty(profile);
                pendingRecapture = false;
                Capture(true);
                Repaint();
            }

            if (GUILayout.Button(new GUIContent("复原默认", "从「原始设定」资产恢复底图与画幅。"), GUILayout.Height(24f)))
            {
                PhotoStudioDefaults defaults = defaultsAsset != null ? defaultsAsset : PhotoStudioIO.LoadOrCreateDefaults();
                profile.filmFrame = EnsureFrameReadable(defaults.frame);
                profile.windowRect = defaults.windowRect;
                EditorUtility.SetDirty(profile);
                pendingRecapture = false;
                Capture(true);
                Repaint();
            }

            EditorGUILayout.EndHorizontal();

            if (detected.width >= 8 && detected.height >= 8)
            {
                if (GUILayout.Button($"填入自动检测到的窗口（{detected.width} × {detected.height}）", GUILayout.Height(24f)))
                {
                    profile.windowRect = new Rect(detected.x, detected.y, detected.width, detected.height);
                    EditorUtility.SetDirty(profile);
                    pendingRecapture = false;
                    Capture(true);
                    Repaint();
                }
            }

            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("原始设定（只读）", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "默认值保存在 " + PhotoStudioIO.DefaultsPath + "。工具只读取它、不会改写；只有直接编辑该资产，才会改变「复原默认」的结果。",
                MessageType.Info);

            PhotoStudioDefaults asset = defaultsAsset != null ? defaultsAsset : PhotoStudioIO.LoadOrCreateDefaults();
            EditorGUI.BeginDisabledGroup(true);
            EditorGUILayout.ObjectField("原始设定资产", asset, typeof(PhotoStudioDefaults), false);
            EditorGUI.EndDisabledGroup();

            if (GUILayout.Button("选中原始设定资产（要改默认就改它）") && asset != null)
            {
                EditorGUIUtility.PingObject(asset);
                Selection.activeObject = asset;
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

            // 固定行高的提示行：不管有没有“待重拍”提示都占同样的高度。
            // 之前这里是 if (pendingRecapture) 才画，拖动滑杆的第一帧提示出现，面板里
            // 后面所有控件的 IMGUI 控件 ID 会后移；正在拖的那根滑杆的 hotControl 于是落到
            // 相邻控件上，鼠标一继续拖就把别人的值写掉了（表现为拖 StageRotation 时
            // FocalLength 等参数一起变）。提示行占位固定后 ID 不再抖动。
            string hint = string.Empty;
            if (pendingRecapture)
            {
                hint = autoCapture ? "参数已改，松开鼠标或按回车后重拍" : "参数已改（自动重拍已关闭）";
            }

            EditorGUILayout.LabelField(hint, EditorStyles.miniLabel, GUILayout.Height(16f));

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

            float maxWidth = Mathf.Min(position.width * 0.36f - 28f, 460f);
            float maxHeight = Mathf.Clamp(position.height - 240f, 320f, 560f);
            float aspect = preview.width / (float)Mathf.Max(1, preview.height);
            float width = maxWidth;
            float height = width / aspect;
            if (height > maxHeight)
            {
                height = maxHeight;
                width = height * aspect;
            }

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
                        profile.windowRect = new Rect(0f, 0f, 0f, 0f);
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

            if (parametersChanged)
            {
                parametersChanged = false;
                EditorUtility.SetDirty(profile);
                ScheduleCapture();
            }

            EditorGUILayout.EndScrollView();
        }

        /// <summary>
        /// 每个字段直接读/写 Profile 的公开字段，不再依赖 SerializedObject。
        /// 之前用共享的 SerializedObject，拖动一个滑杆会把整份缓存写回资产，
        /// 导致旁边的参数被一起改掉；现在一次编辑只写它自己那一个值。
        /// </summary>
        private void DrawField(string propertyName)
        {
            EditorGUI.BeginChangeCheck();

            switch (propertyName)
            {
                case "focalLength":
                    profile.focalLength = EditorGUILayout.FloatField(
                        new GUIContent("等效焦距", "全画幅 24mm 高换算；越大透视越平。"),
                        profile.focalLength);
                    break;

                case "elevation":
                    profile.elevation = EditorGUILayout.Slider(
                        new GUIContent("俯角", "90 = 正上方垂直俯拍。"),
                        profile.elevation, 0f, 90f);
                    break;

                case "azimuth":
                    profile.azimuth = EditorGUILayout.Slider(
                        new GUIContent("方位角", "0 = 从桌子正前方看，正值向左偏。"),
                        profile.azimuth, -180f, 180f);
                    break;

                case "roll":
                    profile.roll = EditorGUILayout.Slider(
                        new GUIContent("滚转", "模拟手持的轻微歪斜。"),
                        profile.roll, -15f, 15f);
                    break;

                case "fill":
                    profile.fill = EditorGUILayout.Slider(
                        new GUIContent("道具占比", "道具占窗口的比例，0.72 约等于留一圈边。"),
                        profile.fill, 0.4f, 0.98f);
                    break;

                case "propHeight":
                    profile.propHeight = EditorGUILayout.FloatField(
                        new GUIContent("基准高度（米）", "宽度按贴图纵横比自动算。"),
                        profile.propHeight);
                    break;

                case "propScale":
                    profile.propScale = EditorGUILayout.Slider(
                        new GUIContent("缩放", "只放大几何体，取景按基准尺寸，不会因为放大而出画。"),
                        profile.propScale, 0.2f, 4f);
                    break;

                case "propThickness":
                    profile.propThickness = EditorGUILayout.Slider(
                        new GUIContent("厚度（米）", "0.003 约等于一张硬卡。"),
                        profile.propThickness, 0.0005f, 0.02f);
                    break;

                case "propYaw":
                    profile.propYaw = EditorGUILayout.Slider(
                        new GUIContent("转角（度）", "绕桌面竖直轴转，只改朝向，不会扎进桌面。"),
                        profile.propYaw, -180f, 180f);
                    break;

                case "propOffset":
                    profile.propOffset = EditorGUILayout.Vector2Field(
                        new GUIContent("桌面偏移（米）", "X 左右、Y 前后，始终贴着桌面。"),
                        profile.propOffset);
                    break;

                case "alphaCutoff":
                    profile.alphaCutoff = EditorGUILayout.Slider(
                        new GUIContent("Alpha 阈值", "0.5 适合有抗锯齿边缘的贴图；调低会把图片外圈的灰边也算进轮廓。"),
                        profile.alphaCutoff, 0.2f, 0.8f);
                    break;

                case "gridWidth":
                    profile.gridWidth = EditorGUILayout.IntSlider(
                        new GUIContent("网格宽（0=自动）", "0 跟随贴图宽度；手动填建议 >= 24。"),
                        profile.gridWidth, 0, 512);
                    break;

                case "gridHeight":
                    profile.gridHeight = EditorGUILayout.IntSlider(
                        new GUIContent("网格高（0=自动）", "0 跟随贴图高度。"),
                        profile.gridHeight, 0, 512);
                    break;

                case "stageRotation":
                    profile.stageRotation = EditorGUILayout.Slider(
                        new GUIContent("台面旋转（度）", "台面和道具一起转，机位与灯光不动，影子方向会跟着变。"),
                        profile.stageRotation, -180f, 180f);
                    break;

                case "framingOffset":
                    profile.framingOffset = EditorGUILayout.Vector2Field(
                        new GUIContent("机位偏移（米）", "相机、灯光、道具一起平移，台面不动：取景和打光不变，只换背景。X 左右、Y 前后。"),
                        profile.framingOffset);
                    break;

                case "groundMaterial":
                    profile.groundMaterial = (Material)EditorGUILayout.ObjectField(
                        new GUIContent("台面材质", "默认用场景同一张木桌 M_Desk。"),
                        profile.groundMaterial, typeof(Material), false);
                    break;

                case "groundSize":
                    profile.groundSize = EditorGUILayout.FloatField(
                        new GUIContent("台面边长（米）", "要盖满画面，1.6 足够。"),
                        profile.groundSize);
                    break;

                case "ambientColor":
                    profile.ambientColor = EditorGUILayout.ColorField(
                        new GUIContent("环境光", "太亮会把阴影洗掉，0.04 左右即可。"),
                        profile.ambientColor);
                    break;

                case "clearColor":
                    profile.clearColor = EditorGUILayout.ColorField(
                        new GUIContent("清屏色", "画面外看不到，出问题时可据此判断渲染失败。"),
                        profile.clearColor);
                    break;

                case "keyColor":
                    profile.keyColor = EditorGUILayout.ColorField(
                        new GUIContent("主光颜色"),
                        profile.keyColor);
                    break;

                case "keyIntensity":
                    profile.keyIntensity = EditorGUILayout.FloatField(
                        new GUIContent("主光强度", "URP 物理单位，距离越远越暗。"),
                        profile.keyIntensity);
                    break;

                case "keyOffset":
                    profile.keyOffset = EditorGUILayout.Vector3Field(
                        new GUIContent("主光偏移（米）", "相对道具中心，决定影子方向。"),
                        profile.keyOffset);
                    break;

                case "keySpotAngle":
                    profile.keySpotAngle = EditorGUILayout.Slider(
                        new GUIContent("主光锥角（度）"),
                        profile.keySpotAngle, 20f, 170f);
                    break;

                case "fillIntensity":
                    profile.fillIntensity = EditorGUILayout.FloatField(
                        new GUIContent("补光强度", "避免暗部死黑。"),
                        profile.fillIntensity);
                    break;

                case "fillOffset":
                    profile.fillOffset = EditorGUILayout.Vector3Field(
                        new GUIContent("补光位置（米）"),
                        profile.fillOffset);
                    break;

                case "filmFrame":
                    profile.filmFrame = (Texture2D)EditorGUILayout.ObjectField(
                        new GUIContent("胶片框", "640x720，中间一块白色曝光窗。默认 胶片卡背.png。"),
                        profile.filmFrame, typeof(Texture2D), false);
                    break;

                case "windowRect":
                    profile.windowRect = EditorGUILayout.RectField(
                        new GUIContent("照片窗口（像素）", "左下原点；宽或高为 0 时自动检测中间的白色区域。"),
                        profile.windowRect);
                    break;

                case "outputFolder":
                    profile.outputFolder = EditorGUILayout.TextField(
                        new GUIContent("输出目录", "放在 Assets/Art 下。"),
                        profile.outputFolder);
                    break;

                case "exposure":
                    profile.exposure = EditorGUILayout.Slider(
                        new GUIContent("曝光"), profile.exposure, 0.2f, 3f);
                    break;

                case "contrast":
                    profile.contrast = EditorGUILayout.Slider(
                        new GUIContent("对比度"), profile.contrast, 0.5f, 2f);
                    break;

                case "grain":
                    profile.grain = EditorGUILayout.Slider(
                        new GUIContent("颗粒"), profile.grain, 0f, 0.4f);
                    break;

                case "vignette":
                    profile.vignette = EditorGUILayout.Slider(
                        new GUIContent("暗角"), profile.vignette, 0f, 1f);
                    break;

                case "blackLift":
                    profile.blackLift = EditorGUILayout.Slider(
                        new GUIContent("黑位抬升", "让暗部像旧照片一样发灰。"),
                        profile.blackLift, 0f, 0.4f);
                    break;

                case "blackAndWhite":
                    profile.blackAndWhite = EditorGUILayout.ToggleLeft(
                        new GUIContent("黑白档案风格", "关掉则保留道具本身的颜色。"),
                        profile.blackAndWhite);
                    break;
            }

            if (EditorGUI.EndChangeCheck())
            {
                parametersChanged = true;
            }
        }

        // ── 工具方法 ───────────────────────────────────────────────────

        /// <summary>底图必须可读才能合成；顺手把导入设置补上，并返回重新导入后的贴图。</summary>
        private static Texture2D EnsureFrameReadable(Texture2D texture)
        {
            if (texture == null)
            {
                return null;
            }

            string path = AssetDatabase.GetAssetPath(texture);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null || importer.isReadable)
            {
                return texture;
            }

            importer.isReadable = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.alphaIsTransparency = true;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>预览用：ResolveWindow 要读整张贴图，缓存到参数变化为止。</summary>
        private RectInt GetWindow(Texture2D frame)
        {
            Rect source = profile.windowRect;
            var rect = new Vector4(source.x, source.y, source.width, source.height);
            if (windowCacheFrame != frame || windowCacheRect != rect)
            {
                windowCache = PhotoFilmCompositor.ResolveWindow(profile, frame);
                windowCacheFrame = frame;
                windowCacheRect = rect;
            }

            return windowCache;
        }

        /// <summary>预览用：自动检测结果按底图缓存。</summary>
        private RectInt GetDetected(Texture2D frame)
        {
            if (frame == null)
            {
                return new RectInt(0, 0, 0, 0);
            }

            if (detectedCacheFrame != frame)
            {
                detectedCache = PhotoFilmCompositor.DetectWindow(frame);
                detectedCacheFrame = frame;
            }

            return detectedCache;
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
