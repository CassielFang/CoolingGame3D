using System;
using System.Collections.Generic;
using System.Globalization;
using CoolingGame.Runtime.Presentation;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 投影摆位工作室（只能放在测试场景里使用）。
    ///
    /// 进入 Play Mode 后，它在 Game View 上直接画出每个投影层的可操作边框：
    /// 拖动框体移动，四角拖动缩放，顶部圆点旋转。每次修改只写入独立的草稿资产
    /// SceneProjectionLab.asset；确认满意后，再通过最后一个按钮写入游戏用的
    /// SceneProjectionProfile.asset。这样试摆不会污染正式摆位，也方便反复比较。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("FocusTest/Scene Projection Lab Studio")]
    public sealed class SceneProjectionLabController : MonoBehaviour
    {
        private const string GameProfilePath = "Assets/Data/SceneProjectionProfile.asset";
        private const string MaskFolder = "Assets/Art/Environment/Shadow/输出/gobo遮罩";
        private const string AlphaFolder = "Assets/Art/Environment/Shadow/输出/透明发光";
        private const string NoSceneId = "__none__";
        private const float PanelWidth = 424f;

        [Header("引用（由 ProjectionLabSetup 自动写入）")]
        [SerializeField] private SceneProjectionProfile profile;
        [SerializeField] private SceneProjectionProfile gameProfile;
        [SerializeField] private TableEnvironment environment;
        [SerializeField] private SceneProjectionDirector director;
        [SerializeField] private Camera tableCamera;
        [SerializeField] private string initialSceneId = "S00";

        private const float HandleHitRadius = 11f;
        private const float RotationHandleDistance = 26f;
        private const float MinSize = 0.04f;
        private const float MaxSize = 3.6f;
        private const float PositionXLimit = 2.4f;
        private const float PositionYLimit = 1.6f;
        private const float MinLayerHeight = 0.05f;
        private const float MaxLayerHeight = 1.4f;

        private enum DragMode
        {
            None,
            Move,
            Scale,
            Rotate
        }

        private static readonly Vector2Int[] CornerSigns =
        {
            new Vector2Int(-1, -1),
            new Vector2Int(1, -1),
            new Vector2Int(1, 1),
            new Vector2Int(-1, 1),
        };

        private static readonly Color PanelColor = new Color(0.055f, 0.060f, 0.070f, 0.965f);
        private static readonly Color LabelColor = new Color(0.93f, 0.93f, 0.95f, 1f);
        private static readonly Color MutedColor = new Color(0.65f, 0.67f, 0.71f, 1f);
        private static readonly Color AccentColor = new Color(1f, 0.69f, 0.35f, 1f);
        private static readonly Color GuideColor = new Color(0.35f, 0.85f, 1f, 0.50f);
        private static readonly Color SafeZoneColor = new Color(1f, 0.69f, 0.35f, 0.42f);
        private static readonly Color SelectedColor = new Color(1f, 0.75f, 0.35f, 1f);

        private int _sceneIndex;
        private int _selectedLayer = -1;

        private bool _showPanel = true;
        private bool _showGuides = true;
        private bool _showPalette;
        private bool _showLightSection;
        private bool _compareWithoutProjection;
        private bool _lockAspect = true;
        private float _aspectRatio = 1f;

        private bool _previewDirty;
        private bool _savePending;
        private float _lastPreviewTime;
        private float _lastMutationTime;

        private string _status = "";
        private float _statusUntil;

        private string _pendingAction = "";
        private int _pendingActionIndex = -1;
        private float _pendingActionUntil;

        private bool _isDirtyAgainstGame;

        private DragMode _dragMode;
        private Vector2 _dragStartPosition;
        private Vector2 _dragStartSize;
        private float _dragStartRotation;
        private Vector2 _dragCenterOffset;
        private Vector2Int _dragCornerSign;
        private Vector2 _dragOppositeLocal;
        private float _dragRotateOffset;

        private Vector2 _panelScroll;
        private Vector2 _layerListScroll;
        private Vector2 _paletteScroll;
        private string _paletteSearch = "";

#if UNITY_EDITOR
        private sealed class MaskChoice
        {
            public Texture2D Texture;
            public string DisplayName;
            public bool IsAlpha;
            public bool PrefersWhiteOpaque;
        }

        private readonly List<MaskChoice> _choices = new List<MaskChoice>();
        private bool _paletteLoaded;

        private Font _font;
        private bool _stylesReady;
        private GUIStyle _titleStyle;
        private GUIStyle _sectionStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _smallStyle;
        private GUIStyle _helpStyle;
        private GUIStyle _tagStyle;
        private GUIStyle _guideLabelStyle;
        private GUIStyle _warningStyle;
        private GUIStyle _buttonStyle;
        private GUIStyle _smallButtonStyle;
        private GUIStyle _layerButtonStyle;
        private GUIStyle _toggleOffStyle;
        private GUIStyle _toggleOnStyle;
        private GUIStyle _textFieldStyle;
        private GUIStyle _foldoutStyle;
        private Texture2D _buttonBackground;
        private Texture2D _buttonHoverBackground;
        private Texture2D _buttonActiveBackground;
        private Texture2D _toggleOffBackground;
        private Texture2D _toggleOnBackground;
        private Texture2D _textFieldBackground;
        private Texture2D _textFieldFocusBackground;

        private const float PaletteCellWidth = 170f;
#endif

        private SceneProjectionProfile.SceneConfig CurrentScene
        {
            get
            {
                if (profile == null || profile.Scenes == null
                    || _sceneIndex < 0 || _sceneIndex >= profile.Scenes.Count)
                {
                    return null;
                }

                return profile.Scenes[_sceneIndex];
            }
        }

        private string CurrentSceneId
        {
            get
            {
                SceneProjectionProfile.SceneConfig scene = CurrentScene;
                return scene != null ? scene.SceneId : "";
            }
        }

        private SceneProjectionProfile.Layer SelectedLayer
        {
            get
            {
                SceneProjectionProfile.SceneConfig scene = CurrentScene;
                if (scene == null || scene.Layers == null
                    || _selectedLayer < 0 || _selectedLayer >= scene.Layers.Count)
                {
                    return null;
                }

                return scene.Layers[_selectedLayer];
            }
        }

        private void Awake()
        {
            ResolveReferences();
        }

        private void Start()
        {
            ResolveReferences();
            if (profile == null || environment == null || director == null)
            {
                Debug.LogError(
                    "[投影摆位] 场景缺少投影配置、TableEnvironment 或 Director。请用 Tools/Focus/场景投影/打开投影摆位测试场景 重新生成或检查引用。",
                    this);
                enabled = false;
                return;
            }

            EnsureGameProfile();
            EnsurePalette();

            _sceneIndex = FindSceneIndex(initialSceneId);
            if (_sceneIndex < 0)
            {
                _sceneIndex = 0;
            }

            SelectScene(_sceneIndex);
            UpdateDirtyAgainstGame();
            ShowStatus("摆位工作室已启动。拖动左侧桌面上的投影框开始调整。");
        }

        private void Update()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            if (_previewDirty && _dragMode == DragMode.None
                && Time.unscaledTime - _lastPreviewTime >= 0.04f)
            {
                RebuildPreview();
            }

            if (_savePending && _dragMode == DragMode.None
                && Time.unscaledTime - _lastMutationTime >= 0.75f)
            {
                SaveDraft();
            }

            if (!string.IsNullOrEmpty(_status) && Time.unscaledTime > _statusUntil)
            {
                _status = "";
            }

            if (!string.IsNullOrEmpty(_pendingAction) && Time.unscaledTime > _pendingActionUntil)
            {
                ClearPendingAction();
            }
        }

        private void OnDisable()
        {
            if (_savePending)
            {
                SaveDraft();
            }
        }

#if UNITY_EDITOR
        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus && _dragMode != DragMode.None)
            {
                CancelDrag();
            }
        }
#endif

        private void OnDestroy()
        {
#if UNITY_EDITOR
            DestroyStyleAssets();
#endif
        }

        private void ResolveReferences()
        {
            if (environment == null)
            {
                environment = FindAnyObjectByType<TableEnvironment>(FindObjectsInactive.Include);
            }

            if (director == null)
            {
                director = FindAnyObjectByType<SceneProjectionDirector>(FindObjectsInactive.Include);
            }

            if (profile == null && director != null)
            {
                profile = director.Profile;
            }

            if (tableCamera == null)
            {
                tableCamera = Camera.main;
            }
        }

        private int FindSceneIndex(string sceneId)
        {
            if (profile == null || profile.Scenes == null)
            {
                return -1;
            }

            for (int i = 0; i < profile.Scenes.Count; i++)
            {
                SceneProjectionProfile.SceneConfig scene = profile.Scenes[i];
                if (scene != null && scene.SceneId == sceneId)
                {
                    return i;
                }
            }

            return -1;
        }

        private void SelectScene(int index)
        {
            if (profile == null || index < 0 || index >= profile.Scenes.Count)
            {
                return;
            }

            SceneProjectionProfile.SceneConfig scene = profile.Scenes[index];
            if (scene == null || scene.Layers == null)
            {
                return;
            }

            _sceneIndex = index;
            _selectedLayer = scene.Layers.Count > 0 ? 0 : -1;
            _showPalette = false;
            _dragMode = DragMode.None;
            ClearPendingAction();
            _status = "";

            if (environment != null)
            {
                environment.ApplyById(scene.SceneId);
            }

            _previewDirty = true;
            RebuildPreview();
            CaptureAspect();
            UpdateDirtyAgainstGame();
        }

        private void SelectLayer(int index)
        {
            SceneProjectionProfile.SceneConfig scene = CurrentScene;
            if (scene == null || scene.Layers == null)
            {
                _selectedLayer = -1;
                return;
            }

            if (index < 0 || index >= scene.Layers.Count)
            {
                _selectedLayer = -1;
                ClearPendingAction();
                return;
            }

            if (index != _selectedLayer)
            {
                _selectedLayer = index;
                ClearPendingAction();
            }

            CaptureAspect();
        }

        private void CaptureAspect()
        {
            SceneProjectionProfile.Layer layer = SelectedLayer;
            _aspectRatio = layer != null && layer.TableSize.y > 0.0001f
                ? Mathf.Max(0.01f, layer.TableSize.x / layer.TableSize.y)
                : 1f;
        }

        private void AddLayer()
        {
            SceneProjectionProfile.SceneConfig scene = CurrentScene;
            if (scene == null)
            {
                return;
            }

            SceneProjectionProfile.Layer selected = SelectedLayer;
            var layer = new SceneProjectionProfile.Layer
            {
                Label = "新投影层",
                Mask = null,
                UseAlpha = false,
                WhiteIsOpaque = true,
                Cutoff = 0.5f,
                TablePosition = selected != null
                    ? selected.TablePosition + new Vector2(0.12f, -0.12f)
                    : Vector2.zero,
                TableSize = new Vector2(0.6f, 0.6f),
                RotationDegrees = 0f,
                Height = 0.6f,
                Hidden = false,
            };

            scene.Layers.Add(layer);
            _selectedLayer = scene.Layers.Count - 1;
            _showPalette = true;
            _lockAspect = true;
            _aspectRatio = 1f;
            ClearPendingAction();
            MarkMutated(true);
            ShowStatus("新图层已添加。请在素材库里选择一张投影素材。");
        }

        private void DuplicateSelected()
        {
            SceneProjectionProfile.SceneConfig scene = CurrentScene;
            SceneProjectionProfile.Layer selected = SelectedLayer;
            if (scene == null || selected == null)
            {
                return;
            }

            SceneProjectionProfile.Layer copy = CloneLayer(selected);
            copy.Label = string.IsNullOrEmpty(selected.Label) ? "投影层 副本" : selected.Label + " 副本";
            copy.TablePosition = new Vector2(
                selected.TablePosition.x + 0.1f,
                selected.TablePosition.y - 0.1f);
            scene.Layers.Insert(_selectedLayer + 1, copy);
            _selectedLayer++;
            ClearPendingAction();
            MarkMutated(true);
        }

        private void DeleteSelected()
        {
            SceneProjectionProfile.SceneConfig scene = CurrentScene;
            if (scene == null || SelectedLayer == null)
            {
                return;
            }

            scene.Layers.RemoveAt(_selectedLayer);
            if (scene.Layers.Count == 0)
            {
                _selectedLayer = -1;
            }
            else if (_selectedLayer >= scene.Layers.Count)
            {
                _selectedLayer = scene.Layers.Count - 1;
            }

            ClearPendingAction();
            CaptureAspect();
            MarkMutated(true);
        }

        private void ClearSceneLayers()
        {
            SceneProjectionProfile.SceneConfig scene = CurrentScene;
            if (scene == null || scene.Layers.Count == 0)
            {
                return;
            }

            scene.Layers.Clear();
            _selectedLayer = -1;
            _showPalette = false;
            ClearPendingAction();
            MarkMutated(true);
            ShowStatus("当前地点的投影图层已清空。");
        }

        private void MoveLayer(int delta)
        {
            SceneProjectionProfile.SceneConfig scene = CurrentScene;
            if (scene == null || SelectedLayer == null)
            {
                return;
            }

            int target = _selectedLayer + delta;
            if (target < 0 || target >= scene.Layers.Count)
            {
                return;
            }

            (scene.Layers[_selectedLayer], scene.Layers[target]) = (scene.Layers[target], scene.Layers[_selectedLayer]);
            _selectedLayer = target;
            ClearPendingAction();
            MarkMutated(true);
        }

        private static SceneProjectionProfile.Layer CloneLayer(SceneProjectionProfile.Layer source)
        {
            return new SceneProjectionProfile.Layer
            {
                Label = source.Label,
                Mask = source.Mask,
                UseAlpha = source.UseAlpha,
                WhiteIsOpaque = source.WhiteIsOpaque,
                Cutoff = source.Cutoff,
                TablePosition = source.TablePosition,
                TableSize = source.TableSize,
                RotationDegrees = source.RotationDegrees,
                Height = source.Height,
                Hidden = source.Hidden,
            };
        }

        private void MarkMutated(bool rebuildNow)
        {
            _isDirtyAgainstGame = true;
            _previewDirty = true;
            _savePending = true;
            _lastMutationTime = Time.unscaledTime;

            if (rebuildNow && Application.isPlaying)
            {
                RebuildPreview();
            }
        }

        private void MarkMetadataMutated()
        {
            _isDirtyAgainstGame = true;
            _savePending = true;
            _lastMutationTime = Time.unscaledTime;
        }

        private void RebuildPreview()
        {
            _previewDirty = false;
            _lastPreviewTime = Time.unscaledTime;
            if (!Application.isPlaying || director == null)
            {
                return;
            }

            if (_compareWithoutProjection)
            {
                director.SetForcedScene(NoSceneId);
                return;
            }

            string sceneId = CurrentSceneId;
            if (!string.IsNullOrEmpty(sceneId))
            {
                director.SetForcedScene(sceneId);
            }
        }

        private void ShowStatus(string message)
        {
            _status = message ?? "";
            _statusUntil = Time.unscaledTime + 5f;
        }

        private void ClearPendingAction()
        {
            _pendingAction = "";
            _pendingActionIndex = -1;
            _pendingActionUntil = 0f;
        }

        private bool IsActionArmed(string key)
        {
            return _pendingAction == key && Time.unscaledTime <= _pendingActionUntil;
        }

        private void ArmAction(string key, int index)
        {
            _pendingAction = key;
            _pendingActionIndex = index;
            _pendingActionUntil = Time.unscaledTime + 3f;
            ShowStatus("再点一次确认（3 秒内有效）。");
        }

        private void EnsureGameProfile()
        {
#if UNITY_EDITOR
            if (gameProfile == null)
            {
                gameProfile = UnityEditor.AssetDatabase.LoadAssetAtPath<SceneProjectionProfile>(GameProfilePath);
            }
#endif
        }

        private void SaveDraft()
        {
#if UNITY_EDITOR
            if (profile == null)
            {
                _savePending = false;
                return;
            }

            try
            {
                UnityEditor.EditorUtility.SetDirty(profile);
                UnityEditor.AssetDatabase.SaveAssets();
                _savePending = false;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[投影摆位] 自动保存草稿失败：" + exception.Message, this);
            }
#else
            _savePending = false;
#endif
        }

        private void UpdateDirtyAgainstGame()
        {
            _isDirtyAgainstGame = true;
#if UNITY_EDITOR
            EnsureGameProfile();
            SceneProjectionProfile.SceneConfig scene = CurrentScene;
            if (gameProfile == null || scene == null)
            {
                return;
            }

            SceneProjectionProfile.SceneConfig gameScene = gameProfile.FindScene(scene.SceneId);
            if (gameScene == null)
            {
                return;
            }

            _isDirtyAgainstGame = !SceneConfigsEqual(scene, gameScene) || !GlobalConfigsEqual(profile, gameProfile);
#endif
        }

        private static bool SceneConfigsEqual(
            SceneProjectionProfile.SceneConfig left,
            SceneProjectionProfile.SceneConfig right)
        {
            if (left == null || right == null)
            {
                return left == right;
            }

            if (left.SceneId != right.SceneId
                || left.DisplayName != right.DisplayName
                || left.CornerLightColor != right.CornerLightColor
                || !Mathf.Approximately(left.CornerLightIntensity, right.CornerLightIntensity))
            {
                return false;
            }

            List<SceneProjectionProfile.Layer> leftLayers = left.Layers ?? new List<SceneProjectionProfile.Layer>();
            List<SceneProjectionProfile.Layer> rightLayers = right.Layers ?? new List<SceneProjectionProfile.Layer>();
            if (leftLayers.Count != rightLayers.Count)
            {
                return false;
            }

            for (int i = 0; i < leftLayers.Count; i++)
            {
                SceneProjectionProfile.Layer a = leftLayers[i];
                SceneProjectionProfile.Layer b = rightLayers[i];
                if (a == null || b == null)
                {
                    if (a != b)
                    {
                        return false;
                    }

                    continue;
                }

                if (a.Label != b.Label
                    || a.Mask != b.Mask
                    || a.UseAlpha != b.UseAlpha
                    || a.WhiteIsOpaque != b.WhiteIsOpaque
                    || !Mathf.Approximately(a.Cutoff, b.Cutoff)
                    || a.TablePosition != b.TablePosition
                    || a.TableSize != b.TableSize
                    || !Mathf.Approximately(a.RotationDegrees, b.RotationDegrees)
                    || !Mathf.Approximately(a.Height, b.Height)
                    || a.Hidden != b.Hidden)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool GlobalConfigsEqual(SceneProjectionProfile left, SceneProjectionProfile right)
        {
            if (left == null || right == null)
            {
                return left == right;
            }

            return left.CasterMaterial == right.CasterMaterial
                   && Mathf.Approximately(left.ReceiverHeight, right.ReceiverHeight)
                   && left.UseCornerLight == right.UseCornerLight
                   && left.CornerLightTablePosition == right.CornerLightTablePosition
                   && Mathf.Approximately(left.CornerLightHeight, right.CornerLightHeight)
                   && Mathf.Approximately(left.CornerLightRange, right.CornerLightRange)
                   && Mathf.Approximately(left.CornerLightSpotAngle, right.CornerLightSpotAngle)
                   && Mathf.Approximately(left.CornerLightInnerSpotAngle, right.CornerLightInnerSpotAngle)
                   && Mathf.Approximately(left.CornerLightShadowStrength, right.CornerLightShadowStrength);
        }

        private void ApplyCurrentSceneToGame()
        {
#if UNITY_EDITOR
            SceneProjectionProfile.SceneConfig source = CurrentScene;
            EnsureGameProfile();
            if (source == null || gameProfile == null)
            {
                ShowStatus("没有找到游戏投影配置：" + GameProfilePath);
                return;
            }

            SceneProjectionProfile.SceneConfig target = gameProfile.FindScene(source.SceneId);
            if (target == null)
            {
                target = new SceneProjectionProfile.SceneConfig { SceneId = source.SceneId };
                gameProfile.Scenes.Add(target);
            }

            CopySceneConfig(source, target);
            CopyGlobalConfig(profile, gameProfile);

            UnityEditor.EditorUtility.SetDirty(gameProfile);
            SaveDraft();
            UnityEditor.AssetDatabase.SaveAssets();
            _isDirtyAgainstGame = false;
            ShowStatus("已应用到游戏：当前地点 " + source.SceneId + " 与全局辅光参数已写入 SceneProjectionProfile.asset。");
#endif
        }

        private void RestoreCurrentSceneFromGame()
        {
#if UNITY_EDITOR
            SceneProjectionProfile.SceneConfig target = CurrentScene;
            EnsureGameProfile();
            if (target == null || gameProfile == null)
            {
                ShowStatus("没有找到游戏投影配置：" + GameProfilePath);
                return;
            }

            SceneProjectionProfile.SceneConfig source = gameProfile.FindScene(target.SceneId);
            if (source == null)
            {
                ShowStatus("游戏配置里没有地点：" + target.SceneId);
                return;
            }

            CopySceneConfig(source, target);
            CopyGlobalConfig(gameProfile, profile);
            if (target.Layers == null || target.Layers.Count == 0)
            {
                _selectedLayer = -1;
            }
            else if (_selectedLayer < 0 || _selectedLayer >= target.Layers.Count)
            {
                _selectedLayer = 0;
            }

            CaptureAspect();
            SaveDraft();
            _previewDirty = true;
            RebuildPreview();
            _isDirtyAgainstGame = false;
            ClearPendingAction();
            ShowStatus("已从游戏配置还原当前地点和全局辅光参数。");
#endif
        }

        private static void CopySceneConfig(
            SceneProjectionProfile.SceneConfig source,
            SceneProjectionProfile.SceneConfig target)
        {
            target.SceneId = source.SceneId;
            target.DisplayName = source.DisplayName;
            target.CornerLightColor = source.CornerLightColor;
            target.CornerLightIntensity = source.CornerLightIntensity;
            target.Layers = new List<SceneProjectionProfile.Layer>();
            if (source.Layers != null)
            {
                for (int i = 0; i < source.Layers.Count; i++)
                {
                    if (source.Layers[i] != null)
                    {
                        target.Layers.Add(CloneLayer(source.Layers[i]));
                    }
                }
            }
        }

        private static void CopyGlobalConfig(SceneProjectionProfile source, SceneProjectionProfile target)
        {
            target.CasterMaterial = source.CasterMaterial;
            target.ReceiverHeight = source.ReceiverHeight;
            target.UseCornerLight = source.UseCornerLight;
            target.CornerLightTablePosition = source.CornerLightTablePosition;
            target.CornerLightHeight = source.CornerLightHeight;
            target.CornerLightRange = source.CornerLightRange;
            target.CornerLightSpotAngle = source.CornerLightSpotAngle;
            target.CornerLightInnerSpotAngle = source.CornerLightInnerSpotAngle;
            target.CornerLightShadowStrength = source.CornerLightShadowStrength;
        }

        private void EnsurePalette()
        {
#if UNITY_EDITOR
            if (_paletteLoaded)
            {
                return;
            }

            _paletteLoaded = true;
            _choices.Clear();
            AddPaletteFolder(MaskFolder, false);
            AddPaletteFolder(AlphaFolder, true);
            _choices.Sort((left, right) => string.CompareOrdinal(left.DisplayName, right.DisplayName));
#endif
        }

#if UNITY_EDITOR
        private void AddPaletteFolder(string folder, bool isAlpha)
        {
            if (!UnityEditor.AssetDatabase.IsValidFolder(folder))
            {
                Debug.LogWarning("[投影摆位] 找不到素材文件夹：" + folder, this);
                return;
            }

            string[] guids = UnityEditor.AssetDatabase.FindAssets("t:Texture2D", new[] { folder });
            for (int i = 0; i < guids.Length; i++)
            {
                string assetPath = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
                Texture2D texture = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                if (texture == null)
                {
                    continue;
                }

                string fileName = System.IO.Path.GetFileNameWithoutExtension(assetPath);
                var choice = new MaskChoice
                {
                    Texture = texture,
                    DisplayName = BuildPaletteDisplayName(fileName),
                    IsAlpha = isAlpha,
                    PrefersWhiteOpaque = !isAlpha && PrefersWhiteOpaqueMask(fileName),
                };
                _choices.Add(choice);
            }
        }

        private static string BuildPaletteDisplayName(string fileName)
        {
            string value = fileName;
            if (value.StartsWith("mask_", StringComparison.Ordinal))
            {
                value = value.Substring(5);
            }
            else if (value.StartsWith("alpha_", StringComparison.Ordinal))
            {
                value = value.Substring(6);
            }

            return value.Replace('_', ' ');
        }

        private static bool PrefersWhiteOpaqueMask(string fileName)
        {
            // 这四张是「白线描窗棂 / 百叶」，应与物件剪影相反，让白线挡光。
            return fileName.StartsWith("mask_13", StringComparison.Ordinal)
                   || fileName.StartsWith("mask_14", StringComparison.Ordinal)
                   || fileName.StartsWith("mask_15", StringComparison.Ordinal)
                   || fileName.StartsWith("mask_16", StringComparison.Ordinal);
        }

        private void AssignMask(SceneProjectionProfile.Layer layer, MaskChoice choice)
        {
            if (layer == null || choice == null)
            {
                return;
            }

            layer.Mask = choice.Texture;
            layer.UseAlpha = choice.IsAlpha;
            layer.WhiteIsOpaque = choice.PrefersWhiteOpaque;
            if (string.IsNullOrEmpty(layer.Label) || layer.Label == "新投影层")
            {
                layer.Label = choice.DisplayName;
            }

            MarkMutated(true);
        }

        private void OnGUI()
        {
            if (profile == null)
            {
                return;
            }

            EnsureStyles();

            Event current = Event.current;
            if (current.type == EventType.KeyDown && current.keyCode == KeyCode.F1)
            {
                _showPanel = !_showPanel;
                current.Use();
            }

            Rect panelRect = new Rect(Screen.width - PanelWidth - 12f, 12f, PanelWidth, Mathf.Max(220f, Screen.height - 24f));
            Rect showPanelButtonRect = new Rect(Screen.width - 178f, 12f, 166f, 26f);
            bool pointerOnPanel = _showPanel && panelRect.Contains(current.mousePosition);
            bool pointerOnShowButton = !_showPanel && showPanelButtonRect.Contains(current.mousePosition);

            if (current.type == EventType.Repaint)
            {
                DrawViewportOverlays();
            }

            HandleViewportInput(panelRect, pointerOnPanel, pointerOnShowButton);

            if (_showPanel)
            {
                DrawPanel(panelRect);
            }
            else if (GUI.Button(showPanelButtonRect, "投影摆位面板 (F1)", _buttonStyle))
            {
                _showPanel = true;
            }
        }

        private void HandleViewportInput(Rect panelRect, bool pointerOnPanel, bool pointerOnShowButton)
        {
            Event current = Event.current;

            if (current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape && _dragMode != DragMode.None)
            {
                CancelDrag();
                current.Use();
                return;
            }

            if (current.type == EventType.MouseUp && _dragMode != DragMode.None)
            {
                FinishDrag();
                current.Use();
                return;
            }

            if (pointerOnPanel || pointerOnShowButton)
            {
                return;
            }

            if (_dragMode != DragMode.None)
            {
                if (current.type == EventType.MouseDrag && current.button == 0
                    && TryGetTablePoint(current.mousePosition, out Vector2 dragTablePoint))
                {
                    UpdateDrag(dragTablePoint, current.shift);
                    current.Use();
                }

                return;
            }

            if (current.type != EventType.MouseDown || current.button != 0 || GUIUtility.hotControl != 0)
            {
                return;
            }

            if (!TryGetTablePoint(current.mousePosition, out Vector2 tablePoint))
            {
                return;
            }

            BeginMouseDown(current.mousePosition, tablePoint);
            current.Use();
        }

        private void BeginMouseDown(Vector2 mouseGui, Vector2 tablePoint)
        {
            SceneProjectionProfile.Layer selected = SelectedLayer;
            if (selected != null)
            {
                if (TryFindCornerHandle(selected, mouseGui, out int cornerIndex))
                {
                    ClearPendingAction();
                    BeginScale(selected, cornerIndex);
                    return;
                }

                if (TryFindRotationHandle(selected, mouseGui))
                {
                    ClearPendingAction();
                    BeginRotate(selected, tablePoint);
                    return;
                }
            }

            int hitIndex = HitTestLayer(tablePoint);
            if (hitIndex >= 0)
            {
                SelectLayer(hitIndex);
                ClearPendingAction();
                BeginMove(SelectedLayer, tablePoint);
            }
            else
            {
                SelectLayer(-1);
            }
        }

        private void BeginMove(SceneProjectionProfile.Layer layer, Vector2 tablePoint)
        {
            if (layer == null)
            {
                return;
            }

            _dragMode = DragMode.Move;
            _dragStartPosition = layer.TablePosition;
            _dragStartSize = layer.TableSize;
            _dragStartRotation = layer.RotationDegrees;
            _dragCenterOffset = tablePoint - layer.TablePosition;
        }

        private void BeginScale(SceneProjectionProfile.Layer layer, int cornerIndex)
        {
            if (layer == null || cornerIndex < 0 || cornerIndex >= CornerSigns.Length)
            {
                return;
            }

            _dragMode = DragMode.Scale;
            _dragStartPosition = layer.TablePosition;
            _dragStartSize = layer.TableSize;
            _dragStartRotation = layer.RotationDegrees;
            _dragCornerSign = CornerSigns[cornerIndex];
            _dragOppositeLocal = new Vector2(
                -_dragCornerSign.x * _dragStartSize.x * 0.5f,
                -_dragCornerSign.y * _dragStartSize.y * 0.5f);
        }

        private void BeginRotate(SceneProjectionProfile.Layer layer, Vector2 tablePoint)
        {
            if (layer == null)
            {
                return;
            }

            _dragMode = DragMode.Rotate;
            _dragStartPosition = layer.TablePosition;
            _dragStartSize = layer.TableSize;
            _dragStartRotation = layer.RotationDegrees;
            Vector2 delta = tablePoint - layer.TablePosition;
            _dragRotateOffset = delta.sqrMagnitude > 0.000001f
                ? layer.RotationDegrees - Mathf.Atan2(delta.x, delta.y) * Mathf.Rad2Deg
                : 0f;
        }

        private void UpdateDrag(Vector2 tablePoint, bool snap)
        {
            SceneProjectionProfile.Layer layer = SelectedLayer;
            if (layer == null)
            {
                _dragMode = DragMode.None;
                return;
            }

            switch (_dragMode)
            {
                case DragMode.Move:
                {
                    Vector2 position = tablePoint - _dragCenterOffset;
                    if (snap)
                    {
                        position = new Vector2(
                            Mathf.Round(position.x / 0.05f) * 0.05f,
                            Mathf.Round(position.y / 0.05f) * 0.05f);
                    }

                    layer.TablePosition = new Vector2(
                        Mathf.Clamp(position.x, -PositionXLimit, PositionXLimit),
                        Mathf.Clamp(position.y, -PositionYLimit, PositionYLimit));
                    break;
                }
                case DragMode.Scale:
                {
                    Vector2 local = TableToLayerLocal(tablePoint - _dragStartPosition, _dragStartRotation);
                    Vector2 delta = local - _dragOppositeLocal;
                    float width = Mathf.Abs(delta.x);
                    float height = Mathf.Abs(delta.y);
                    float newWidth;
                    float newHeight;

                    if (_lockAspect)
                    {
                        float aspect = Mathf.Max(0.0001f, _dragStartSize.x / Mathf.Max(0.0001f, _dragStartSize.y));
                        float factor = Mathf.Max(
                            width / Mathf.Max(0.0001f, _dragStartSize.x),
                            height / Mathf.Max(0.0001f, _dragStartSize.y));
                        float minFactor = Mathf.Max(
                            MinSize / Mathf.Max(0.0001f, _dragStartSize.x),
                            MinSize / Mathf.Max(0.0001f, _dragStartSize.y));
                        float maxFactor = Mathf.Min(
                            MaxSize / Mathf.Max(0.0001f, _dragStartSize.x),
                            MaxSize / Mathf.Max(0.0001f, _dragStartSize.y));
                        factor = Mathf.Clamp(factor, Mathf.Min(minFactor, maxFactor), Mathf.Max(minFactor, maxFactor));
                        newWidth = Mathf.Clamp(_dragStartSize.x * factor, MinSize, MaxSize);
                        newHeight = Mathf.Clamp(_dragStartSize.x * factor / aspect, MinSize, MaxSize);
                    }
                    else
                    {
                        newWidth = Mathf.Clamp(width, MinSize, MaxSize);
                        newHeight = Mathf.Clamp(height, MinSize, MaxSize);
                    }

                    Vector2 localCenter = _dragOppositeLocal + new Vector2(
                        _dragCornerSign.x * newWidth * 0.5f,
                        _dragCornerSign.y * newHeight * 0.5f);
                    layer.TableSize = new Vector2(newWidth, newHeight);
                    layer.TablePosition = _dragStartPosition + LayerLocalToTable(localCenter, _dragStartRotation);
                    _aspectRatio = newWidth / Mathf.Max(0.0001f, newHeight);
                    break;
                }
                case DragMode.Rotate:
                {
                    Vector2 delta = tablePoint - layer.TablePosition;
                    if (delta.sqrMagnitude <= 0.000001f)
                    {
                        return;
                    }

                    float angle = Mathf.Atan2(delta.x, delta.y) * Mathf.Rad2Deg + _dragRotateOffset;
                    if (snap)
                    {
                        angle = Mathf.Round(angle / 15f) * 15f;
                    }

                    while (angle <= -180f)
                    {
                        angle += 360f;
                    }

                    while (angle > 180f)
                    {
                        angle -= 360f;
                    }

                    layer.RotationDegrees = angle;
                    break;
                }
            }

            MarkMutated(false);
        }

        private void FinishDrag()
        {
            if (_dragMode == DragMode.None)
            {
                return;
            }

            _dragMode = DragMode.None;
            _previewDirty = true;
            RebuildPreview();
            if (_savePending)
            {
                SaveDraft();
            }
        }

        private void CancelDrag()
        {
            SceneProjectionProfile.Layer layer = SelectedLayer;
            if (layer != null)
            {
                if (_dragMode == DragMode.Move)
                {
                    layer.TablePosition = _dragStartPosition;
                }
                else if (_dragMode == DragMode.Scale)
                {
                    layer.TablePosition = _dragStartPosition;
                    layer.TableSize = _dragStartSize;
                    CaptureAspect();
                }
                else if (_dragMode == DragMode.Rotate)
                {
                    layer.RotationDegrees = _dragStartRotation;
                }
            }

            _dragMode = DragMode.None;
            _previewDirty = true;
            RebuildPreview();
        }

        private int HitTestLayer(Vector2 tablePoint)
        {
            SceneProjectionProfile.SceneConfig scene = CurrentScene;
            if (scene == null || scene.Layers == null)
            {
                return -1;
            }

            for (int i = scene.Layers.Count - 1; i >= 0; i--)
            {
                SceneProjectionProfile.Layer layer = scene.Layers[i];
                if (layer == null || layer.Hidden)
                {
                    continue;
                }

                Vector2 local = TableToLayerLocal(tablePoint - layer.TablePosition, layer.RotationDegrees);
                if (Mathf.Abs(local.x) <= layer.TableSize.x * 0.5f
                    && Mathf.Abs(local.y) <= layer.TableSize.y * 0.5f)
                {
                    return i;
                }
            }

            return -1;
        }

        private bool TryFindCornerHandle(SceneProjectionProfile.Layer layer, Vector2 mouseGui, out int index)
        {
            index = -1;
            if (!TryGetLayerCornerGuis(layer, out Vector2[] corners))
            {
                return false;
            }

            float radiusSquared = HandleHitRadius * HandleHitRadius;
            for (int i = 0; i < corners.Length; i++)
            {
                if ((corners[i] - mouseGui).sqrMagnitude <= radiusSquared)
                {
                    index = i;
                    return true;
                }
            }

            return false;
        }

        private bool TryFindRotationHandle(SceneProjectionProfile.Layer layer, Vector2 mouseGui)
        {
            if (!TryGetRotationHandleGui(layer, out Vector2 handlePosition, out _))
            {
                return false;
            }

            return (handlePosition - mouseGui).sqrMagnitude <= HandleHitRadius * HandleHitRadius;
        }

        private bool TryGetLayerCornerGuis(SceneProjectionProfile.Layer layer, out Vector2[] corners)
        {
            corners = null;
            if (layer == null || tableCamera == null)
            {
                return false;
            }

            Vector2 half = layer.TableSize * 0.5f;
            Vector2[] locals =
            {
                new Vector2(-half.x, -half.y),
                new Vector2(half.x, -half.y),
                new Vector2(half.x, half.y),
                new Vector2(-half.x, half.y),
            };

            corners = new Vector2[4];
            for (int i = 0; i < 4; i++)
            {
                Vector2 point = layer.TablePosition + LayerLocalToTable(locals[i], layer.RotationDegrees);
                corners[i] = TableToGui(point);
            }

            return true;
        }

        private bool TryGetRotationHandleGui(
            SceneProjectionProfile.Layer layer,
            out Vector2 handlePosition,
            out Vector2 topMidPosition)
        {
            handlePosition = default;
            topMidPosition = default;
            if (!TryGetLayerCornerGuis(layer, out Vector2[] corners))
            {
                return false;
            }

            topMidPosition = (corners[2] + corners[3]) * 0.5f;
            Vector2 center = (corners[0] + corners[1] + corners[2] + corners[3]) * 0.25f;
            Vector2 up = topMidPosition - center;
            if (up.sqrMagnitude < 0.000001f)
            {
                return false;
            }

            handlePosition = topMidPosition + up.normalized * RotationHandleDistance;
            return true;
        }

        private bool TryGetTablePoint(Vector2 guiPoint, out Vector2 tablePoint)
        {
            tablePoint = default;
            if (tableCamera == null || profile == null)
            {
                return false;
            }

            Ray ray = tableCamera.ScreenPointToRay(new Vector3(guiPoint.x, Screen.height - guiPoint.y, 0f));
            var plane = new Plane(Vector3.up, new Vector3(0f, profile.ReceiverHeight, 0f));
            if (!plane.Raycast(ray, out float distance))
            {
                return false;
            }

            Vector3 hit = ray.GetPoint(distance);
            tablePoint = new Vector2(hit.x, hit.z);
            return true;
        }

        private Vector2 TableToGui(Vector2 tablePoint)
        {
            Vector3 world = new Vector3(tablePoint.x, profile.ReceiverHeight, tablePoint.y);
            Vector3 screen = tableCamera.WorldToScreenPoint(world);
            return new Vector2(screen.x, Screen.height - screen.y);
        }

        private static Vector2 LayerLocalToTable(Vector2 local, float rotationDegrees)
        {
            Vector3 world = Quaternion.Euler(0f, rotationDegrees, 0f) * new Vector3(local.x, 0f, local.y);
            return new Vector2(world.x, world.z);
        }

        private static Vector2 TableToLayerLocal(Vector2 delta, float rotationDegrees)
        {
            Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, rotationDegrees, 0f)) * new Vector3(delta.x, 0f, delta.y);
            return new Vector2(local.x, local.z);
        }

        private void DrawViewportOverlays()
        {
            if (profile == null || tableCamera == null)
            {
                return;
            }

            if (_showGuides)
            {
                DrawReferenceGuides();
                DrawLayerOutlines(false);
            }

            SceneProjectionProfile.Layer selected = SelectedLayer;
            if (selected != null)
            {
                DrawLayerOutline(selected, true);
                DrawSelectedHandles(selected);
                DrawLayerTag(selected);
            }
        }

        private void DrawReferenceGuides()
        {
            // 核心游玩区（2.0 × 1.6）：只做参考，不限制摆位。
            DrawTableRect(new Rect(-1f, -0.8f, 2f, 1.6f), GuideColor, 1.5f);
            Vector2 coreLabelPoint = TableToGui(new Vector2(-1f, 0.8f));
            GUI.Label(new Rect(coreLabelPoint.x + 5f, coreLabelPoint.y + 5f, 220f, 18f), "核心游玩区 2.0 × 1.6", _guideLabelStyle);

            // 之前约定的左上安全区，给出一个可视化目标，不强制裁剪。
            DrawTableRect(new Rect(-1.6f, 0.15f, 1.05f, 0.71f), SafeZoneColor, 1.5f);
            Vector2 safeLabelPoint = TableToGui(new Vector2(-1.6f, 0.86f));
            GUI.Label(new Rect(safeLabelPoint.x + 5f, safeLabelPoint.y - 20f, 220f, 18f), "左上摆位参考区", _guideLabelStyle);

            SceneProjectionProfile.SceneConfig scene = CurrentScene;
            if (profile.UseCornerLight && scene != null && scene.CornerLightIntensity > 0.001f)
            {
                float radius = profile.CornerLightHeight * Mathf.Tan(profile.CornerLightSpotAngle * 0.5f * Mathf.Deg2Rad);
                if (radius > 0.01f)
                {
                    DrawTableCircle(profile.CornerLightTablePosition, radius, new Color(1f, 0.55f, 0.25f, 0.36f), 1.25f);
                    Vector2 lightLabelPoint = TableToGui(profile.CornerLightTablePosition + new Vector2(0f, radius));
                    GUI.Label(new Rect(lightLabelPoint.x - 50f, lightLabelPoint.y - 19f, 180f, 18f), "左上辅光覆盖范围", _guideLabelStyle);
                }
            }
        }

        private void DrawLayerOutlines(bool onlySelected)
        {
            SceneProjectionProfile.SceneConfig scene = CurrentScene;
            if (scene == null || scene.Layers == null)
            {
                return;
            }

            for (int i = 0; i < scene.Layers.Count; i++)
            {
                SceneProjectionProfile.Layer layer = scene.Layers[i];
                if (layer == null || layer.Hidden)
                {
                    continue;
                }

                if (onlySelected && i != _selectedLayer)
                {
                    continue;
                }

                Color color = new Color(1f, 1f, 1f, 0.20f);
                DrawLayerOutline(layer, false, color);
            }
        }

        private void DrawLayerOutline(SceneProjectionProfile.Layer layer, bool selected)
        {
            DrawLayerOutline(layer, selected, selected ? SelectedColor : new Color(1f, 1f, 1f, 0.20f));
        }

        private void DrawLayerOutline(SceneProjectionProfile.Layer layer, bool selected, Color color)
        {
            if (!TryGetLayerCornerGuis(layer, out Vector2[] corners))
            {
                return;
            }

            if (selected && layer.Hidden)
            {
                color = new Color(0.65f, 0.65f, 0.68f, 0.55f);
            }

            if (selected)
            {
                DrawGuiQuad(new Vector2[]
                {
                    corners[0], corners[1], corners[2], corners[3],
                }, new Color(1f, 0.72f, 0.32f, 0.055f));
            }

            for (int i = 0; i < 4; i++)
            {
                DrawGuiLine(corners[i], corners[(i + 1) % 4], color, selected ? 2f : 1.2f);
            }
        }

        private void DrawSelectedHandles(SceneProjectionProfile.Layer layer)
        {
            if (!TryGetLayerCornerGuis(layer, out Vector2[] corners))
            {
                return;
            }

            for (int i = 0; i < corners.Length; i++)
            {
                DrawHandle(corners[i], 6f, new Color(1f, 0.75f, 0.35f, 1f));
            }

            if (TryGetRotationHandleGui(layer, out Vector2 handlePosition, out Vector2 topMidPosition))
            {
                DrawGuiLine(topMidPosition, handlePosition, new Color(1f, 0.75f, 0.35f, 0.85f), 1.5f);
                DrawGuiCircle(handlePosition, 6f, new Color(1f, 0.75f, 0.35f, 1f), 2f, 12);
                DrawGuiCircle(handlePosition, 2.5f, new Color(0.05f, 0.05f, 0.06f, 1f), 1.5f, 10);
            }
        }

        private void DrawLayerTag(SceneProjectionProfile.Layer layer)
        {
            if (!TryGetLayerCornerGuis(layer, out Vector2[] corners))
            {
                return;
            }

            string text = string.IsNullOrWhiteSpace(layer.Label) ? "(未命名)" : layer.Label;
            if (layer.Hidden)
            {
                text += "  · 已隐藏";
            }
            else if (layer.Mask == null)
            {
                text += "  · 未选素材";
            }

            Vector2 anchor = corners[0];
            const float width = 220f;
            const float height = 20f;
            float x = Mathf.Clamp(anchor.x, 4f, Mathf.Max(4f, Screen.width - width - 4f));
            float y = anchor.y - height - 8f;
            if (y < 4f)
            {
                y = anchor.y + 8f;
            }

            var rect = new Rect(x, y, width, height);
            DrawFilledRect(rect, new Color(0.04f, 0.04f, 0.05f, 0.86f));
            GUI.Label(new Rect(rect.x + 6f, rect.y + 1f, rect.width - 12f, rect.height), text, _tagStyle);
        }

        private void DrawHandle(Vector2 position, float halfSize, Color innerColor)
        {
            DrawFilledRect(new Rect(position.x - halfSize - 2f, position.y - halfSize - 2f, (halfSize + 2f) * 2f, (halfSize + 2f) * 2f), new Color(0.02f, 0.02f, 0.03f, 0.95f));
            DrawFilledRect(new Rect(position.x - halfSize, position.y - halfSize, halfSize * 2f, halfSize * 2f), innerColor);
        }

        private void DrawTableRect(Rect tableRect, Color color, float width)
        {
            Vector2 min = new Vector2(tableRect.xMin, tableRect.yMin);
            Vector2 max = new Vector2(tableRect.xMax, tableRect.yMax);
            Vector2[] corners =
            {
                TableToGui(new Vector2(min.x, min.y)),
                TableToGui(new Vector2(max.x, min.y)),
                TableToGui(new Vector2(max.x, max.y)),
                TableToGui(new Vector2(min.x, max.y)),
            };

            for (int i = 0; i < 4; i++)
            {
                DrawGuiLine(corners[i], corners[(i + 1) % 4], color, width);
            }
        }

        private void DrawTableCircle(Vector2 center, float radius, Color color, float width)
        {
            const int segments = 64;
            Vector2 previous = TableToGui(center + new Vector2(radius, 0f));
            for (int i = 1; i <= segments; i++)
            {
                float angle = (i / (float)segments) * Mathf.PI * 2f;
                Vector2 next = TableToGui(center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
                DrawGuiLine(previous, next, color, width);
                previous = next;
            }
        }

        private void DrawPanel(Rect panelRect)
        {
            DrawFilledRect(panelRect, PanelColor);
            DrawGuiFrame(panelRect, new Color(1f, 1f, 1f, 0.14f), 1f);

            GUILayout.BeginArea(new Rect(panelRect.x + 10f, panelRect.y + 10f, panelRect.width - 20f, panelRect.height - 20f));
            _panelScroll = GUILayout.BeginScrollView(
                _panelScroll,
                false,
                true,
                GUIStyle.none,
                GUI.skin.verticalScrollbar,
                GUILayout.ExpandHeight(true));

            DrawPanelHeader();
            DrawSceneSection();
            DrawLayerSection();
            DrawLayerInspector();
            DrawLightSection();
            DrawFooter();

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawPanelHeader()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("场景投影摆位工作室", _titleStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("收起", _smallButtonStyle, GUILayout.Width(52f)))
            {
                _showPanel = false;
            }

            GUILayout.EndHorizontal();

            GUILayout.Label("拖框移动 · 四角缩放 · 顶部圆点旋转 · Shift 步进吸附", _helpStyle);
            GUILayout.Label("编辑只写入独立草稿；满意后点底部“应用到游戏”，才会迁移到正式配置。", _helpStyle);
            GUILayout.Space(4f);
        }

        private void DrawSceneSection()
        {
            if (profile == null || profile.Scenes == null)
            {
                return;
            }

            DrawSeparator();
            GUILayout.Label("地点", _sectionStyle);

            GUILayout.BeginHorizontal();
            for (int i = 0; i < profile.Scenes.Count; i++)
            {
                SceneProjectionProfile.SceneConfig scene = profile.Scenes[i];
                if (scene == null)
                {
                    continue;
                }

                GUI.backgroundColor = i == _sceneIndex ? new Color(0.95f, 0.62f, 0.30f, 1f) : Color.white;
                if (GUILayout.Button(scene.SceneId, _buttonStyle, GUILayout.ExpandWidth(true)))
                {
                    SelectScene(i);
                }

                GUI.backgroundColor = Color.white;
            }

            GUILayout.EndHorizontal();

            SceneProjectionProfile.SceneConfig current = CurrentScene;
            if (current != null)
            {
                GUILayout.Label("当前：" + current.SceneId + "  " + current.DisplayName, _labelStyle);
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(
                (_showGuides ? "■ " : "□ ") + "显示参考线",
                _showGuides ? _toggleOnStyle : _toggleOffStyle,
                GUILayout.ExpandWidth(true)))
            {
                _showGuides = !_showGuides;
            }

            if (GUILayout.Button(
                (_compareWithoutProjection ? "■ " : "□ ") + "对比：隐藏投影",
                _compareWithoutProjection ? _toggleOnStyle : _toggleOffStyle,
                GUILayout.ExpandWidth(true)))
            {
                _compareWithoutProjection = !_compareWithoutProjection;
                _previewDirty = true;
                RebuildPreview();
            }

            GUILayout.EndHorizontal();
            GUILayout.Space(4f);
        }

        private void DrawLayerSection()
        {
            SceneProjectionProfile.SceneConfig scene = CurrentScene;
            if (scene == null)
            {
                return;
            }

            DrawSeparator();
            GUILayout.Label("投影图层  (" + scene.Layers.Count + ")", _sectionStyle);

            if (scene.Layers.Count == 0)
            {
                GUILayout.Label("这个地点还没有投影层。点击“添加图层”，再在素材库里挑一张遮罩。", _helpStyle);
            }
            else
            {
                float listHeight = Mathf.Clamp(scene.Layers.Count * 27f + 4f, 34f, 140f);
                _layerListScroll = GUILayout.BeginScrollView(
                    _layerListScroll,
                    false,
                    true,
                    GUIStyle.none,
                    GUI.skin.verticalScrollbar,
                    GUILayout.Height(listHeight));

                for (int i = 0; i < scene.Layers.Count; i++)
                {
                    SceneProjectionProfile.Layer layer = scene.Layers[i];
                    if (layer == null)
                    {
                        continue;
                    }

                    string text = (layer.Hidden ? "○ " : "● ")
                                  + (string.IsNullOrWhiteSpace(layer.Label) ? "(未命名)" : layer.Label)
                                  + (layer.Mask == null ? "  · 无素材" : "");
                    GUI.backgroundColor = i == _selectedLayer ? new Color(0.95f, 0.62f, 0.30f, 1f) : Color.white;
                    if (GUILayout.Button(text, _layerButtonStyle, GUILayout.ExpandWidth(true), GUILayout.Height(24f)))
                    {
                        SelectLayer(i);
                    }

                    GUI.backgroundColor = Color.white;
                }

                GUILayout.EndScrollView();
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("添加图层", _buttonStyle, GUILayout.Width(84f)))
            {
                AddLayer();
            }

            if (GUILayout.Button("复制", _buttonStyle, GUILayout.Width(54f)))
            {
                DuplicateSelected();
            }

            string deleteKey = "delete:" + _selectedLayer;
            string deleteLabel = IsActionArmed(deleteKey) ? "确认删除" : "删除";
            if (GUILayout.Button(deleteLabel, _buttonStyle, GUILayout.Width(70f)))
            {
                if (SelectedLayer == null)
                {
                    // 没选中时不做任何事；按钮仍可点，避免 UI 状态跳变。
                }
                else if (IsActionArmed(deleteKey))
                {
                    DeleteSelected();
                }
                else
                {
                    ArmAction(deleteKey, _selectedLayer);
                }
            }

            if (GUILayout.Button("上移", _buttonStyle, GUILayout.Width(48f)))
            {
                MoveLayer(-1);
            }

            if (GUILayout.Button("下移", _buttonStyle, GUILayout.Width(48f)))
            {
                MoveLayer(1);
            }

            GUILayout.EndHorizontal();

            string clearKey = "clear:" + _sceneIndex;
            if (scene.Layers.Count > 0)
            {
                string clearLabel = IsActionArmed(clearKey) ? "再点一次确认：清空当前地点全部图层" : "清空当前地点图层";
                if (GUILayout.Button(clearLabel, _smallButtonStyle, GUILayout.ExpandWidth(true)))
                {
                    if (IsActionArmed(clearKey))
                    {
                        ClearSceneLayers();
                    }
                    else
                    {
                        ArmAction(clearKey, _sceneIndex);
                    }
                }
            }

            GUILayout.Space(4f);
        }

        private void DrawLayerInspector()
        {
            SceneProjectionProfile.SceneConfig scene = CurrentScene;
            SceneProjectionProfile.Layer layer = SelectedLayer;
            if (scene == null)
            {
                return;
            }

            if (layer == null)
            {
                GUILayout.Label("在上面的图层列表里选择一个图层，或点击“添加图层”开始。", _helpStyle);
                return;
            }

            DrawSeparator();
            GUILayout.Label("当前图层", _sectionStyle);

            GUILayout.BeginHorizontal();
            GUILayout.Label("名称", _labelStyle, GUILayout.Width(54f));
            string newLabel = GUILayout.TextField(layer.Label ?? "", _textFieldStyle, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
            if (newLabel != layer.Label)
            {
                layer.Label = newLabel;
                MarkMetadataMutated();
            }

            if (ToggleButton(!layer.Hidden, "参与投影（取消勾选则临时隐藏这一层）"))
            {
                layer.Hidden = !layer.Hidden;
                MarkMutated(true);
            }

            GUILayout.BeginHorizontal();
            Rect thumbRect = GUILayoutUtility.GetRect(44f, 44f, GUILayout.Width(44f), GUILayout.Height(44f));
            if (Event.current.type == EventType.Repaint)
            {
                DrawFilledRect(thumbRect, new Color(0.07f, 0.07f, 0.08f, 1f));
                if (layer.Mask != null)
                {
                    GUI.DrawTexture(thumbRect, layer.Mask, ScaleMode.ScaleToFit, true);
                }
            }

            GUILayout.BeginVertical();
            GUILayout.Label(layer.Mask != null ? layer.Mask.name : "遮罩：未选择", _labelStyle);
            if (GUILayout.Button(_showPalette ? "收起素材库" : "选择 / 更换素材", _smallButtonStyle, GUILayout.Width(136f)))
            {
                _showPalette = !_showPalette;
            }

            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            if (ToggleButton(layer.UseAlpha, "alpha 透明抠图（用透明通道挡光）"))
            {
                layer.UseAlpha = !layer.UseAlpha;
                MarkMutated(true);
            }

            bool previousEnabled = GUI.enabled;
            GUI.enabled = !layer.UseAlpha;
            if (ToggleButton(layer.WhiteIsOpaque, "灰度图：白色区域挡光（窗棂/百叶）"))
            {
                layer.WhiteIsOpaque = !layer.WhiteIsOpaque;
                MarkMutated(true);
            }

            GUI.enabled = previousEnabled;

            bool changed;
            float cutoff = FloatControl("阈值", layer.Cutoff, 0.01f, 0.99f, out changed);
            if (changed)
            {
                layer.Cutoff = cutoff;
                MarkMutated(false);
            }

            GUILayout.Space(2f);
            GUILayout.Label("位置（桌面坐标，X 向右，Y 向上）", _smallStyle);
            float x = FloatControl("X", layer.TablePosition.x, -PositionXLimit, PositionXLimit, out changed, true);
            if (changed)
            {
                layer.TablePosition = new Vector2(x, layer.TablePosition.y);
                MarkMutated(false);
            }

            float y = FloatControl("Y", layer.TablePosition.y, -PositionYLimit, PositionYLimit, out changed, true);
            if (changed)
            {
                layer.TablePosition = new Vector2(layer.TablePosition.x, y);
                MarkMutated(false);
            }

            GUILayout.Space(2f);
            GUILayout.Label("尺寸（桌面世界单位）", _smallStyle);
            float width = FloatControl("宽", layer.TableSize.x, MinSize, MaxSize, out changed, true);
            if (changed)
            {
                ApplyWidth(layer, width);
                MarkMutated(false);
            }

            float height = FloatControl("高", layer.TableSize.y, MinSize, MaxSize, out changed, true);
            if (changed)
            {
                ApplyHeight(layer, height);
                MarkMutated(false);
            }

            GUILayout.BeginHorizontal();
            if (ToggleButton(_lockAspect, "锁定宽高比"))
            {
                _lockAspect = !_lockAspect;
                if (_lockAspect)
                {
                    CaptureAspect();
                }
            }

            GUI.enabled = layer.Mask != null;
            if (GUILayout.Button("贴合贴图比例", _smallButtonStyle, GUILayout.Width(112f)))
            {
                float nativeWidth = layer.Mask.width;
                float nativeHeight = Mathf.Max(1f, layer.Mask.height);
                _aspectRatio = nativeWidth / nativeHeight;
                layer.TableSize = SizeFromWidth(layer.TableSize.x, _aspectRatio);
                MarkMutated(true);
            }

            GUI.enabled = previousEnabled;
            GUILayout.EndHorizontal();

            float rotation = FloatControl("旋转", layer.RotationDegrees, -180f, 180f, out changed, true);
            if (changed)
            {
                layer.RotationDegrees = rotation;
                MarkMutated(false);
            }

            float layerHeight = FloatControl("高度", layer.Height, MinLayerHeight, MaxLayerHeight, out changed, true);
            if (changed)
            {
                layer.Height = layerHeight;
                MarkMutated(false);
            }

            DrawRiskWarning(layer);

            if (_showPalette)
            {
                DrawPalette(layer);
            }

            GUILayout.Space(4f);
        }

        private void DrawRiskWarning(SceneProjectionProfile.Layer layer)
        {
            if (profile.UseCornerLight && CurrentScene != null && CurrentScene.CornerLightIntensity > 0.001f
                && profile.CornerLightHeight <= profile.ReceiverHeight + layer.Height + 0.02f)
            {
                GUILayout.Label("辅光高度不高于遮挡层高度，这一层不会显示影子。请降低“高度”或抬高左上辅光。", _warningStyle);
            }
        }

        private void ApplyWidth(SceneProjectionProfile.Layer layer, float width)
        {
            if (_lockAspect)
            {
                layer.TableSize = SizeFromWidth(width, _aspectRatio);
            }
            else
            {
                layer.TableSize = new Vector2(Mathf.Clamp(width, MinSize, MaxSize), layer.TableSize.y);
            }

            _aspectRatio = layer.TableSize.x / Mathf.Max(0.0001f, layer.TableSize.y);
        }

        private void ApplyHeight(SceneProjectionProfile.Layer layer, float height)
        {
            if (_lockAspect)
            {
                layer.TableSize = SizeFromHeight(height, _aspectRatio);
            }
            else
            {
                layer.TableSize = new Vector2(layer.TableSize.x, Mathf.Clamp(height, MinSize, MaxSize));
            }

            _aspectRatio = layer.TableSize.x / Mathf.Max(0.0001f, layer.TableSize.y);
        }

        private static Vector2 SizeFromWidth(float width, float aspectRatio)
        {
            float ratio = Mathf.Max(0.0001f, aspectRatio);
            width = Mathf.Clamp(width, MinSize, MaxSize);
            float height = width / ratio;
            if (height < MinSize)
            {
                height = MinSize;
                width = Mathf.Min(MaxSize, height * ratio);
            }
            else if (height > MaxSize)
            {
                height = MaxSize;
                width = Mathf.Max(MinSize, height * ratio);
            }

            return new Vector2(width, height);
        }

        private static Vector2 SizeFromHeight(float height, float aspectRatio)
        {
            float ratio = Mathf.Max(0.0001f, aspectRatio);
            height = Mathf.Clamp(height, MinSize, MaxSize);
            float width = height * ratio;
            if (width < MinSize)
            {
                width = MinSize;
                height = Mathf.Min(MaxSize, width / ratio);
            }
            else if (width > MaxSize)
            {
                width = MaxSize;
                height = Mathf.Max(MinSize, width / ratio);
            }

            return new Vector2(width, height);
        }

        private void DrawPalette(SceneProjectionProfile.Layer layer)
        {
            GUILayout.Space(4f);
            GUILayout.Label("素材库（遮罩 / 透明抠图）", _smallStyle);
            _paletteSearch = GUILayout.TextField(_paletteSearch ?? "", _textFieldStyle, GUILayout.ExpandWidth(true));
            GUILayout.Space(2f);

            if (_choices.Count == 0)
            {
                GUILayout.Label("没有找到可用的遮罩素材。", _warningStyle);
                return;
            }

            _paletteScroll = GUILayout.BeginScrollView(
                _paletteScroll,
                false,
                true,
                GUIStyle.none,
                GUI.skin.verticalScrollbar,
                GUILayout.Height(248f));

            bool any = false;
            int column = 0;
            for (int i = 0; i < _choices.Count; i++)
            {
                MaskChoice choice = _choices[i];
                if (!PaletteMatches(choice))
                {
                    continue;
                }

                if (column == 0)
                {
                    GUILayout.BeginHorizontal();
                }

                DrawPaletteCell(layer, choice);
                any = true;
                column++;
                if (column == 2)
                {
                    GUILayout.EndHorizontal();
                    column = 0;
                }
            }

            if (column > 0)
            {
                GUILayout.Space(PaletteCellWidth);
                GUILayout.EndHorizontal();
            }

            if (!any)
            {
                GUILayout.Label("没有匹配的素材。", _helpStyle);
            }

            GUILayout.EndScrollView();
            GUILayout.Space(2f);
        }

        private bool PaletteMatches(MaskChoice choice)
        {
            if (choice == null)
            {
                return false;
            }

            if (string.IsNullOrEmpty(_paletteSearch))
            {
                return true;
            }

            return choice.DisplayName.IndexOf(_paletteSearch, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void DrawPaletteCell(SceneProjectionProfile.Layer layer, MaskChoice choice)
        {
            Rect cell = GUILayoutUtility.GetRect(
                PaletteCellWidth,
                82f,
                GUILayout.Width(PaletteCellWidth),
                GUILayout.Height(82f));

            if (Event.current.type == EventType.Repaint)
            {
                bool selected = layer.Mask == choice.Texture;
                DrawFilledRect(cell, selected ? new Color(0.35f, 0.25f, 0.13f, 1f) : new Color(0.11f, 0.12f, 0.14f, 1f));
                Rect thumbnail = new Rect(cell.x + 4f, cell.y + 4f, cell.width - 8f, 54f);
                DrawFilledRect(thumbnail, new Color(0.055f, 0.06f, 0.07f, 1f));
                GUI.color = Color.white;
                GUI.DrawTexture(thumbnail, choice.Texture, ScaleMode.ScaleToFit, true);
                GUI.Label(new Rect(cell.x + 4f, cell.y + 59f, cell.width - 8f, 20f), choice.DisplayName, _smallStyle);
            }

            if (GUI.Button(cell, GUIContent.none, GUIStyle.none))
            {
                AssignMask(layer, choice);
            }
        }

        private void DrawLightSection()
        {
            if (profile == null)
            {
                return;
            }

            DrawSeparator();
            if (GUILayout.Button((_showLightSection ? "▾ " : "▸ ") + "左上角辅光（全局参数 + 当前地点强度）", _foldoutStyle, GUILayout.ExpandWidth(true)))
            {
                _showLightSection = !_showLightSection;
            }

            if (!_showLightSection)
            {
                return;
            }

            if (ToggleButton(profile.UseCornerLight, "启用左上角投影辅光"))
            {
                profile.UseCornerLight = !profile.UseCornerLight;
                MarkMutated(true);
            }

            GUILayout.Label("辅光是让左上角影子清晰可见的关键；它只在左上角照射。", _helpStyle);
            SceneProjectionProfile.SceneConfig scene = CurrentScene;
            if (scene != null)
            {
                bool changed;
                float intensity = FloatControl("强度", scene.CornerLightIntensity, 0f, 4f, out changed);
                if (changed)
                {
                    scene.CornerLightIntensity = intensity;
                    MarkMutated(true);
                }

                GUILayout.BeginHorizontal();
                GUILayout.Label("颜色", _labelStyle, GUILayout.Width(54f));
                Color newColor = UnityEditor.EditorGUILayout.ColorField(scene.CornerLightColor, GUILayout.Width(120f));
                GUILayout.EndHorizontal();
                if (newColor != scene.CornerLightColor)
                {
                    scene.CornerLightColor = newColor;
                    MarkMutated(true);
                }
            }

            GUILayout.Label("以下参数对所有地点生效。", _smallStyle);

            bool globalChanged;
            float lightX = FloatControl("光位 X", profile.CornerLightTablePosition.x, -PositionXLimit, PositionXLimit, out globalChanged, true);
            if (globalChanged)
            {
                profile.CornerLightTablePosition = new Vector2(lightX, profile.CornerLightTablePosition.y);
                MarkMutated(true);
            }

            float lightY = FloatControl("光位 Y", profile.CornerLightTablePosition.y, -PositionYLimit, PositionYLimit, out globalChanged, true);
            if (globalChanged)
            {
                profile.CornerLightTablePosition = new Vector2(profile.CornerLightTablePosition.x, lightY);
                MarkMutated(true);
            }

            float lightHeight = FloatControl("离桌高", profile.CornerLightHeight, 0.2f, 4f, out globalChanged, true);
            if (globalChanged)
            {
                profile.CornerLightHeight = lightHeight;
                MarkMutated(true);
            }

            float lightRange = FloatControl("射程", profile.CornerLightRange, 1f, 6f, out globalChanged);
            if (globalChanged)
            {
                profile.CornerLightRange = lightRange;
                MarkMutated(true);
            }

            float spotAngle = FloatControl("外锥角", profile.CornerLightSpotAngle, 20f, 120f, out globalChanged, true);
            if (globalChanged)
            {
                profile.CornerLightSpotAngle = spotAngle;
                profile.CornerLightInnerSpotAngle = Mathf.Min(profile.CornerLightInnerSpotAngle, Mathf.Max(0f, profile.CornerLightSpotAngle - 1f));
                MarkMutated(true);
            }

            float innerAngle = FloatControl(
                "内锥角",
                profile.CornerLightInnerSpotAngle,
                0f,
                Mathf.Max(0f, profile.CornerLightSpotAngle - 1f),
                out globalChanged,
                true);
            if (globalChanged)
            {
                profile.CornerLightInnerSpotAngle = innerAngle;
                MarkMutated(true);
            }

            float shadowStrength = FloatControl("阴影强度", profile.CornerLightShadowStrength, 0f, 1f, out globalChanged);
            if (globalChanged)
            {
                profile.CornerLightShadowStrength = shadowStrength;
                MarkMutated(true);
            }

            GUILayout.Space(4f);
        }

        private void DrawFooter()
        {
            DrawSeparator();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("保存草稿", _buttonStyle))
            {
                SaveDraft();
                ShowStatus("草稿已保存：" + (profile != null ? profile.name : "SceneProjectionLab"));
            }

            GUI.backgroundColor = new Color(0.95f, 0.62f, 0.30f, 1f);
            if (GUILayout.Button("应用到游戏", _buttonStyle))
            {
                ApplyCurrentSceneToGame();
            }

            GUI.backgroundColor = Color.white;
            GUILayout.EndHorizontal();

            string restoreKey = "restore:" + _sceneIndex;
            string restoreLabel = IsActionArmed(restoreKey)
                ? "再点一次确认：丢弃草稿当前地点，从游戏配置还原"
                : "从游戏配置还原当前地点";
            if (GUILayout.Button(restoreLabel, _smallButtonStyle, GUILayout.ExpandWidth(true)))
            {
                if (IsActionArmed(restoreKey))
                {
                    RestoreCurrentSceneFromGame();
                }
                else
                {
                    ArmAction(restoreKey, _sceneIndex);
                }
            }

            if (!string.IsNullOrEmpty(_status))
            {
                GUILayout.Label(_status, _warningStyle);
            }

            GUILayout.Label("草稿：" + (_savePending ? "修改待自动保存…" : "已自动保存"), _smallStyle);
            GUILayout.Label(
                "游戏配置：" + (_isDirtyAgainstGame ? "当前地点尚未应用（点“应用到游戏”）" : "当前地点已同步"),
                _isDirtyAgainstGame ? _warningStyle : _smallStyle);
            GUILayout.Space(10f);
        }

        private void DrawSeparator()
        {
            Rect rect = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true), GUILayout.Height(1f));
            if (Event.current.type == EventType.Repaint)
            {
                DrawFilledRect(rect, new Color(1f, 1f, 1f, 0.11f));
            }

            GUILayout.Space(2f);
        }

        private bool ToggleButton(bool value, string label, params GUILayoutOption[] options)
        {
            GUIStyle style = value ? _toggleOnStyle : _toggleOffStyle;
            return GUILayout.Button((value ? "■ " : "□ ") + label, style, options);
        }

        private float FloatControl(string label, float value, float min, float max, out bool changed, bool editable = false)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _labelStyle, GUILayout.Width(58f));
            float slider = GUILayout.HorizontalSlider(Mathf.Clamp(value, min, max), min, max, GUILayout.ExpandWidth(true));
            float result = slider;
            if (editable)
            {
                float field = UnityEditor.EditorGUILayout.DelayedFloatField(value, GUILayout.Width(62f));
                if (!Mathf.Approximately(field, value))
                {
                    result = field;
                }
            }
            else
            {
                GUILayout.Label(value.ToString("0.###", CultureInfo.InvariantCulture), _smallStyle, GUILayout.Width(62f));
            }

            GUILayout.EndHorizontal();
            result = Mathf.Clamp(result, min, max);
            changed = !Mathf.Approximately(result, value);
            return result;
        }

        private void EnsureStyles()
        {
            if (_stylesReady)
            {
                return;
            }

            _stylesReady = true;
            _font = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Noto Sans CJK SC", "Arial" },
                16);

            _buttonBackground = MakeSolidTexture(new Color(0.14f, 0.15f, 0.17f, 1f));
            _buttonHoverBackground = MakeSolidTexture(new Color(0.22f, 0.24f, 0.28f, 1f));
            _buttonActiveBackground = MakeSolidTexture(new Color(0.30f, 0.33f, 0.39f, 1f));
            _toggleOffBackground = MakeSolidTexture(new Color(0.12f, 0.13f, 0.15f, 1f));
            _toggleOnBackground = MakeSolidTexture(new Color(0.44f, 0.31f, 0.17f, 1f));
            _textFieldBackground = MakeSolidTexture(new Color(0.10f, 0.11f, 0.13f, 1f));
            _textFieldFocusBackground = MakeSolidTexture(new Color(0.15f, 0.16f, 0.20f, 1f));

            _titleStyle = CreateLabelStyle(19, LabelColor, FontStyle.Bold);
            _sectionStyle = CreateLabelStyle(12, AccentColor, FontStyle.Bold);
            _labelStyle = CreateLabelStyle(13, LabelColor, FontStyle.Normal);
            _smallStyle = CreateLabelStyle(11, MutedColor, FontStyle.Normal);
            _helpStyle = CreateLabelStyle(11, MutedColor, FontStyle.Normal);
            _helpStyle.wordWrap = true;
            _tagStyle = CreateLabelStyle(12, LabelColor, FontStyle.Normal);
            _guideLabelStyle = CreateLabelStyle(11, new Color(0.72f, 0.93f, 1f, 0.95f), FontStyle.Normal);
            _warningStyle = CreateLabelStyle(11, new Color(1f, 0.72f, 0.38f, 1f), FontStyle.Normal);
            _warningStyle.wordWrap = true;

            _buttonStyle = CreateButtonStyle(13, _buttonBackground, _buttonHoverBackground, _buttonActiveBackground, TextAnchor.MiddleCenter);
            _smallButtonStyle = CreateButtonStyle(11, _buttonBackground, _buttonHoverBackground, _buttonActiveBackground, TextAnchor.MiddleCenter);
            _smallButtonStyle.fixedHeight = 22f;
            _layerButtonStyle = CreateButtonStyle(12, _buttonBackground, _buttonHoverBackground, _buttonActiveBackground, TextAnchor.MiddleLeft);
            _layerButtonStyle.fixedHeight = 24f;
            _layerButtonStyle.clipping = TextClipping.Clip;

            _toggleOffStyle = CreateButtonStyle(12, _toggleOffBackground, _buttonHoverBackground, _buttonActiveBackground, TextAnchor.MiddleLeft);
            _toggleOffStyle.fixedHeight = 24f;
            _toggleOffStyle.clipping = TextClipping.Clip;
            _toggleOnStyle = CreateButtonStyle(12, _toggleOnBackground, _buttonHoverBackground, _buttonActiveBackground, TextAnchor.MiddleLeft);
            _toggleOnStyle.fixedHeight = 24f;
            _toggleOnStyle.clipping = TextClipping.Clip;

            _foldoutStyle = CreateButtonStyle(12, _buttonBackground, _buttonHoverBackground, _buttonActiveBackground, TextAnchor.MiddleLeft);
            _foldoutStyle.fixedHeight = 24f;
            _foldoutStyle.clipping = TextClipping.Clip;

            _textFieldStyle = new GUIStyle();
            _textFieldStyle.font = _font;
            _textFieldStyle.fontSize = 13;
            _textFieldStyle.alignment = TextAnchor.MiddleLeft;
            _textFieldStyle.normal.background = _textFieldBackground;
            _textFieldStyle.hover.background = _textFieldFocusBackground;
            _textFieldStyle.focused.background = _textFieldFocusBackground;
            _textFieldStyle.active.background = _textFieldFocusBackground;
            _textFieldStyle.normal.textColor = LabelColor;
            _textFieldStyle.hover.textColor = LabelColor;
            _textFieldStyle.focused.textColor = LabelColor;
            _textFieldStyle.active.textColor = LabelColor;
            _textFieldStyle.padding = new RectOffset(6, 6, 2, 2);
            _textFieldStyle.fixedHeight = 22f;
            _textFieldStyle.clipping = TextClipping.Clip;
        }

        private GUIStyle CreateLabelStyle(int fontSize, Color color, FontStyle fontStyle)
        {
            var style = new GUIStyle();
            style.font = _font;
            style.fontSize = fontSize;
            style.fontStyle = fontStyle;
            style.alignment = TextAnchor.MiddleLeft;
            style.wordWrap = false;
            style.richText = true;
            style.normal.textColor = color;
            style.hover.textColor = color;
            style.active.textColor = color;
            style.focused.textColor = color;
            style.padding = new RectOffset(0, 0, 1, 1);
            return style;
        }

        private GUIStyle CreateButtonStyle(
            int fontSize,
            Texture2D normal,
            Texture2D hover,
            Texture2D active,
            TextAnchor alignment)
        {
            var style = new GUIStyle();
            style.font = _font;
            style.fontSize = fontSize;
            style.alignment = alignment;
            style.normal.background = normal;
            style.hover.background = hover;
            style.active.background = active;
            style.focused.background = normal;
            style.onNormal.background = normal;
            style.onHover.background = hover;
            style.onActive.background = active;
            style.onFocused.background = normal;
            style.normal.textColor = LabelColor;
            style.hover.textColor = LabelColor;
            style.active.textColor = LabelColor;
            style.focused.textColor = LabelColor;
            style.onNormal.textColor = LabelColor;
            style.onHover.textColor = LabelColor;
            style.onActive.textColor = LabelColor;
            style.onFocused.textColor = LabelColor;
            style.border = new RectOffset(0, 0, 0, 0);
            style.margin = new RectOffset(2, 2, 2, 2);
            style.padding = new RectOffset(6, 6, 2, 2);
            style.fixedHeight = fontSize + 10f;
            style.clipping = TextClipping.Clip;
            return style;
        }

        private static Texture2D MakeSolidTexture(Color color)
        {
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixel(0, 0, color);
            texture.Apply();
            return texture;
        }

        private void DestroyStyleAssets()
        {
            DestroyObject(_buttonBackground);
            DestroyObject(_buttonHoverBackground);
            DestroyObject(_buttonActiveBackground);
            DestroyObject(_toggleOffBackground);
            DestroyObject(_toggleOnBackground);
            DestroyObject(_textFieldBackground);
            DestroyObject(_textFieldFocusBackground);
            DestroyObject(_font);
            _buttonBackground = null;
            _buttonHoverBackground = null;
            _buttonActiveBackground = null;
            _toggleOffBackground = null;
            _toggleOnBackground = null;
            _textFieldBackground = null;
            _textFieldFocusBackground = null;
            _font = null;
            _stylesReady = false;
        }

        private static void DestroyObject(UnityEngine.Object value)
        {
            if (value == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(value);
            }
            else
            {
                DestroyImmediate(value);
            }
        }

        private static void DrawFilledRect(Rect rect, Color color)
        {
            Color oldColor = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = oldColor;
        }

        private static void DrawGuiFrame(Rect rect, Color color, float width)
        {
            DrawFilledRect(new Rect(rect.xMin, rect.yMin, rect.width, width), color);
            DrawFilledRect(new Rect(rect.xMin, rect.yMax - width, rect.width, width), color);
            DrawFilledRect(new Rect(rect.xMin, rect.yMin, width, rect.height), color);
            DrawFilledRect(new Rect(rect.xMax - width, rect.yMin, width, rect.height), color);
        }

        private static void DrawGuiQuad(Vector2[] corners, Color color)
        {
            // 用一条细线填充代替真正的多边形；选择状态已经有边框，填充只做轻微高亮。
            if (corners == null || corners.Length != 4)
            {
                return;
            }

            DrawGuiLine(corners[0], corners[1], color, 8f);
            DrawGuiLine(corners[1], corners[2], color, 8f);
            DrawGuiLine(corners[2], corners[3], color, 8f);
            DrawGuiLine(corners[3], corners[0], color, 8f);
        }

        private static void DrawGuiLine(Vector2 from, Vector2 to, Color color, float width)
        {
            Vector2 delta = to - from;
            float length = delta.magnitude;
            if (length < 0.01f)
            {
                return;
            }

            Matrix4x4 oldMatrix = GUI.matrix;
            Color oldColor = GUI.color;
            float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            GUIUtility.RotateAroundPivot(angle, from);
            GUI.color = color;
            GUI.DrawTexture(new Rect(from.x, from.y - width * 0.5f, length, width), Texture2D.whiteTexture);
            GUI.matrix = oldMatrix;
            GUI.color = oldColor;
        }

        private static void DrawGuiCircle(Vector2 center, float radius, Color color, float width, int segments)
        {
            segments = Mathf.Max(6, segments);
            Vector2 previous = center + new Vector2(radius, 0f);
            for (int i = 1; i <= segments; i++)
            {
                float angle = (i / (float)segments) * Mathf.PI * 2f;
                Vector2 next = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                DrawGuiLine(previous, next, color, width);
                previous = next;
            }
        }
#endif

#if !UNITY_EDITOR
        private void OnGUI()
        {
            GUI.Label(new Rect(20f, 20f, 600f, 30f), "Scene Projection Lab Studio is available in the Unity Editor.");
        }
#endif
    }
}
