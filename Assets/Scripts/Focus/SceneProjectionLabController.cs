using System.Collections.Generic;
using System.Globalization;
using CoolingGame.Runtime.Presentation;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 投影摆位测试工具。游戏里投影是真实的剪影板 + 独立投影光打光；
    /// 这个场景额外放一个能看到桌面之外的调试镜头，让设计师手动摆放剪影板和投影光。
    /// 草稿写 SceneProjectionLab.asset，只有点“应用到游戏”才会覆盖主场景使用的配置。
    /// </summary>
    public class SceneProjectionLabController : MonoBehaviour
    {
        [Header("引用（由 ProjectionLabSetup 自动接线）")]
        public SceneProjectionProfile profile;
        public SceneProjectionProfile gameProfile;
        public TableEnvironment environment;
        public SceneProjectionDirector director;
        public Camera tableCamera;
        public Camera debugCamera;

        private const float PanelWidth = 432f;
        private const float HandleRadius = 18f;
        private const float LightHandleRadius = 22f;
        private static readonly Color GameFrameColor = new Color(0.32f, 0.86f, 1f, 0.95f);

        private static readonly Color[] LayerColors =
        {
            new Color(0.40f, 0.84f, 1f, 1f),
            new Color(1f, 0.76f, 0.34f, 1f),
            new Color(0.62f, 0.92f, 0.45f, 1f),
            new Color(1f, 0.55f, 0.68f, 1f),
            new Color(0.78f, 0.65f, 1f, 1f),
            new Color(0.42f, 0.92f, 0.82f, 1f),
        };

        private enum DragKind
        {
            None,
            Light,
            Board,
        }

        private string _sceneId = "S00";
        private int _selectedLayer;
        private string _status = "";
        private bool _colorPickerOpen;
        private bool _copyFoldout = true;
        private bool _copyLight = true;
        private bool _copyBoards = true;
        private readonly Dictionary<string, bool> _copyTargets = new Dictionary<string, bool>();
        private int _numericFieldIndex;
        private string _numericFocusName;
        private string _numericEditText;
        private DragKind _dragKind;
        private int _dragLayer;
        private Vector3 _dragGrab;
        private float _dragPlaneY;

        private Rect _panelRect;
        private Vector2 _scroll;
        private Texture2D _panelBackground;
        private Material _lineMaterial;
        private GUIStyle _titleStyle;
        private GUIStyle _sectionStyle;
        private GUIStyle _hintStyle;
        private GUIStyle _smallStyle;
        private GUIStyle _worldLabelStyle;
        private readonly Vector3[] _gameFrame = new Vector3[4];
        private bool _gameFrameValid;
        private bool _sceneViewIsolated;
        private bool _autoSavePending;
        private float _autoSaveAt;
        private string _autoSaveNote = "自动保存已开启";

        private void Awake()
        {
            ResolveReferences();
        }

        private void Start()
        {
            ResolveReferences();
#if UNITY_EDITOR
            if (profile != null)
            {
                ProjectionSceneAssetLibrary.EnsureProfileFolders(profile, true);
            }
#endif
            ApplyPreview();
#if UNITY_EDITOR
            IsolatePlacementObjects();
#endif
        }

        private void Update()
        {
#if UNITY_EDITOR
            if (_autoSavePending && Time.realtimeSinceStartup >= _autoSaveAt)
            {
                SaveDraftNow(true);
            }
#endif
        }

        private void OnDestroy()
        {
#if UNITY_EDITOR
            FlushAutoSave();
            ExitPlacementIsolation();
#endif
            DestroyResource(_panelBackground);
            DestroyResource(_lineMaterial);
        }

        private void ResolveReferences()
        {
            if (director == null)
            {
                director = FindAnyObjectByType<SceneProjectionDirector>();
            }

            if (environment == null)
            {
                environment = FindAnyObjectByType<TableEnvironment>();
            }

            if (tableCamera == null)
            {
                GameObject cameraObject = GameObject.Find("Main Camera");
                if (cameraObject != null)
                {
                    tableCamera = cameraObject.GetComponent<Camera>();
                }
            }

            if (debugCamera == null)
            {
                foreach (Camera candidate in FindObjectsByType<Camera>(FindObjectsInactive.Exclude))
                {
                    if (candidate.name == "Projection Debug Camera")
                    {
                        debugCamera = candidate;
                        break;
                    }
                }
            }

            if (debugCamera == null)
            {
                debugCamera = FindAnyObjectByType<Camera>();
                if (debugCamera == tableCamera)
                {
                    debugCamera = null;
                }
            }

#if UNITY_EDITOR
            if (profile == null)
            {
                profile = UnityEditor.AssetDatabase.LoadAssetAtPath<SceneProjectionProfile>(
                    "Assets/Data/SceneProjectionLab.asset");
            }

            if (gameProfile == null)
            {
                gameProfile = UnityEditor.AssetDatabase.LoadAssetAtPath<SceneProjectionProfile>(
                    "Assets/Data/SceneProjectionProfile.asset");
            }
#endif

            if (profile != null && profile.FindScene(_sceneId) == null && profile.Scenes != null &&
                profile.Scenes.Count > 0)
            {
                _sceneId = profile.Scenes[0].SceneId;
                _selectedLayer = 0;
            }

        }

        private void EnsureResources()
        {
            if (_panelBackground == null)
            {
                _panelBackground = new Texture2D(1, 1, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                };
                _panelBackground.SetPixel(0, 0, new Color(0.035f, 0.045f, 0.065f, 0.96f));
                _panelBackground.Apply();
            }

            if (_lineMaterial == null)
            {
                Shader lineShader = Shader.Find("Hidden/Internal-Colored");
                if (lineShader != null)
                {
                    _lineMaterial = new Material(lineShader)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                    };
                    _lineMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    _lineMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    _lineMaterial.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                    _lineMaterial.SetInt("_ZWrite", 0);
                }
            }

        }

        private void EnsureGuiStyles()
        {
            if (_titleStyle != null)
            {
                return;
            }

            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 20,
                fontStyle = FontStyle.Bold,
            };
            _titleStyle.normal.textColor = new Color(0.95f, 0.97f, 1f, 1f);

            _sectionStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
            };
            _sectionStyle.normal.textColor = new Color(1f, 0.82f, 0.45f, 1f);

            _hintStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                wordWrap = true,
            };
            _hintStyle.normal.textColor = new Color(0.70f, 0.76f, 0.86f, 1f);

            _smallStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
            };
            _smallStyle.normal.textColor = new Color(0.82f, 0.86f, 0.94f, 1f);

            _worldLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
            };
        }

        private void OnGUI()
        {
            EnsureResources();
            EnsureGuiStyles();
            ResolveReferences();
            _numericFieldIndex = 0;
            _panelRect = new Rect(Screen.width - PanelWidth - 16f, 16f, PanelWidth, Screen.height - 32f);

            HandleWorldInput(Event.current);

            if (Event.current.type == EventType.Repaint)
            {
                DrawWorldOverlay();
                DrawWorldLabels();
            }

            DrawPanel();
        }

        private void DrawPanel()
        {
            GUI.DrawTexture(_panelRect, _panelBackground, ScaleMode.StretchToFill, true);
            GUILayout.BeginArea(new Rect(_panelRect.x + 12f, _panelRect.y + 10f, _panelRect.width - 24f,
                _panelRect.height - 20f));
            GUILayout.Label("投影摆位工作室", _titleStyle);
            GUILayout.Label("调试镜头能看到剪影板与光路；游戏里只留下真实阴影。", _hintStyle);
            GUILayout.Label("数值框可直接输入数字，回车或点击别处结束输入。", _hintStyle);
            GUILayout.Space(4f);

            if (profile == null || director == null || environment == null ||
                tableCamera == null || debugCamera == null)
            {
                GUILayout.Label("缺少引用：profile / director / environment / 两个相机。\n" +
                                "请通过 Tools/策划/场景投影/重建投影摆位测试场景 修复。", _hintStyle);
                GUILayout.EndArea();
                return;
            }

            _scroll = GUILayout.BeginScrollView(_scroll);
            DrawSceneSection();
            GUILayout.Space(6f);
            DrawLightSection();
            GUILayout.Space(6f);
            DrawLayerSection();
            GUILayout.Space(6f);
            DrawCopySection();
            GUILayout.Space(8f);
            DrawActionButtons();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawSceneSection()
        {
            GUILayout.Label("地点", _sectionStyle);
            GUILayout.BeginHorizontal();
            foreach (SceneProjectionProfile.SceneConfig scene in profile.Scenes)
            {
                Color previous = GUI.backgroundColor;
                GUI.backgroundColor = scene.SceneId == _sceneId
                    ? new Color(0.36f, 0.68f, 1f, 1f)
                    : Color.white;
                if (GUILayout.Button(scene.SceneId, GUILayout.Width(72f), GUILayout.Height(24f)))
                {
                    SelectScene(scene.SceneId);
                }

                GUI.backgroundColor = previous;
            }

            GUILayout.EndHorizontal();

            SceneProjectionProfile.SceneConfig current = profile.FindScene(_sceneId);
            if (current == null)
            {
                return;
            }

            GUILayout.Label(current.DisplayName + "  ·  剪影板 " + current.Layers.Count + " 层", _smallStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("查看投影资产目录", GUILayout.Height(26f)))
            {
                RevealSceneAssets(current);
            }

#if UNITY_EDITOR
            if (GUILayout.Button("隔离摆放", GUILayout.Width(84f), GUILayout.Height(26f)))
            {
                IsolatePlacementObjects();
            }

            if (GUILayout.Button("退出隔离", GUILayout.Width(84f), GUILayout.Height(26f)))
            {
                ExitPlacementIsolation();
            }
#endif

            GUILayout.EndHorizontal();
            string folder = ProjectionSceneAssetLibrary.ResolveFolder(current);
            GUILayout.Label("资产目录：" + folder + "（自动保存）", _hintStyle);
        }

        private void DrawLightSection()
        {
            SceneProjectionProfile.SceneConfig current = profile.FindScene(_sceneId);
            if (current == null)
            {
                return;
            }

            GUILayout.Label("投影光（独立光源，不改 KeyLight）", _sectionStyle);
            bool changed = false;

            GUILayout.Label("投影光类型", _hintStyle);
            int kindIndex = GUILayout.Toolbar(
                Mathf.Clamp((int)current.LightKind, 0, 2),
                new[] { "聚光灯", "点光源", "平行光" },
                GUILayout.Height(24f));
            if (kindIndex != (int)current.LightKind)
            {
                current.LightKind = (SceneProjectionProfile.ProjectionLightKind)kindIndex;
                changed = true;
            }

            bool isSpot = current.LightKind == SceneProjectionProfile.ProjectionLightKind.Spot;
            bool isPoint = current.LightKind == SceneProjectionProfile.ProjectionLightKind.Point;
            bool isDirectional = current.LightKind == SceneProjectionProfile.ProjectionLightKind.Directional;

            if (isDirectional)
            {
                GUILayout.Label("平行光：所有光线互相平行，方向 = 光位 → 瞄准点；光位只定方向、不代表距离。强度没有距离衰减，需比聚光灯调低。", _hintStyle);
            }
            else if (isPoint)
            {
                GUILayout.Label("点光源：向四周发光；瞄准点不参与照明。范围决定能照到多远。", _hintStyle);
            }

            changed |= Slider("光位 X", ref current.LightPosition.x, -6f, 0.5f, "0.00");
            changed |= Slider("光位 Y", ref current.LightPosition.y, 1.2f, 4.5f, "0.00");
            changed |= Slider("光位 Z", ref current.LightPosition.z, 0.4f, 4.5f, "0.00");
            if (isSpot || isDirectional)
            {
                changed |= Slider("瞄准 X", ref current.LightTarget.x, -1.6f, 1.6f, "0.00");
                changed |= Slider("瞄准 Z", ref current.LightTarget.z, -1.0f, 1.2f, "0.00");
            }

            changed |= ColorField("颜色", ref current.LightColor);
            changed |= Slider("强度", ref current.LightIntensity, 0f, 12f, "0.00");
            if (!isDirectional)
            {
                changed |= Slider("范围", ref current.LightRange, 2f, 15f, "0.0");
            }

            if (isSpot)
            {
                changed |= Slider("外角", ref current.SpotAngle, 8f, 140f, "0");
                changed |= Slider("内角", ref current.InnerSpotAngle, 1f, Mathf.Max(2f, current.SpotAngle - 1f), "0");
            }

            changed |= Slider("阴影强度", ref current.ShadowStrength, 0f, 1f, "0.00");
            GUILayout.Label("类型、光位、颜色等按地点自动保存；KeyLight 仍在地点灯光 Config 里调。", _hintStyle);
            if (changed)
            {
                MarkDirty();
                ApplyPreview();
            }
        }

        private void DrawLayerSection()
        {
            SceneProjectionProfile.SceneConfig current = profile.FindScene(_sceneId);
            if (current == null)
            {
                return;
            }

            GUILayout.Label("遮挡板（剪影板，竖直悬空）", _sectionStyle);
            GUILayout.Label("每块板用一张遮罩贴图决定影子形状；新板会自动选中。", _hintStyle);
            Color oldBackground = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.72f, 1f, 0.78f, 1f);
            if (GUILayout.Button("＋ 添加一块遮挡板", GUILayout.Height(28f)))
            {
                AddLayer(current);
            }

            GUI.backgroundColor = new Color(1f, 0.64f, 0.58f, 1f);
            GUI.enabled = current.Layers.Count > 0 &&
                          _selectedLayer >= 0 && _selectedLayer < current.Layers.Count;
            if (GUILayout.Button("－ 删除选中的遮挡板", GUILayout.Height(28f)))
            {
                DeleteLayer(current);
            }

            GUI.enabled = true;
            GUI.backgroundColor = oldBackground;

            for (int i = 0; i < current.Layers.Count; i++)
            {
                SceneProjectionProfile.Layer layer = current.Layers[i];
                if (layer == null)
                {
                    continue;
                }

                string suffix = layer.Hidden ? "  [隐藏]" : "";
                if (layer.Mask == null)
                {
                    suffix += "  [无遮罩]";
                }

                string label = LayerLetter(i) + "  " + layer.Label + suffix;
                bool selected = GUILayout.Toggle(i == _selectedLayer, label, "Button", GUILayout.Height(24f));
                if (selected && i != _selectedLayer)
                {
                    _selectedLayer = i;
                }
            }

            if (current.Layers.Count == 0 || _selectedLayer >= current.Layers.Count)
            {
                GUILayout.Label("这个地点还没有遮挡板。点上方“＋ 添加遮挡板”创建一块。", _hintStyle);
                return;
            }

            SceneProjectionProfile.Layer selectedLayer = current.Layers[_selectedLayer];
            if (selectedLayer == null)
            {
                return;
            }

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (selectedLayer.Mask != null)
            {
                GUILayout.Box(selectedLayer.Mask, GUILayout.Width(88f), GUILayout.Height(88f));
            }
            else
            {
                GUILayout.Box("无遮罩", GUILayout.Width(88f), GUILayout.Height(88f));
            }

            GUILayout.BeginVertical(GUILayout.Width(290f));
            GUILayout.Label(selectedLayer.Label, _smallStyle);
            GUILayout.Label(selectedLayer.Mask != null
                ? selectedLayer.Mask.width + " × " + selectedLayer.Mask.height
                : "没有遮罩贴图", _hintStyle);
            bool changed = false;
#if UNITY_EDITOR
            GUILayout.BeginHorizontal();
            string pickerLabel = selectedLayer.Mask != null ? "更换遮罩贴图…" : "选择遮罩贴图…";
            if (GUILayout.Button(pickerLabel, GUILayout.Height(26f)))
            {
                OpenMaskPicker(current, _selectedLayer);
            }

            if (selectedLayer.Mask != null &&
                GUILayout.Button("清除", GUILayout.Width(54f), GUILayout.Height(26f)))
            {
                selectedLayer.Mask = null;
                changed = true;
            }

            GUILayout.EndHorizontal();
#endif
            GUILayout.Space(2f);
            changed |= ToggleValue(ref selectedLayer.UseAlpha, "Alpha 透明抠图");
            changed |= ToggleValue(ref selectedLayer.WhiteIsOpaque, "白 = 遮光（灰度图）");
            changed |= ToggleValue(ref selectedLayer.Hidden, "隐藏这块板");
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            GUILayout.Space(5f);
            changed |= Slider("位置 X", ref selectedLayer.BoardPosition.x, -4.5f, 1.0f, "0.00");
            changed |= Slider("位置 Y", ref selectedLayer.BoardPosition.y, 0.1f, 2.4f, "0.00");
            changed |= Slider("位置 Z", ref selectedLayer.BoardPosition.z, 0.15f, 4.0f, "0.00");
            // 板宽/板高上限是原上限 2.2 的 4 倍。
            changed |= Slider("板宽", ref selectedLayer.BoardSize.x, 0.05f, 8.8f, "0.00");
            changed |= Slider("板高", ref selectedLayer.BoardSize.y, 0.05f, 8.8f, "0.00");
            changed |= Slider("朝向 ±°", ref selectedLayer.YawOffsetDegrees, -90f, 90f, "0.0");
            changed |= Slider("阈值", ref selectedLayer.Cutoff, 0.01f, 0.99f, "0.00");

            float minBottom = 0.02f;
            if (selectedLayer.BoardPosition.y - selectedLayer.BoardSize.y * 0.5f < minBottom)
            {
                selectedLayer.BoardSize.y -= minBottom - (selectedLayer.BoardPosition.y - selectedLayer.BoardSize.y * 0.5f);
                selectedLayer.BoardSize.y = Mathf.Max(0.05f, selectedLayer.BoardSize.y);
                changed = true;
            }

            GUILayout.Label("在调试画面里拖动剪影板或光源的彩色点即可移动；浅色影子是它在桌面上的实际落点。",
                _hintStyle);

            if (changed)
            {
                MarkDirty();
                ApplyPreview();
            }
        }

        private void AddLayer(SceneProjectionProfile.SceneConfig current)
        {
            if (current.Layers == null)
            {
                current.Layers = new List<SceneProjectionProfile.Layer>();
            }

            int ordinal = 1;
            while (HasLayerName(current, "新遮挡板 " + ordinal))
            {
                ordinal++;
            }

            int offset = current.Layers.Count % 3;
            SceneProjectionProfile.Layer layer = new SceneProjectionProfile.Layer
            {
                Label = "新遮挡板 " + ordinal,
                Mask = null,
                UseAlpha = false,
                WhiteIsOpaque = true,
                Cutoff = 0.5f,
                BoardPosition = new Vector3(
                    -1.72f + 0.12f * offset,
                    SceneProjectionProfile.DefaultBoardHeight,
                    1.30f + 0.05f * offset),
                BoardSize = new Vector2(0.5f, 0.5f),
                YawOffsetDegrees = 0f,
                Hidden = false,
            };

            current.Layers.Add(layer);
            _selectedLayer = current.Layers.Count - 1;
            _dragKind = DragKind.None;
            MarkDirty();
            ApplyPreview();
            _status = "已添加遮挡板，请在面板里选择它的遮罩贴图";
        }

        private void DeleteLayer(SceneProjectionProfile.SceneConfig current)
        {
            if (current.Layers == null || current.Layers.Count == 0 ||
                _selectedLayer < 0 || _selectedLayer >= current.Layers.Count)
            {
                return;
            }

            SceneProjectionProfile.Layer removed = current.Layers[_selectedLayer];
            string removedLabel = removed != null ? removed.Label : "未命名";
            current.Layers.RemoveAt(_selectedLayer);
            _selectedLayer = current.Layers.Count > 0
                ? Mathf.Clamp(_selectedLayer, 0, current.Layers.Count - 1)
                : 0;
            _dragKind = DragKind.None;
            MarkDirty();
            ApplyPreview();
            _status = "已删除遮挡板：" + removedLabel;
        }

#if UNITY_EDITOR
        private void OpenMaskPicker(SceneProjectionProfile.SceneConfig current, int layerIndex)
        {
            if (current == null || current.Layers == null ||
                layerIndex < 0 || layerIndex >= current.Layers.Count)
            {
                return;
            }

            SceneProjectionProfile.Layer layer = current.Layers[layerIndex];
            if (layer == null)
            {
                return;
            }

            string sceneId = current.SceneId;
            string targetLabel = current.DisplayName + " / " + layer.Label;
            ProjectionMaskPickerWindow.Open(
                targetLabel,
                layer.Mask,
                this,
                picked => ApplyPickedMask(sceneId, layerIndex, picked));
        }

        private void ApplyPickedMask(string sceneId, int layerIndex, Texture2D picked)
        {
            if (profile == null || picked == null)
            {
                return;
            }

            SceneProjectionProfile.SceneConfig scene = profile.FindScene(sceneId);
            if (scene == null || scene.Layers == null ||
                layerIndex < 0 || layerIndex >= scene.Layers.Count)
            {
                return;
            }

            SceneProjectionProfile.Layer layer = scene.Layers[layerIndex];
            if (layer == null)
            {
                return;
            }

            Texture2D sceneCopy = ProjectionSceneAssetLibrary.CopyMaskIntoScene(profile, scene, picked);
            if (sceneCopy == null)
            {
                _status = "设置遮罩失败：无法复制贴图 " + picked.name;
                return;
            }

            bool changed = layer.Mask != sceneCopy;
            layer.Mask = sceneCopy;
            if (changed)
            {
                MarkDirty();
            }

            if (sceneId == _sceneId)
            {
                ApplyPreview();
            }

            _status = sceneCopy != picked
                ? "已设置遮罩并复制到该地点资产目录：" + sceneCopy.name
                : "已设置遮挡板遮罩：" + sceneCopy.name;
        }
#endif

        private static bool HasLayerName(SceneProjectionProfile.SceneConfig current, string label)
        {
            if (current.Layers == null)
            {
                return false;
            }

            for (int i = 0; i < current.Layers.Count; i++)
            {
                if (current.Layers[i] != null && current.Layers[i].Label == label)
                {
                    return true;
                }
            }

            return false;
        }

        private void DrawCopySection()
        {
            GUILayout.Label("复用基准", _sectionStyle);
            Color previousBackground = GUI.backgroundColor;
            GUI.backgroundColor = _copyFoldout
                ? new Color(0.40f, 0.62f, 0.90f, 1f)
                : Color.white;
            if (GUILayout.Button(_copyFoldout ? "▾ 应用到其他地点" : "▸ 应用到其他地点", GUILayout.Height(26f)))
            {
                _copyFoldout = !_copyFoldout;
            }

            GUI.backgroundColor = previousBackground;
            if (!_copyFoldout)
            {
                return;
            }

            SceneProjectionProfile.SceneConfig source = profile.FindScene(_sceneId);
            if (source == null)
            {
                return;
            }

            GUILayout.Label("把 " + source.SceneId + " " + source.DisplayName + " 的基准复制到：", _smallStyle);
            int targetCount = 0;
            foreach (SceneProjectionProfile.SceneConfig scene in profile.Scenes)
            {
                if (scene == null || scene.SceneId == _sceneId)
                {
                    continue;
                }

                bool selected = IsCopyTargetSelected(scene.SceneId);
                bool next = GUILayout.Toggle(selected, "  " + scene.SceneId + "  " + scene.DisplayName);
                if (next != selected)
                {
                    _copyTargets[scene.SceneId] = next;
                    selected = next;
                }

                if (selected)
                {
                    targetCount++;
                }
            }

            _copyLight = GUILayout.Toggle(_copyLight, "复制投影光（类型、位置、瞄准、角度、颜色、强度、阴影）");
            _copyBoards = GUILayout.Toggle(_copyBoards, "复制遮挡板（贴图、位置、尺寸、朝向、阈值）");

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("全选", GUILayout.Height(24f)))
            {
                SetAllCopyTargets(source, true);
            }

            if (GUILayout.Button("清空", GUILayout.Height(24f)))
            {
                SetAllCopyTargets(source, false);
            }

            GUILayout.EndHorizontal();

            GUI.enabled = targetCount > 0 && (_copyLight || _copyBoards);
            GUI.backgroundColor = new Color(0.72f, 1f, 0.78f, 1f);
            if (GUILayout.Button("应用到所选地点（" + targetCount + " 个，草稿）", GUILayout.Height(30f)))
            {
                ApplyBaselineToOtherScenes(source);
            }

            GUI.backgroundColor = previousBackground;
            GUI.enabled = true;
            GUILayout.Label("只改草稿；草稿会自动保存，确认后再点“应用到游戏”。", _hintStyle);
        }

        private bool IsCopyTargetSelected(string sceneId)
        {
            return !_copyTargets.TryGetValue(sceneId, out bool selected) || selected;
        }

        private void SetAllCopyTargets(SceneProjectionProfile.SceneConfig source, bool selected)
        {
            if (profile == null || profile.Scenes == null || source == null)
            {
                return;
            }

            foreach (SceneProjectionProfile.SceneConfig scene in profile.Scenes)
            {
                if (scene != null && scene.SceneId != source.SceneId)
                {
                    _copyTargets[scene.SceneId] = selected;
                }
            }
        }

        private void ApplyBaselineToOtherScenes(SceneProjectionProfile.SceneConfig source)
        {
            if (profile == null || profile.Scenes == null || source == null)
            {
                return;
            }

            if (!_copyLight && !_copyBoards)
            {
                _status = "请至少勾选一项要复制的内容";
                return;
            }

            List<string> copiedTo = new List<string>();
            foreach (SceneProjectionProfile.SceneConfig target in profile.Scenes)
            {
                if (target == null || target.SceneId == source.SceneId ||
                    !IsCopyTargetSelected(target.SceneId))
                {
                    continue;
                }

                if (_copyLight)
                {
                    target.LightKind = source.LightKind;
                    target.LightPosition = source.LightPosition;
                    target.LightTarget = source.LightTarget;
                    target.LightColor = source.LightColor;
                    target.LightIntensity = source.LightIntensity;
                    target.LightRange = source.LightRange;
                    target.SpotAngle = source.SpotAngle;
                    target.InnerSpotAngle = source.InnerSpotAngle;
                    target.ShadowStrength = source.ShadowStrength;
                }

                if (_copyBoards)
                {
                    target.Layers = CloneLayers(source.Layers);
#if UNITY_EDITOR
                    ProjectionSceneAssetLibrary.EnsureSceneAssets(profile, target, true);
#endif
                }

                copiedTo.Add(target.SceneId);
            }

            if (copiedTo.Count == 0)
            {
                _status = "请先勾选至少一个目标地点";
                return;
            }

            MarkDirty();
            _status = "已把 " + source.SceneId + " 基准复制到 " +
                      string.Join("、", copiedTo) + "（草稿会自动保存，应用游戏请点“应用到游戏”）";
        }

        private static List<SceneProjectionProfile.Layer> CloneLayers(List<SceneProjectionProfile.Layer> source)
        {
            List<SceneProjectionProfile.Layer> layers = new List<SceneProjectionProfile.Layer>();
            if (source == null)
            {
                return layers;
            }

            foreach (SceneProjectionProfile.Layer layer in source)
            {
                if (layer == null)
                {
                    continue;
                }

                layers.Add(new SceneProjectionProfile.Layer
                {
                    Label = layer.Label,
                    Mask = layer.Mask,
                    UseAlpha = layer.UseAlpha,
                    WhiteIsOpaque = layer.WhiteIsOpaque,
                    Cutoff = layer.Cutoff,
                    BoardPosition = layer.BoardPosition,
                    BoardSize = layer.BoardSize,
                    YawOffsetDegrees = layer.YawOffsetDegrees,
                    Hidden = layer.Hidden,
                });
            }

            return layers;
        }

        private void DrawActionButtons()
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("立即保存", GUILayout.Height(28f)))
            {
                SaveDraft();
            }

            if (GUILayout.Button("刷新预览", GUILayout.Height(28f)))
            {
                ApplyPreview();
                _status = "预览已按当前草稿刷新";
            }

            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("应用到游戏", GUILayout.Height(28f)))
            {
                ApplyDraftToGame();
            }

            if (GUILayout.Button("从游戏恢复", GUILayout.Height(28f)))
            {
                RestoreDraftFromGame();
            }

            GUILayout.EndHorizontal();
            GUILayout.Label("草稿自动写入 SceneProjectionLab.asset；应用到游戏才覆盖 SceneProjectionProfile.asset。",
                _hintStyle);
            GUILayout.Label(_autoSaveNote, _hintStyle);
            if (!string.IsNullOrEmpty(_status))
            {
                GUILayout.Label(_status, _smallStyle);
            }
        }

        private bool Slider(string label, ref float value, float min, float max, string format)
        {
            string controlName = "SceneProjectionNumber_" + _numericFieldIndex;
            _numericFieldIndex++;

            bool changed = false;
            bool focused = GUI.GetNameOfFocusedControl() == controlName;
            if (focused && _numericFocusName != controlName)
            {
                _numericFocusName = controlName;
                _numericEditText = value.ToString(format, CultureInfo.InvariantCulture);
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(64f));
            float next = GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(210f));
            string shown = focused
                ? _numericEditText
                : value.ToString(format, CultureInfo.InvariantCulture);
            GUI.SetNextControlName(controlName);
            string edited = GUILayout.TextField(shown, GUILayout.Width(72f));
            GUILayout.EndHorizontal();

            if (Mathf.Abs(next - value) >= 0.00001f)
            {
                value = next;
                if (focused)
                {
                    _numericEditText = next.ToString(format, CultureInfo.InvariantCulture);
                }

                changed = true;
            }

            if (GUI.GetNameOfFocusedControl() == controlName)
            {
                _numericFocusName = controlName;
                _numericEditText = edited;
                if (Event.current.type == EventType.KeyDown)
                {
                    if (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter)
                    {
                        GUI.FocusControl(null);
                        Event.current.Use();
                    }
                    else if (Event.current.keyCode == KeyCode.Escape)
                    {
                        _numericEditText = value.ToString(format, CultureInfo.InvariantCulture);
                        GUI.FocusControl(null);
                        Event.current.Use();
                    }
                }

                string normalized = edited.Trim()
                    .Replace('，', '.')
                    .Replace(',', '.')
                    .Replace('。', '.')
                    .Replace('－', '-');
                if (float.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) &&
                    !float.IsNaN(parsed) &&
                    !float.IsInfinity(parsed))
                {
                    float clamped = Mathf.Clamp(parsed, min, max);
                    if (Mathf.Abs(clamped - value) >= 0.00001f)
                    {
                        value = clamped;
                        changed = true;
                    }
                }
            }
            else if (_numericFocusName == controlName)
            {
                _numericFocusName = null;
            }

            return changed;
        }

        private bool ColorField(string label, ref Color value)
        {
            bool changed = false;
            Color swatch = value;
            swatch.a = 1f;

            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(64f));
            Rect swatchRect = GUILayoutUtility.GetRect(222f, 24f);
            Color oldColor = GUI.color;
            GUI.color = swatch;
            GUI.DrawTexture(swatchRect, Texture2D.whiteTexture);
            GUI.color = oldColor;

            // 用一张无背景的按钮盖在色块上，点击即可展开/收起颜色面板。
            if (GUI.Button(swatchRect, GUIContent.none, GUIStyle.none))
            {
                _colorPickerOpen = !_colorPickerOpen;
            }

            GUIStyle hexStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 11,
                fontStyle = FontStyle.Bold,
            };
            float luminance = swatch.r * 0.299f + swatch.g * 0.587f + swatch.b * 0.114f;
            hexStyle.normal.textColor = luminance > 0.55f
                ? new Color(0.05f, 0.05f, 0.05f, 1f)
                : Color.white;
            GUI.Label(swatchRect, (_colorPickerOpen ? "▾ " : "▸ ") + "#" + ColorUtility.ToHtmlStringRGB(value), hexStyle);
            GUILayout.EndHorizontal();

            if (!_colorPickerOpen)
            {
                return false;
            }

            changed |= Slider("红 R", ref value.r, 0f, 2f, "0.00");
            changed |= Slider("绿 G", ref value.g, 0f, 2f, "0.00");
            changed |= Slider("蓝 B", ref value.b, 0f, 2f, "0.00");
            GUILayout.BeginHorizontal();
            GUILayout.Label("常用色", GUILayout.Width(64f));
            if (GUILayout.Button("暖白"))
            {
                value = new Color(1f, 0.93f, 0.82f, 1f);
                changed = true;
            }

            if (GUILayout.Button("中性白"))
            {
                value = new Color(1f, 1f, 1f, 1f);
                changed = true;
            }

            if (GUILayout.Button("冷白"))
            {
                value = new Color(0.86f, 0.92f, 1f, 1f);
                changed = true;
            }

            GUILayout.EndHorizontal();
            GUILayout.Label("改色会立刻刷新投影；点上方色块可收起。", _hintStyle);
            value.a = 1f;
            return changed;
        }

        private static bool ToggleValue(ref bool value, string label)
        {
            bool next = GUILayout.Toggle(value, label);
            if (next == value)
            {
                return false;
            }

            value = next;
            return true;
        }

        private static string LayerLetter(int index)
        {
            return index >= 0 && index < 26 ? ((char)('A' + index)).ToString() : (index + 1).ToString();
        }

        private Color ColorForLayer(int index)
        {
            return LayerColors[index % LayerColors.Length];
        }

        private void SelectScene(string sceneId)
        {
            if (profile == null || profile.FindScene(sceneId) == null)
            {
                return;
            }

            if (_sceneId == sceneId)
            {
#if UNITY_EDITOR
                IsolatePlacementObjects();
#endif
                return;
            }

            FlushAutoSave();
            _sceneId = sceneId;
            _selectedLayer = 0;
            _status = "";
            ApplyPreview();
#if UNITY_EDITOR
            IsolatePlacementObjects();
#endif
        }

        private void ApplyPreview()
        {
            if (profile == null || environment == null)
            {
                return;
            }

            SceneProjectionProfile.SceneConfig current = profile.FindScene(_sceneId);
            if (current == null)
            {
                return;
            }

            environment.ApplyById(_sceneId);
            if (director != null)
            {
                // 调试相机需要看到剪影板本身；正式场景里 director 默认只投影、不显示板子。
                director.PreviewBoardsVisible = true;
                director.Configure(profile, director.ProjectionLight, environment);
                director.RebuildForScene(_sceneId);
            }
        }

        private void MarkDirty()
        {
#if UNITY_EDITOR
            if (profile != null)
            {
                UnityEditor.EditorUtility.SetDirty(profile);
                _autoSavePending = true;
                _autoSaveAt = Time.realtimeSinceStartup + 0.35f;
            }
#endif
        }

        private void SaveDraft()
        {
            SaveDraftNow(false);
        }

        private void SaveDraftNow(bool automatic)
        {
#if UNITY_EDITOR
            if (profile == null)
            {
                return;
            }

            UnityEditor.EditorUtility.SetDirty(profile);
            UnityEditor.AssetDatabase.SaveAssets();
            _autoSavePending = false;
            _autoSaveAt = 0f;
            string path = UnityEditor.AssetDatabase.GetAssetPath(profile);
            string time = System.DateTime.Now.ToString("HH:mm:ss");
            if (automatic)
            {
                _autoSaveNote = "已自动保存 " + time;
            }
            else
            {
                _status = "草稿已保存：" + path;
                _autoSaveNote = "已保存 " + time;
            }
#else
            _status = "保存草稿只在 Unity 编辑器中可用";
#endif
        }

        private void FlushAutoSave()
        {
#if UNITY_EDITOR
            if (_autoSavePending)
            {
                SaveDraftNow(true);
            }
#endif
        }

        private void RevealSceneAssets(SceneProjectionProfile.SceneConfig current)
        {
#if UNITY_EDITOR
            if (current == null)
            {
                return;
            }

            string folder = ProjectionSceneAssetLibrary.EnsureSceneAssets(profile, current, true);
            SaveDraftNow(false);
            ProjectionSceneAssetLibrary.RevealFolder(folder);
            _status = "投影资产目录：" + folder + "（" + current.Layers.Count + " 块剪影板）";
#endif
        }

#if UNITY_EDITOR
        private void IsolatePlacementObjects()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            UnityEditor.SceneVisibilityManager manager = UnityEditor.SceneVisibilityManager.instance;
            manager.ExitIsolation();
            string[] candidates =
            {
                "Desk", "Projection Light", "Scene Projection", "Projection Studio", "Projection Debug Camera"
            };

            List<GameObject> targets = new List<GameObject>();
            for (int i = 0; i < candidates.Length; i++)
            {
                GameObject found = GameObject.Find(candidates[i]);
                if (found == null)
                {
                    continue;
                }

                targets.Add(found);
                if (found.name == "Scene Projection")
                {
                    foreach (Transform child in found.GetComponentsInChildren<Transform>(true))
                    {
                        if (child != null && child.gameObject != found)
                        {
                            targets.Add(child.gameObject);
                        }
                    }
                }
            }

            if (targets.Count == 0)
            {
                _status = "场景里没有可隔离的摆放对象";
                return;
            }

            manager.Isolate(targets.ToArray(), true);
            _sceneViewIsolated = true;
            _status = "已隔离摆放对象（仅 Scene 视图显示光源与剪影板）";
        }

        private void ExitPlacementIsolation()
        {
            if (!_sceneViewIsolated)
            {
                return;
            }

            UnityEditor.SceneVisibilityManager.instance.ExitIsolation();
            _sceneViewIsolated = false;
            _status = "已退出摆放对象隔离";
        }
#endif

        private void ApplyDraftToGame()
        {
#if UNITY_EDITOR
            if (profile == null || gameProfile == null)
            {
                _status = "缺少游戏配置，无法应用";
                return;
            }

            CopyProfile(profile, gameProfile);
            UnityEditor.EditorUtility.SetDirty(gameProfile);
            UnityEditor.AssetDatabase.SaveAssets();
            _status = "已应用到游戏配置：" + UnityEditor.AssetDatabase.GetAssetPath(gameProfile);
#else
            _status = "应用到游戏只在 Unity 编辑器中可用";
#endif
        }

        private void RestoreDraftFromGame()
        {
#if UNITY_EDITOR
            if (profile == null)
            {
                return;
            }

            SceneProjectionProfile source = gameProfile;
            if (source == null)
            {
                source = UnityEditor.AssetDatabase.LoadAssetAtPath<SceneProjectionProfile>(
                    "Assets/Data/SceneProjectionProfile.asset");
                gameProfile = source;
            }

            if (source == null)
            {
                _status = "找不到游戏配置";
                return;
            }

            CopyProfile(source, profile);
            UnityEditor.EditorUtility.SetDirty(profile);
            UnityEditor.AssetDatabase.SaveAssets();
            _selectedLayer = 0;
            ApplyPreview();
            _status = "已用游戏配置覆盖草稿";
#else
            _status = "从游戏恢复只在 Unity 编辑器中可用";
#endif
        }

        private static void CopyProfile(SceneProjectionProfile source, SceneProjectionProfile target)
        {
            target.LayoutVersion = source.LayoutVersion;
            target.CutoutMaterial = source.CutoutMaterial;
            if (target.Scenes == null)
            {
                target.Scenes = new List<SceneProjectionProfile.SceneConfig>();
            }

            target.Scenes.Clear();
            foreach (SceneProjectionProfile.SceneConfig scene in source.Scenes)
            {
                if (scene == null)
                {
                    continue;
                }

                SceneProjectionProfile.SceneConfig copy = new SceneProjectionProfile.SceneConfig
                {
                    SceneId = scene.SceneId,
                    DisplayName = scene.DisplayName,
                    AssetFolder = scene.AssetFolder,
                    LightKind = scene.LightKind,
                    LightPosition = scene.LightPosition,
                    LightTarget = scene.LightTarget,
                    LightColor = scene.LightColor,
                    LightIntensity = scene.LightIntensity,
                    LightRange = scene.LightRange,
                    SpotAngle = scene.SpotAngle,
                    InnerSpotAngle = scene.InnerSpotAngle,
                    ShadowStrength = scene.ShadowStrength,
                    Layers = new List<SceneProjectionProfile.Layer>(),
                };

                if (scene.Layers != null)
                {
                    foreach (SceneProjectionProfile.Layer layer in scene.Layers)
                    {
                        if (layer == null)
                        {
                            continue;
                        }

                        copy.Layers.Add(new SceneProjectionProfile.Layer
                        {
                            Label = layer.Label,
                            Mask = layer.Mask,
                            UseAlpha = layer.UseAlpha,
                            WhiteIsOpaque = layer.WhiteIsOpaque,
                            Cutoff = layer.Cutoff,
                            BoardPosition = layer.BoardPosition,
                            BoardSize = layer.BoardSize,
                            YawOffsetDegrees = layer.YawOffsetDegrees,
                            Hidden = layer.Hidden,
                        });
                    }
                }

                target.Scenes.Add(copy);
            }
        }

        private void DrawWorldOverlay()
        {
            if (_lineMaterial == null || debugCamera == null)
            {
                return;
            }

            SceneProjectionProfile.SceneConfig current = profile != null ? profile.FindScene(_sceneId) : null;
            if (current == null)
            {
                return;
            }

            _gameFrameValid = ComputeGameFrame(_gameFrame);

            Matrix4x4 previousMatrix = GUI.matrix;
            _lineMaterial.SetPass(0);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0f, Screen.width, Screen.height, 0f);
            GL.Begin(GL.QUADS);

            if (current.Layers != null)
            {
                for (int i = 0; i < current.Layers.Count; i++)
                {
                    SceneProjectionProfile.Layer layer = current.Layers[i];
                    if (layer == null || layer.Hidden)
                    {
                        continue;
                    }

                    Color color = ColorForLayer(i);
                    if (TryProjectBoard(current, layer, out Vector3[] footprint))
                    {
                        Color fill = color;
                        fill.a = i == _selectedLayer ? 0.30f : 0.16f;
                        DrawFilledPolygon(footprint, fill);
                        DrawPolygonOutline(footprint, color, i == _selectedLayer ? 2.4f : 1.2f);
                    }

                    Vector2 handle = WorldToGui(layer.BoardPosition);
                    float size = i == _selectedLayer ? 9f : 7f;
                    DrawFilledSquare(handle, size, color);
                    DrawSquareOutline(handle, size + 2f, i == _selectedLayer ? Color.white : color, 1.5f);
                    if (current.LightKind == SceneProjectionProfile.ProjectionLightKind.Directional)
                    {
                        // 平行光：给每块板画一条和光线同方向的短线，终点落在桌面上的投影中心。
                        Vector3 ray = current.LightTarget - current.LightPosition;
                        if (ray.y < -0.001f)
                        {
                            Vector3 shadowCenter = layer.BoardPosition + ray * (-layer.BoardPosition.y / ray.y);
                            shadowCenter.y = 0f;
                            DrawLine(WorldToGui(layer.BoardPosition), WorldToGui(shadowCenter),
                                new Color(1f, 0.80f, 0.38f, 0.45f), 1f);
                        }
                    }
                    else
                    {
                        Vector2 light = WorldToGui(current.LightPosition);
                        DrawLine(WorldToGui(layer.BoardPosition), light, new Color(1f, 0.80f, 0.38f, 0.45f), 1f);
                    }
                }
            }

            Vector2 lightHandle = WorldToGui(current.LightPosition);
            DrawLightMarker(lightHandle, _dragKind == DragKind.Light);

            if (_gameFrameValid)
            {
                DrawFilledPolygon(_gameFrame, new Color(0.20f, 0.55f, 0.75f, 0.07f));
                DrawPolygonOutline(_gameFrame, GameFrameColor, 2.6f);
                DrawGameFrameCorners(_gameFrame, GameFrameColor);
            }

            GL.End();
            GL.PopMatrix();
            GUI.matrix = previousMatrix;
        }

        private void DrawWorldLabels()
        {
            SceneProjectionProfile.SceneConfig current = profile != null ? profile.FindScene(_sceneId) : null;
            if (current == null || debugCamera == null)
            {
                return;
            }

            WorldLabel(new Vector2(24f, 30f), "调试镜头（能看到剪影板与光路）", new Color(0.86f, 0.90f, 1f, 1f));

            string lightLabelText;
            switch (current.LightKind)
            {
                case SceneProjectionProfile.ProjectionLightKind.Point:
                    lightLabelText = "投影光（点光源，拖动）";
                    break;
                case SceneProjectionProfile.ProjectionLightKind.Directional:
                    lightLabelText = "投影光（平行光，拖动改方向）";
                    break;
                default:
                    lightLabelText = "投影光（聚光灯，拖动）";
                    break;
            }

            Vector2 lightLabel = WorldToGui(current.LightPosition) + new Vector2(14f, -14f);
            WorldLabel(lightLabel, lightLabelText, new Color(1f, 0.82f, 0.40f, 1f));

            if (current.Layers != null)
            {
                for (int i = 0; i < current.Layers.Count; i++)
                {
                    SceneProjectionProfile.Layer layer = current.Layers[i];
                    if (layer == null || layer.Hidden)
                    {
                        continue;
                    }

                    Vector2 handle = WorldToGui(layer.BoardPosition) + new Vector2(12f, -10f);
                    Color color = i == _selectedLayer ? Color.white : ColorForLayer(i);
                    WorldLabel(handle, LayerLetter(i) + " " + layer.Label + (i == _selectedLayer ? "  ◀" : ""), color);
                }
            }

            if (_gameFrameValid)
            {
                Vector2 frameTopLeft = WorldToGui(_gameFrame[0]) + new Vector2(8f, -10f);
                WorldLabel(frameTopLeft, "游戏实际镜头范围", GameFrameColor);
            }
        }

        private void HandleWorldInput(Event current)
        {
            if (current == null || debugCamera == null || profile == null)
            {
                return;
            }

            if (_dragKind != DragKind.None)
            {
                if (current.type == EventType.MouseUp)
                {
                    _dragKind = DragKind.None;
                    current.Use();
                    return;
                }

                if (current.type == EventType.MouseDrag)
                {
                    if (!TryGuiToPlane(current.mousePosition, _dragPlaneY, out Vector3 world))
                    {
                        return;
                    }

                    SceneProjectionProfile.SceneConfig config = profile.FindScene(_sceneId);
                    if (config == null)
                    {
                        return;
                    }

                    Vector3 target = world + _dragGrab;
                    if (_dragKind == DragKind.Light)
                    {
                        config.LightPosition = new Vector3(
                            Mathf.Clamp(target.x, -6f, 0.5f),
                            config.LightPosition.y,
                            Mathf.Clamp(target.z, 0.4f, 4.5f));
                    }
                    else if (config.Layers != null && _dragLayer >= 0 && _dragLayer < config.Layers.Count)
                    {
                        SceneProjectionProfile.Layer layer = config.Layers[_dragLayer];
                        layer.BoardPosition = new Vector3(
                            Mathf.Clamp(target.x, -4.5f, 1.0f),
                            layer.BoardPosition.y,
                            Mathf.Clamp(target.z, 0.15f, 4.0f));
                    }

                    MarkDirty();
                    ApplyPreview();
                    current.Use();
                }

                return;
            }

            if (current.type != EventType.MouseDown || current.button != 0)
            {
                return;
            }

            if (_panelRect.Contains(current.mousePosition))
            {
                return;
            }

            SceneProjectionProfile.SceneConfig scene = profile.FindScene(_sceneId);
            if (scene == null)
            {
                return;
            }

            Vector2 mouse = current.mousePosition;
            for (int i = scene.Layers.Count - 1; i >= 0; i--)
            {
                SceneProjectionProfile.Layer layer = scene.Layers[i];
                if (layer == null || layer.Hidden)
                {
                    continue;
                }

                if (Vector2.Distance(mouse, WorldToGui(layer.BoardPosition)) <= HandleRadius)
                {
                    if (TryGuiToPlane(mouse, layer.BoardPosition.y, out Vector3 boardWorld))
                    {
                        _dragKind = DragKind.Board;
                        _dragLayer = i;
                        _dragPlaneY = layer.BoardPosition.y;
                        _dragGrab = layer.BoardPosition - boardWorld;
                        _selectedLayer = i;
                        current.Use();
                        return;
                    }
                }
            }

            if (Vector2.Distance(mouse, WorldToGui(scene.LightPosition)) <= LightHandleRadius &&
                TryGuiToPlane(mouse, scene.LightPosition.y, out Vector3 lightWorld))
            {
                _dragKind = DragKind.Light;
                _dragPlaneY = scene.LightPosition.y;
                _dragGrab = scene.LightPosition - lightWorld;
                current.Use();
            }
        }

        private bool TryGuiToPlane(Vector2 guiPosition, float planeY, out Vector3 world)
        {
            world = Vector3.zero;
            if (debugCamera == null)
            {
                return false;
            }

            Ray ray = debugCamera.ScreenPointToRay(new Vector3(guiPosition.x, Screen.height - guiPosition.y, 0f));
            Plane plane = new Plane(Vector3.up, new Vector3(0f, planeY, 0f));
            if (!plane.Raycast(ray, out float enter))
            {
                return false;
            }

            world = ray.GetPoint(enter);
            return true;
        }

        private bool ComputeGameFrame(Vector3[] result)
        {
            if (tableCamera == null)
            {
                return false;
            }

            Plane plane = new Plane(Vector3.up, Vector3.zero);
            Vector2[] viewport = { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            for (int i = 0; i < viewport.Length; i++)
            {
                Ray ray = tableCamera.ViewportPointToRay(new Vector3(viewport[i].x, viewport[i].y, 0f));
                if (!plane.Raycast(ray, out float enter))
                {
                    return false;
                }

                result[i] = ray.GetPoint(enter);
            }

            return true;
        }

        private bool TryProjectBoard(SceneProjectionProfile.SceneConfig scene, SceneProjectionProfile.Layer layer,
            out Vector3[] footprint)
        {
            footprint = new Vector3[4];
            float lightY = scene.LightPosition.y;
            float boardY = layer.BoardPosition.y;
            if (boardY <= 0.01f)
            {
                return false;
            }

            bool isDirectional = scene.LightKind == SceneProjectionProfile.ProjectionLightKind.Directional;
            Vector3 rayDirection = scene.LightTarget - scene.LightPosition;
            if (isDirectional)
            {
                if (rayDirection.y >= -0.001f)
                {
                    return false;
                }
            }
            else if (boardY >= lightY - 0.01f)
            {
                return false;
            }

            float t = 1f - boardY / lightY;
            float s = isDirectional ? 0f : t / (1f - t);
            if (!isDirectional && (t <= 0.001f || t >= 0.999f))
            {
                return false;
            }

            Vector3 toLight = isDirectional
                ? -rayDirection
                : scene.LightPosition - layer.BoardPosition;
            toLight.y = 0f;
            if (toLight.sqrMagnitude < 0.0001f)
            {
                toLight = Vector3.back;
            }

            Quaternion rotation = Quaternion.LookRotation(toLight.normalized, Vector3.up) *
                                  Quaternion.Euler(0f, layer.YawOffsetDegrees, 0f);
            Vector3 halfRight = rotation * Vector3.right * (layer.BoardSize.x * 0.5f);
            Vector3 halfUp = Vector3.up * (layer.BoardSize.y * 0.5f);
            Vector3 center = layer.BoardPosition;

            Vector3[] corners =
            {
                center - halfRight + halfUp,
                center + halfRight + halfUp,
                center + halfRight - halfUp,
                center - halfRight - halfUp,
            };

            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = corners[i];
                Vector3 point;
                if (isDirectional)
                {
                    float distance = -corner.y / rayDirection.y;
                    if (distance <= 0f)
                    {
                        return false;
                    }

                    point = corner + rayDirection * distance;
                }
                else
                {
                    point = corner + (corner - scene.LightPosition) * s;
                }

                point.y = 0f;
                footprint[i] = point;
            }

            return true;
        }

        private Vector2 WorldToGui(Vector3 world)
        {
            Vector3 screen = debugCamera.WorldToScreenPoint(world);
            return new Vector2(screen.x, Screen.height - screen.y);
        }

        private void WorldLabel(Vector2 position, string text, Color color)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            Rect rect = new Rect(position.x - 2f, position.y - 18f, 280f, 20f);
            if (rect.Overlaps(_panelRect))
            {
                return;
            }

            Color previous = GUI.contentColor;
            GUI.contentColor = new Color(0f, 0f, 0f, 0.82f);
            GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), text, _worldLabelStyle);
            GUI.contentColor = color;
            GUI.Label(rect, text, _worldLabelStyle);
            GUI.contentColor = previous;
        }

        // ---- 轻量 GL 绘制：全部是屏幕空间像素坐标 ----

        private static void DrawLine(Vector2 a, Vector2 b, Color color, float width)
        {
            Vector2 direction = b - a;
            if (direction.sqrMagnitude < 0.0001f)
            {
                return;
            }

            Vector2 normal = new Vector2(-direction.y, direction.x).normalized * (width * 0.5f);
            Color vertex = color;
            vertex.a = color.a;
            GL.Color(vertex);
            GL.Vertex(a - normal);
            GL.Vertex(a + normal);
            GL.Vertex(b + normal);
            GL.Vertex(b - normal);
        }

        private void DrawFilledSquare(Vector2 center, float halfSize, Color color)
        {
            GL.Color(color);
            GL.Vertex(new Vector2(center.x - halfSize, center.y - halfSize));
            GL.Vertex(new Vector2(center.x - halfSize, center.y + halfSize));
            GL.Vertex(new Vector2(center.x + halfSize, center.y + halfSize));
            GL.Vertex(new Vector2(center.x + halfSize, center.y - halfSize));
        }

        private void DrawSquareOutline(Vector2 center, float halfSize, Color color, float width)
        {
            Vector2 a = new Vector2(center.x - halfSize, center.y - halfSize);
            Vector2 b = new Vector2(center.x - halfSize, center.y + halfSize);
            Vector2 c = new Vector2(center.x + halfSize, center.y + halfSize);
            Vector2 d = new Vector2(center.x + halfSize, center.y - halfSize);
            DrawLine(a, b, color, width);
            DrawLine(b, c, color, width);
            DrawLine(c, d, color, width);
            DrawLine(d, a, color, width);
        }

        private void DrawLightMarker(Vector2 center, bool selected)
        {
            Color color = selected ? Color.white : new Color(1f, 0.82f, 0.40f, 1f);
            DrawFilledSquare(center, selected ? 8f : 6f, color);
            DrawLine(center + new Vector2(-13f, 0f), center + new Vector2(13f, 0f), color, 1.5f);
            DrawLine(center + new Vector2(0f, -13f), center + new Vector2(0f, 13f), color, 1.5f);
            DrawCircle(center, selected ? 18f : 15f, color, 1.5f);
        }

        private void DrawCircle(Vector2 center, float radius, Color color, float width)
        {
            const int segments = 20;
            Vector2 previous = center + new Vector2(radius, 0f);
            for (int i = 1; i <= segments; i++)
            {
                float angle = i / (float)segments * Mathf.PI * 2f;
                Vector2 next = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                DrawLine(previous, next, color, width);
                previous = next;
            }
        }

        private void DrawFilledPolygon(Vector3[] worldCorners, Color color)
        {
            if (worldCorners == null || worldCorners.Length < 3)
            {
                return;
            }

            Vector2[] screen = new Vector2[worldCorners.Length];
            for (int i = 0; i < worldCorners.Length; i++)
            {
                screen[i] = WorldToGui(worldCorners[i]);
            }

            // 四个点按扇形拆成两个三角形，顶点颜色即可。
            GL.Color(color);
            // GL_QUADS 里用重复顶点把两个三角形各写成一个退化的四边形。
            GL.Vertex(screen[0]);
            GL.Vertex(screen[1]);
            GL.Vertex(screen[2]);
            GL.Vertex(screen[2]);
            GL.Vertex(screen[0]);
            GL.Vertex(screen[2]);
            GL.Vertex(screen[3]);
            GL.Vertex(screen[3]);
        }

        private void DrawPolygonOutline(Vector3[] worldCorners, Color color, float width)
        {
            if (worldCorners == null || worldCorners.Length < 2)
            {
                return;
            }

            Vector2 previous = WorldToGui(worldCorners[worldCorners.Length - 1]);
            for (int i = 0; i < worldCorners.Length; i++)
            {
                Vector2 next = WorldToGui(worldCorners[i]);
                DrawLine(previous, next, color, width);
                previous = next;
            }
        }

        private void DrawGameFrameCorners(Vector3[] frame, Color color)
        {
            Vector2[] screen = new Vector2[4];
            for (int i = 0; i < 4; i++)
            {
                screen[i] = WorldToGui(frame[i]);
            }

            Vector2 center = (screen[0] + screen[1] + screen[2] + screen[3]) * 0.25f;
            const float tick = 14f;
            for (int i = 0; i < 4; i++)
            {
                Vector2 direction = (screen[i] - center).normalized;
                DrawLine(screen[i], screen[i] + direction * tick, color, 3.2f);
            }
        }

        private static void DestroyResource(Object resource)
        {
            if (resource == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(resource);
            }
            else
            {
                DestroyImmediate(resource);
            }
        }
    }
}
