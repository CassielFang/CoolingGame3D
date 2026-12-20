using System;
using System.Collections;
using System.Collections.Generic;
using CoolingGame.Core;
using CoolingGame.Runtime.Data;
using CoolingGame.Runtime.Presentation;
using CoolingGame.Runtime.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace FocusTest
{
    /// <summary>
    /// 【测试项】Main / FocusLab 的进度跳转面板：运行时同时按 G+M 开关。
    ///
    /// 三个按钮：开局 / 第二阶段（ST2，教堂，S04 Go 之前）/ 逮捕嫌疑人回到警局之后（ST3）。
    /// 跳转做法见 <see cref="FocusTestJump"/>：重载当前场景，再在 TableInteraction 订阅事件之前
    /// 把流程实际操作到目标点，所以不会播中间那些剧情和发牌动画。
    ///
    /// 落点前被回放跳过的阶段转场对白（ST1 完成 → ST2 开场黑屏 → ST2 完成 → …，不含开场黑屏）
    /// 由 FocusTestJump 按流程触发顺序记下；开启自动播放时这里按同一顺序补播，不硬编码任何对白 Id。
    /// 注意 P01/P02 不是 ST2 自动发放的：落点第二阶段时它们尚未上桌，要先对 S04 做 Go（R016）。
    ///
    /// 场景里不放任何对象：进入 Play 且当前场景是 Main（或 FocusLab）时自动创建，并跨场景重载保留。
    /// 在 Main 里跳转后会自动跳过「按任意键进入」的封面，直接落到目标进度。
    /// 删除测试项时：删掉本文件和 FocusTestJump.cs，再撤掉 TableInteraction 里的 EditorBeforeSubscribe 钩子。
    /// </summary>
    public sealed class FocusTestPanel : MonoBehaviour
    {
        private static readonly string[] TestScenes = { "Main", "FocusLab" };

        // 高于普通 HUD 和所有模态层（对白 30），低于暂停/设置那类全屏控制（500）。
        private const int CanvasSortingOrder = 40;

        private static readonly Color PanelColor = new Color(0.078f, 0.086f, 0.110f, 0.98f);
        private static readonly Color TitleColor = new Color(0.96f, 0.94f, 0.90f);
        private static readonly Color HintColor = new Color(0.60f, 0.64f, 0.70f);
        private static readonly Color CaptionColor = new Color(0.46f, 0.50f, 0.57f);
        private static readonly Color StatusColor = new Color(0.76f, 0.80f, 0.87f);
        private static readonly Color AccentColor = new Color(0.85f, 0.66f, 0.35f);
        private static readonly Color ButtonColor = new Color(0.118f, 0.129f, 0.161f);
        private static readonly Color ButtonHoverColor = new Color(0.176f, 0.198f, 0.243f);
        private static readonly Color ButtonPressedColor = new Color(0.090f, 0.098f, 0.118f);
        private static readonly Color ButtonTextColor = new Color(0.95f, 0.93f, 0.88f);
        private static readonly Color SubtitleColor = new Color(0.62f, 0.66f, 0.73f);

        private GameObject _scrim;
        private GameObject _panelObject;
        private TextMeshProUGUI _status;
        private Button _startButton;
        private Button _stage2Button;
        private Button _stage3Button;
        private Button _creditsButton;
        private Button _vnButton;

        private bool _visible;
        private bool _chordWasPressed;
        private bool _jumping;
        private bool _autoPlayReplayed = true;
        private bool _oldButtonDisabled;
        private float _nextOldButtonCheck;
        private float _nextStatusRefresh;

        // 自动补播队列：回放期间被跳过的阶段转场对白，播完一段由 DialogueOverlay.Finished 接下一段。
        private DialogueOverlay _replayOverlay;
        private DialogueScript[] _replayPlaylist;
        private int _replayPlaylistIndex;

        /// <summary>
        /// 钩子必须在 TableInteraction.Start 之前装好，所以放在场景加载前；
        /// 面板本身仍然在场景加载完再建。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InstallHookBeforeSceneLoad()
        {
            if (Application.isPlaying)
            {
                FocusTestJump.Install();
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoCreateInTestScene()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            if (!IsTestScene(SceneManager.GetActiveScene().name))
            {
                return;
            }

            if (FindAnyObjectByType<FocusTestPanel>(FindObjectsInactive.Include) != null)
            {
                return;
            }

            var root = new GameObject(
                "[TestItem] Focus Test Panel",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster),
                typeof(FocusTestPanel));
            root.transform.SetAsLastSibling();
        }

        private static bool IsTestScene(string sceneName)
        {
            for (int i = 0; i < TestScenes.Length; i++)
            {
                if (string.Equals(sceneName, TestScenes[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            FocusTestJump.Install();

            var canvas = GetComponent<Canvas>();
            if (canvas == null)
            {
                canvas = gameObject.AddComponent<Canvas>();
            }
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = CanvasSortingOrder;

            var scaler = GetComponent<CanvasScaler>();
            if (scaler == null)
            {
                scaler = gameObject.AddComponent<CanvasScaler>();
            }
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            if (GetComponent<GraphicRaycaster>() == null)
            {
                gameObject.AddComponent<GraphicRaycaster>();
            }

            BuildPanel();
            SetPanelVisible(false);
        }

        private void OnDestroy()
        {
            StopReplayPlaylist();
            FocusTestJump.Uninstall();
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            bool chordPressed = keyboard != null && keyboard.gKey.isPressed && keyboard.mKey.isPressed;

            if (chordPressed && !_chordWasPressed)
            {
                SetPanelVisible(!_visible);
            }

            _chordWasPressed = chordPressed;

            if (Time.unscaledTime >= _nextOldButtonCheck)
            {
                _nextOldButtonCheck = Time.unscaledTime + 1f;
                DisableOldTestButtonOnce();
            }

            if (_visible && Time.unscaledTime >= _nextStatusRefresh)
            {
                _nextStatusRefresh = Time.unscaledTime + 0.25f;
                RefreshStatus();
            }
        }

        /// <summary>旧的 G+M 测试按钮和这个面板抢同一个快捷键，面板出现后把它关掉。</summary>
        private void DisableOldTestButtonOnce()
        {
            if (_oldButtonDisabled)
            {
                return;
            }

            var olds = FindObjectsByType<TestSt2VnButton>(FindObjectsInactive.Include);
            if (olds.Length == 0)
            {
                return;
            }

            foreach (TestSt2VnButton old in olds)
            {
                old.enabled = false;
            }

            _oldButtonDisabled = true;
        }

        private void SetPanelVisible(bool visible)
        {
            _visible = visible;
            if (_scrim != null)
            {
                _scrim.SetActive(visible);
            }

            if (_panelObject != null)
            {
                _panelObject.SetActive(visible);
            }

            if (visible)
            {
                RefreshStatus();
            }
        }

        private void RefreshStatus()
        {
            if (_status == null)
            {
                return;
            }

            if (_jumping)
            {
                _status.text = "跳转中：正在重载当前场景…";
                return;
            }

            string error = FocusTestJump.Error;
            if (!string.IsNullOrEmpty(error))
            {
                _status.text = "失败：" + error;
                return;
            }

            _status.text = "当前进度点：" + Describe(FocusTestJump.Landed)
                + "\n跳转 = 重载当前场景，并按该进度重建桌面。";
        }

        private static string Describe(ProgressPoint point)
        {
            switch (point)
            {
                case ProgressPoint.Stage2:
                    return "第二阶段（ST2 · 地点警察局）";
                case ProgressPoint.Stage3:
                    return "逮捕嫌疑人 · 回到警局";
                default:
                    return "开局";
            }
        }

        // ────────────────────────────────────────────────────────────────
        // 跳转
        // ────────────────────────────────────────────────────────────────

        private void RequestJump(ProgressPoint point)
        {
            if (_jumping)
            {
                return;
            }

            StartCoroutine(JumpRoutine(point));
        }

        private IEnumerator JumpRoutine(ProgressPoint point)
        {
            _jumping = true;
            SetButtonsInteractable(false);
            RefreshStatus();
            StopReplayPlaylist();

            FocusTestJump.Request(point);

            // 等场景重载 + TableInteraction 初始化完（它初始化时会套用跳进度状态）。
            yield return null;
            yield return null;
            yield return null;

            // Main 里重载后还会盖一层「按任意键进入」的封面：跳转后自动跳过，直接落到目标进度。
            yield return SkipCoverWhenReady();

            if (point != ProgressPoint.Start)
            {
                TableEnvironment environment = FindAnyObjectByType<TableEnvironment>(FindObjectsInactive.Include);
                if (environment != null)
                {
                    // ST2 已改回从警察局开始（S04 票由玩家自己 Go 合成去教堂），ST3 也是 S00。
                    environment.ApplyById("S00");
                }
            }

            bool replayStarted = false;
            if (point != ProgressPoint.Start
                && _autoPlayReplayed
                && string.IsNullOrEmpty(FocusTestJump.Error))
            {
                // 回放期间被跳过的阶段转场对白：第二阶段是「ST1 完成 → ST2 开场黑屏」，
                // 第三阶段还会接上「ST2 完成」；顺序完全由流程触发记录决定，这里不写死 Id。
                IReadOnlyList<string> dialogueIds = FocusTestJump.ReplayedDialogueIds;
                if (dialogueIds.Count > 0)
                {
                    // 阶段剧情是全屏的，先收起面板再播，免得盖住对白；播完也不自动弹出，按 G+M 再看。
                    SetPanelVisible(false);
                    replayStarted = PlayReplayedDialogues(dialogueIds);
                }
            }

            // 如果落点有延迟到开场对白之后才发的牌（例如 ST2 的四张），
            // 补播自然结束时由 PlayNextReplayDialogue 释放；这里覆盖“不需要补播/补播没启动”的情况。
            if (!replayStarted)
            {
                ReleasePendingStageCards();
            }

            _jumping = false;
            SetButtonsInteractable(true);
            RefreshStatus();
        }

        /// <summary>
        /// Main 跳转后场景会重新盖一层封面。等它出现后调用 <see cref="MainMenuPanel.SkipCover"/>，
        /// 让测试者直接看到目标进度，而不是再按一次任意键。
        /// </summary>
        private static IEnumerator SkipCoverWhenReady()
        {
            // 只有带主菜单封面的场景（Main）才需要跳过；FocusLab 没有封面，直接跳过这一段。
            MainMenuPanel menu = FindAnyObjectByType<MainMenuPanel>(FindObjectsInactive.Include);
            if (menu == null)
            {
                yield break;
            }

            float timeout = 3f;
            while (timeout > 0f && !MainMenuPanel.IsCoverVisible)
            {
                timeout -= Time.unscaledDeltaTime;
                yield return null;
            }

            if (menu != null)
            {
                menu.SkipCover();
            }

            // 让封面销毁、桌面重新显示，再继续后面的步骤。
            yield return null;
            yield return null;
        }

        /// <summary>
        /// 按顺序补播落点前错过的阶段转场对白（来自 <see cref="FocusTestJump.ReplayedDialogueIds"/>）。
        /// 每段播完由 DialogueOverlay.Finished 接下一段，避免刚落地就挤在一起或互相覆盖。
        /// </summary>
        private bool PlayReplayedDialogues(IReadOnlyList<string> dialogueIds)
        {
            DialogueOverlay overlay = FindAnyObjectByType<DialogueOverlay>(FindObjectsInactive.Include);
            if (overlay == null)
            {
                Debug.LogWarning("[测试面板] 没找到 DialogueOverlay，跳过自动补播。");
                return false;
            }

            if (overlay.IsPlaying)
            {
                Debug.LogWarning("[测试面板] 已有对白正在播放，跳过自动补播。");
                return false;
            }

            try
            {
                CaseBundle bundle = CaseContent.Load();
                var playlist = new List<DialogueScript>(dialogueIds.Count);
                foreach (string id in dialogueIds)
                {
                    DialogueScript script = bundle.FindDialogue(id);
                    if (script != null && script.Lines != null && script.Lines.Count > 0)
                    {
                        playlist.Add(script);
                    }
                    else
                    {
                        // 数据里引用了但找不到/没有台词的对白跳过，不让整个补播队列卡住。
                        Debug.LogWarning("[测试面板] 找不到可补播的剧情，跳过：" + id);
                    }
                }

                if (playlist.Count == 0)
                {
                    return false;
                }

                StopReplayPlaylist();
                _replayOverlay = overlay;
                _replayPlaylist = playlist.ToArray();
                _replayPlaylistIndex = 0;
                overlay.Finished += OnReplayDialogueFinished;
                PlayNextReplayDialogue();
                return true;
            }
            catch (Exception exception)
            {
                StopReplayPlaylist();
                Debug.LogError("[测试面板] 自动补播剧情失败：" + exception.Message);
                return false;
            }
        }

        private void OnReplayDialogueFinished()
        {
            PlayNextReplayDialogue();
        }

        private void PlayNextReplayDialogue()
        {
            if (_replayOverlay == null || _replayPlaylist == null)
            {
                return;
            }

            if (_replayPlaylistIndex >= _replayPlaylist.Length)
            {
                StopReplayPlaylist();
                // 补播（ST2 的 VN27 等）自然播完，此时才让流程把延迟的牌发给玩家。
                ReleasePendingStageCards();
                return;
            }

            DialogueScript script = _replayPlaylist[_replayPlaylistIndex];
            _replayPlaylistIndex++;
            _replayOverlay.Play(script);
        }

        /// <summary>测试面板的回放不走 TableInteraction 的对白队列，播完后由这里释放延迟发牌。</summary>
        private static void ReleasePendingStageCards()
        {
            TableInteraction table = FindAnyObjectByType<TableInteraction>(FindObjectsInactive.Include);
            if (table != null)
            {
                table.ReleaseDeferredCardGrants();
            }
        }

        private void StopReplayPlaylist()
        {
            if (_replayOverlay != null)
            {
                _replayOverlay.Finished -= OnReplayDialogueFinished;
            }

            _replayOverlay = null;
            _replayPlaylist = null;
            _replayPlaylistIndex = 0;
        }

        private void SetButtonsInteractable(bool interactable)
        {
            if (_startButton != null) _startButton.interactable = interactable;
            if (_stage2Button != null) _stage2Button.interactable = interactable;
            if (_stage3Button != null) _stage3Button.interactable = interactable;
            if (_creditsButton != null) _creditsButton.interactable = interactable;
            if (_vnButton != null) _vnButton.interactable = interactable;
        }

        // ────────────────────────────────────────────────────────────────
        // UI
        // ────────────────────────────────────────────────────────────────

        private void BuildPanel()
        {
            // 全屏压暗层：面板出现时把桌面压暗，顺便挡住误点。
            var scrimObject = new GameObject("Scrim", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            scrimObject.transform.SetParent(transform, false);
            var scrimRect = (RectTransform)scrimObject.transform;
            scrimRect.anchorMin = Vector2.zero;
            scrimRect.anchorMax = Vector2.one;
            scrimRect.offsetMin = Vector2.zero;
            scrimRect.offsetMax = Vector2.zero;
            var scrimImage = scrimObject.GetComponent<Image>();
            scrimImage.color = new Color(0f, 0f, 0f, 0.55f);
            scrimImage.raycastTarget = true;
            _scrim = scrimObject;

            _panelObject = new GameObject(
                "Panel",
                typeof(RectTransform),
                typeof(Image),
                typeof(Outline),
                typeof(VerticalLayoutGroup),
                typeof(ContentSizeFitter));
            _panelObject.transform.SetParent(transform, false);
            _panelObject.transform.SetAsLastSibling();

            var panelRect = (RectTransform)_panelObject.transform;
            panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.anchoredPosition = Vector2.zero;
            panelRect.sizeDelta = new Vector2(620f, 0f);

            var background = _panelObject.GetComponent<Image>();
            background.color = PanelColor;

            var outline = _panelObject.GetComponent<Outline>();
            outline.effectColor = new Color(1f, 1f, 1f, 0.12f);
            outline.effectDistance = new Vector2(1f, -1f);

            var layout = _panelObject.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(26, 26, 22, 20);
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var fitter = _panelObject.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            CreateLabel("Title", "进度跳转", 26f, TitleColor, 34f, FontStyles.Bold);
            CreateDivider();
            CreateLabel("Hint", "按 G+M 收起 · 跳转会重载当前场景 · 本作没有存档，不会改动任何数据", 13f, HintColor, 20f, FontStyles.Normal);
            CreateSpacer(6f);

            _startButton = CreateButton("01", "回到开局", "从 ST1 重新开始，桌面是干净的", () => RequestJump(ProgressPoint.Start));
            _stage2Button = CreateButton("02", "第二阶段 · ST2 开场", "Q03 已填完 · 地点警局 · S04 票已发（P01/P02 尚未上桌）", () => RequestJump(ProgressPoint.Stage2));
            _stage3Button = CreateButton("03", "逮捕嫌疑人 · 回到警局", "VN02 已播 · Q05 刚出现 · 地点警局", () => RequestJump(ProgressPoint.Stage3));
            _creditsButton = CreateButton("04", "结尾滚动字幕 · 预览", "直接播放结局滚动字幕（章首背景 + 制作名单），播完自动收起", RequestEndingCreditsPreview);

            CreateDivider();
            _vnButton = CreateButton(string.Empty, string.Empty, string.Empty, ToggleAutoPlayReplayed);

            CreateDivider();
            CreateLabel("StatusCaption", "状态", 11f, CaptionColor, 16f, FontStyles.Normal);
            _status = CreateLabel("Status", string.Empty, 14f, StatusColor, 64f, FontStyles.Normal);
            _status.textWrappingMode = TextWrappingModes.Normal;
            _status.alignment = TextAlignmentOptions.TopLeft;
            _status.lineSpacing = 4f;

            RefreshAutoPlayButton();
        }

        private void RequestEndingCreditsPreview()
        {
            TableInteraction table = FindAnyObjectByType<TableInteraction>(FindObjectsInactive.Include);
            if (table == null)
            {
                Debug.LogWarning("[测试面板] 没找到 TableInteraction，无法预览结局滚动字幕。");
                return;
            }

            SetPanelVisible(false);
            table.PreviewEndingCredits();
        }

        private void ToggleAutoPlayReplayed()
        {
            _autoPlayReplayed = !_autoPlayReplayed;
            RefreshAutoPlayButton();
        }

        private void RefreshAutoPlayButton()
        {
            if (_vnButton == null)
            {
                return;
            }

            TextMeshProUGUI label = _vnButton.GetComponentInChildren<TextMeshProUGUI>();
            if (label != null)
            {
                label.text = "自动补播落点前错过的阶段对白　"
                    + (_autoPlayReplayed ? "<b>开</b>" : "关");
            }
        }

        /// <summary>按钮：左侧一窄条强调色 + 编号 / 标题 / 灰色说明，两行时行距拉开。</summary>
        private Button CreateButton(string number, string title, string subtitle, UnityAction onClick)
        {
            bool twoLines = !string.IsNullOrEmpty(title) && !string.IsNullOrEmpty(subtitle);
            float height = twoLines ? 68f : 46f;

            var buttonObject = new GameObject(
                "Button",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image),
                typeof(Button),
                typeof(LayoutElement));
            buttonObject.transform.SetParent(_panelObject.transform, false);

            var rect = (RectTransform)buttonObject.transform;
            rect.sizeDelta = new Vector2(0f, height);

            var element = buttonObject.GetComponent<LayoutElement>();
            element.minHeight = height;
            element.preferredHeight = height;

            var image = buttonObject.GetComponent<Image>();
            image.color = ButtonColor;

            var button = buttonObject.GetComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;

            var colors = button.colors;
            colors.normalColor = ButtonColor;
            colors.highlightedColor = ButtonHoverColor;
            colors.pressedColor = ButtonPressedColor;
            colors.selectedColor = ButtonColor;
            colors.disabledColor = new Color(0.10f, 0.11f, 0.13f, 0.60f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.08f;
            button.colors = colors;

            // 不参与键盘导航：避免剧情里按空格推进时又触发这些按钮。
            var navigation = button.navigation;
            navigation.mode = Navigation.Mode.None;
            button.navigation = navigation;

            if (onClick != null)
            {
                button.onClick.AddListener(onClick);
            }

            if (!string.IsNullOrEmpty(number))
            {
                var stripObject = new GameObject("Accent", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                stripObject.transform.SetParent(buttonObject.transform, false);
                var stripRect = (RectTransform)stripObject.transform;
                stripRect.anchorMin = new Vector2(0f, 0f);
                stripRect.anchorMax = new Vector2(0f, 1f);
                stripRect.pivot = new Vector2(0f, 0.5f);
                stripRect.anchoredPosition = Vector2.zero;
                stripRect.sizeDelta = new Vector2(3f, 0f);
                var stripImage = stripObject.GetComponent<Image>();
                stripImage.color = AccentColor;
                stripImage.raycastTarget = false;
            }

            var labelObject = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            labelObject.transform.SetParent(buttonObject.transform, false);

            var labelRect = (RectTransform)labelObject.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(20f, 6f);
            labelRect.offsetMax = new Vector2(-18f, -6f);

            var label = labelObject.GetComponent<TextMeshProUGUI>();
            label.font = LoadFont();
            label.fontSize = twoLines ? 20f : 15f;
            label.color = UiColors.Desaturate(ButtonTextColor);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.lineSpacing = 6f;
            label.raycastTarget = false;

            if (twoLines)
            {
                label.text = "<b>" + number + "</b>　<b>" + title + "</b>"
                    + "\n<size=13>" + subtitle + "</size>";
            }
            else
            {
                label.text = title;
            }

            return button;
        }

        private TextMeshProUGUI CreateLabel(
            string name, string text, float fontSize, Color color, float height, FontStyles style)
        {
            var labelObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI), typeof(LayoutElement));
            labelObject.transform.SetParent(_panelObject.transform, false);

            var element = labelObject.GetComponent<LayoutElement>();
            element.minHeight = height;
            element.preferredHeight = height;

            var label = labelObject.GetComponent<TextMeshProUGUI>();
            label.font = LoadFont();
            label.text = text;
            label.fontSize = fontSize;
            label.fontStyle = style;
            label.color = UiColors.Desaturate(color);
            label.alignment = TextAlignmentOptions.TopLeft;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.raycastTarget = false;

            return label;
        }

        private void CreateDivider()
        {
            var dividerObject = new GameObject(
                "Divider", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
            dividerObject.transform.SetParent(_panelObject.transform, false);

            var element = dividerObject.GetComponent<LayoutElement>();
            element.minHeight = 1f;
            element.preferredHeight = 1f;

            var image = dividerObject.GetComponent<Image>();
            image.color = new Color(1f, 1f, 1f, 0.10f);
            image.raycastTarget = false;
        }

        private void CreateSpacer(float height)
        {
            var spacerObject = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
            spacerObject.transform.SetParent(_panelObject.transform, false);

            var element = spacerObject.GetComponent<LayoutElement>();
            element.minHeight = height;
            element.preferredHeight = height;
        }

        private static TMP_FontAsset LoadFont()
        {
#if UNITY_EDITOR
            var font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                "Assets/Art/Fonts/ChillHuoFangSongBold SDF.asset");
            if (font != null)
            {
                return font;
            }
#endif
            // 打包版没有 AssetDatabase：场景里已经引用并加载了这个字体，直接从已加载资源里取
            TMP_FontAsset[] loaded = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            for (int i = 0; i < loaded.Length; i++)
            {
                if (loaded[i] != null && loaded[i].name == "ChillHuoFangSongBold SDF")
                {
                    return loaded[i];
                }
            }

            return TMP_Settings.defaultFontAsset;
        }
    }
}
