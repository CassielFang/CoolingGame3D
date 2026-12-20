using System;
using CoolingGame.Core;
using CoolingGame.Runtime.Data;
using CoolingGame.Runtime.UI;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace FocusTest
{
    /// <summary>
    /// 【测试项】FocusLab 左上角的测试按钮：只播放 ST2 开头的视觉小说（VN01），不做别的事。
    ///
    /// VN01 是 ST1 完成、进入 ST2 之前播放的那一段（flow.json 里 ST1.CompletedDialogueId）。
    ///
    /// 不往场景里放任何对象：进入 Play 且当前场景是 FocusLab 时自动创建。
    /// 按钮默认隐藏，运行时同时按下 G+M 切换显示/隐藏。
    /// 删除测试项时，直接删掉本文件即可。
    /// </summary>
    public sealed class TestSt2VnButton : MonoBehaviour
    {
        /// <summary>只有这个场景里才自动出现。</summary>
        public const string SceneName = "FocusLab";

        /// <summary>ST2 开场播放的剧情段：ST1 完成后、进入 ST2 前的那一段。</summary>
        public const string DialogueId = "VN01";

        private const string ButtonText = "【测试】播放 ST2 开场视觉小说";

        // 高于普通 HUD（GameUI 10 / 立绘 15 / 操作面板 20），
        // 低于所有模态层（报纸 22 / 笔记本 25 / 对白 30），弹出界面会自然盖住它。
        private const int CanvasSortingOrder = 21;

        private DialogueOverlay _overlay;

        /// <summary>默认隐藏；同时按下 G+M 切换显示/隐藏。</summary>
        private GameObject _buttonObject;

        /// <summary>上一帧 G+M 是否同时按住，用于只在按下沿切换一次。</summary>
        private bool _chordWasPressed;

#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoCreateInFocusLab()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            if (!string.Equals(SceneManager.GetActiveScene().name, SceneName, StringComparison.Ordinal))
            {
                return;
            }

            if (FindAnyObjectByType<TestSt2VnButton>(FindObjectsInactive.Include) != null)
            {
                return;
            }

            var root = new GameObject(
                "[TestItem] ST2 VN Button",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster),
                typeof(TestSt2VnButton));
            root.transform.SetAsLastSibling();
        }
#endif

        private void Start()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = CanvasSortingOrder;

            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            if (GetComponent<GraphicRaycaster>() == null)
            {
                gameObject.AddComponent<GraphicRaycaster>();
            }

            _overlay = FindAnyObjectByType<DialogueOverlay>(FindObjectsInactive.Include);
            if (_overlay == null)
            {
                Debug.LogError("[测试项] 找不到 DialogueOverlay，FocusLab 里的 DialogueUI 预制体可能没进场景。");
                return;
            }

            BuildButton();
        }

        private void Update()
        {
            var keyboard = Keyboard.current;
            var chordPressed = keyboard != null && keyboard.gKey.isPressed && keyboard.mKey.isPressed;

            // 只在“刚同时按下”的那一帧切换，按住不放不会反复开合。
            if (chordPressed && !_chordWasPressed && _buttonObject != null)
            {
                SetButtonVisible(!_buttonObject.activeSelf);
            }

            _chordWasPressed = chordPressed;
        }

        private void SetButtonVisible(bool visible)
        {
            _buttonObject.SetActive(visible);
            if (visible)
            {
                _buttonObject.transform.SetAsLastSibling();
            }
        }

        private void BuildButton()
        {
            var buttonObject = new GameObject(
                "Button",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image),
                typeof(Button));

            buttonObject.transform.SetParent(transform, false);

            var rect = (RectTransform)buttonObject.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(18f, -18f);
            rect.sizeDelta = new Vector2(360f, 50f);

            var image = buttonObject.GetComponent<Image>();
            image.color = Color.white;

            var button = buttonObject.GetComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;

            var colors = button.colors;
            colors.normalColor = new Color(0.13f, 0.12f, 0.11f, 0.92f);
            colors.highlightedColor = new Color(0.22f, 0.20f, 0.18f, 0.96f);
            colors.pressedColor = new Color(0.09f, 0.08f, 0.07f, 0.96f);
            colors.selectedColor = colors.normalColor;
            colors.disabledColor = new Color(0.10f, 0.10f, 0.10f, 0.40f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.08f;
            button.colors = colors;

            // 不参与键盘导航：避免剧情里按空格推进时又触发这个按钮。
            var navigation = button.navigation;
            navigation.mode = Navigation.Mode.None;
            button.navigation = navigation;

            button.onClick.AddListener(PlayTestDialogue);

            var labelObject = new GameObject(
                "Label",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(TextMeshProUGUI));

            labelObject.transform.SetParent(buttonObject.transform, false);

            var labelRect = (RectTransform)labelObject.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(12f, 4f);
            labelRect.offsetMax = new Vector2(-12f, -4f);

            var label = labelObject.GetComponent<TextMeshProUGUI>();
            label.text = ButtonText;
            label.font = LoadFont();
            label.fontSize = 19f;
            label.color = UiColors.Desaturate(new Color(0.95f, 0.90f, 0.78f));
            label.alignment = TextAlignmentOptions.Left;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.raycastTarget = false;

            // 默认隐藏，避免正常游戏时误触；运行时同时按下 G+M 切换。
            _buttonObject = buttonObject;
            buttonObject.SetActive(false);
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
            return TMP_Settings.defaultFontAsset;
        }

        private void PlayTestDialogue()
        {
            if (_overlay == null)
            {
                _overlay = FindAnyObjectByType<DialogueOverlay>(FindObjectsInactive.Include);
            }

            if (_overlay == null || _overlay.IsPlaying)
            {
                return;
            }

            CaseBundle bundle;
            try
            {
                bundle = CaseContent.Load();
            }
            catch (Exception exception)
            {
                Debug.LogError("[测试项] 读取案件数据失败：" + exception.Message);
                return;
            }

            var script = bundle.FindDialogue(DialogueId);
            if (script == null || script.Lines == null || script.Lines.Count == 0)
            {
                Debug.LogError("[测试项] 找不到剧情段：" + DialogueId);
                return;
            }

            Debug.Log("[测试项] 播放剧情 " + DialogueId + "（" + script.Title + "）");
            _overlay.Play(script);
        }
    }
}
