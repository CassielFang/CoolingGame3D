using System;
using System.Collections.Generic;
using CoolingGame.Core;
using CoolingGame.Runtime.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 底部操作条（按主策流程图：点主卡 → 选行动 → 填卡槽 → 确认）。
    ///
    /// 结构全部来自 Prefab（可在 Scene 视图里拖、缩、改字号），
    /// 本脚本只负责填内容、生成行动按钮和卡槽。
    /// </summary>
    public sealed class ActionPanel : MonoBehaviour
    {
        [Header("Prefab 引用")]
        [SerializeField] private RectTransform root;
        [SerializeField] private TMP_Text title;
        [SerializeField] private TMP_Text hint;
        [SerializeField] private TMP_Text message;
        [SerializeField] private RectTransform buttonRow;
        [SerializeField] private RectTransform slotRow;
        [SerializeField] private Button confirm;
        [SerializeField] private Button cancel;

        [Header("样式")]
        [SerializeField] private TMP_FontAsset font;
        [SerializeField] private Sprite slotSprite;

        [Tooltip("卡牌操作的确认图标（放大镜）。指定后单行动的小卡就用图标代替文字")]
        [SerializeField] private Sprite confirmIcon;
        [SerializeField] private Color actionNormal = new Color(0.15f, 0.13f, 0.1f, 1f);
        [SerializeField] private Color actionDim = new Color(0.33f, 0.3f, 0.26f, 1f);
        [SerializeField] private Color confirmReady = new Color(0.45f, 0.3f, 0.06f, 1f);
        [SerializeField] private Color confirmDim = new Color(0.45f, 0.43f, 0.4f, 1f);
        [SerializeField] private Vector2 actionButtonSize = new Vector2(112f, 42f);
        [SerializeField] private float actionSpacing = 120f;
        [SerializeField] private Vector2 slotSize = new Vector2(60f, 96f);
        [SerializeField] private float slotSpacing = 72f;

        [Header("确认键两态")]
        [Tooltip("当前有对应配方时，图标的颜色（乘在图上，白 = 原色）")]
        [SerializeField] private Color iconLitColor = Color.white;

        [Tooltip("没有对应配方时，图标的颜色（第二态，现在是灰）")]
        [SerializeField] private Color iconDimColor = new Color(0.45f, 0.45f, 0.45f, 1f);

        [Tooltip("图标模式下纸片衬底相对默认尺寸的缩放：缩到衬底内边线的内切圆刚好包住放大镜外圆（放大镜尺寸本身不变）")]
        [SerializeField] private float iconBackingScale = 0.667f;

        private Image _rootImage;
        private Button _rootButton;
        private Sprite _defaultRootSprite;
        private Vector2 _defaultRootSize;
        private Vector2 _defaultRootPosition;
        private Image _iconImage;
        private bool _iconMode;

        private readonly List<Button> _actionButtons = new List<Button>();
        private readonly List<Button> _slotButtons = new List<Button>();
        private ActionKind? _selectedAction;
        private IReadOnlyList<ActionOption> _options;

        private Image _tutorialGlow;
        private Texture2D _tutorialGlowTexture;
        private Sprite _tutorialGlowSprite;
        private float _tutorialGlowSpriteMargin = -1f;
        private TutorGlowSettings _tutorialGlowSettings = TutorGlowSettings.Default;

        // 与卡牌外发光（TutorHighlight）同一套九宫格：VFX_04 贴图光带内缘距四边 42px。
        // 光带内缘始终贴按钮本体轮廓，ButtonGlowScale 只缩放“向外扩出去”的边距，
        // 不能整体缩放光晕矩形，否则矩形会向按钮中心收缩，光带滑到按钮里面。
        private const float TutorialGlowBorderPixels = 42f;
        private const float TutorialGlowMargin = 28f;

        public event Action<ActionKind> ActionSelected;
        public event Action ConfirmClicked;
        public event Action CancelClicked;
        public event Action<int> SlotClicked;

        public bool IsVisible => root != null && root.gameObject.activeSelf;

        /// <summary>这个屏幕点是不是落在面板上（面板可见时才算）。</summary>
        public bool ContainsScreenPoint(Vector2 screenPoint)
        {
            if (root == null || !root.gameObject.activeInHierarchy)
            {
                return false;
            }

            Canvas canvas = root.GetComponentInParent<Canvas>();
            Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;

            return RectTransformUtility.RectangleContainsScreenPoint(root, screenPoint, camera);
        }

        public ActionKind? SelectedAction => _selectedAction;

        /// <summary>
        /// 确认键的两态：亮起 = 当前这组选择有对应配方；灰掉 = 没有，同时按钮不可点，
        /// 免得玩家点了没反应还以为卡住了。
        /// </summary>
        public void SetConfirmState(bool lit)
        {
            if (_rootImage != null)
            {
                // 衬底保持原图（方形纸片），亮/灰只改底色；放大镜图标叠在衬底上方。
                _rootImage.color = _iconMode
                    ? (lit ? iconLitColor : iconDimColor)
                    : Color.white;
            }

            if (_iconImage != null)
            {
                _iconImage.color = lit ? iconLitColor : new Color(1f, 1f, 1f, 0.45f);
            }

            if (_rootButton != null)
            {
                _rootButton.interactable = _iconMode && lit;
            }
        }

        private void Awake()
        {
            if (confirm != null)
            {
                // 不需要确认按钮了：点行动方片就是确认，点方片外就是取消
                confirm.gameObject.SetActive(false);
            }

            if (cancel != null)
            {
                cancel.gameObject.SetActive(false);
            }

            // 整张小卡本身就是一个按钮：只有一个可用行动时，点哪儿都算点它
            if (root != null)
            {
                var image = root.GetComponent<Image>();
                if (image != null)
                {
                    // 图案本身就是按钮，得先能被射线打到
                    image.raycastTarget = true;
                }

                var button = root.gameObject.GetComponent<Button>();
                if (button == null)
                {
                    button = root.gameObject.AddComponent<Button>();
                }

                button.targetGraphic = image;
                button.transition = Selectable.Transition.None;
                button.onClick.AddListener(OnPanelClicked);

                _rootImage = image;
                _rootButton = button;
                _defaultRootSprite = image.sprite;
                _defaultRootSize = root.sizeDelta;
                _defaultRootPosition = root.anchoredPosition;
            }

            // 编辑模式保持可见（方便在 Scene 里调），运行时才收起
            if (Application.isPlaying)
            {
                Hide();
            }
        }

        /// <summary>整块小卡被点：如果卡上只有一个可用行动，就当成点那个行动。</summary>
        private void OnPanelClicked()
        {
            if (_options == null || _options.Count != 1 || !_options[0].IsAvailable)
            {
                return;
            }

            OnActionClicked(_options[0].Action);
        }

        public void Show(string titleText, IReadOnlyList<ActionOption> options)
        {
            if (root == null)
            {
                return;
            }

            HideTutorialGlow();
            root.gameObject.SetActive(true);
            if (title != null) title.text = titleText;
            _selectedAction = null;
            _options = options;

            if (message != null) message.text = "";
            if (hint != null) hint.text = "";

            // 单行动 / 无行动：左上角保留卡名，中间放调查键。
            // 调查键 = 纸片衬底（Panel 的底图）+ 叠在上面的放大镜图标（无行动时永远灰掉，不可点）。
            bool singleOption = options.Count == 1;
            _iconMode = options.Count <= 1 && confirmIcon != null;
            if (_rootImage != null)
            {
                _rootImage.sprite = _defaultRootSprite;
                _rootImage.preserveAspect = false;
                _rootImage.type = Image.Type.Simple;
                _rootImage.color = Color.white;
            }

            ApplyIconBacking();

            if (title != null) title.gameObject.SetActive(true);
            if (hint != null)
            {
                hint.text = "";
                hint.gameObject.SetActive(false);
            }
            if (slotRow != null) slotRow.gameObject.SetActive(!singleOption);

            // 按钮行铺满整张小卡，方便把大字放在正中
            if (buttonRow != null)
            {
                buttonRow.anchorMin = Vector2.zero;
                buttonRow.anchorMax = Vector2.one;
                buttonRow.offsetMin = Vector2.zero;
                buttonRow.offsetMax = Vector2.zero;
            }

            ClearRow(buttonRow, _actionButtons);
            ClearRow(slotRow, _slotButtons);
            _iconImage = null;

            if (_iconMode)
            {
                // 和旧版一样：放大镜居中叠在衬底上，保持自身比例。
                var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(buttonRow != null ? buttonRow : root, false);
                var iconRect = iconGo.GetComponent<RectTransform>();
                iconRect.anchorMin = new Vector2(0.5f, 0.5f);
                iconRect.anchorMax = new Vector2(0.5f, 0.5f);
                iconRect.pivot = new Vector2(0.5f, 0.5f);
                iconRect.sizeDelta = new Vector2(420f, 170f);
                iconRect.anchoredPosition = Vector2.zero;

                bool available = singleOption && options[0].IsAvailable;
                var icon = iconGo.GetComponent<Image>();
                icon.sprite = confirmIcon;
                icon.color = available ? Color.white : new Color(1f, 1f, 1f, 0.45f);
                icon.preserveAspect = true;
                icon.raycastTarget = false;
                _iconImage = icon;
            }
            else
            {
                for (int i = 0; i < options.Count; i++)
                {
                    ActionOption option = options[i];
                    bool single = options.Count == 1;

                    // 旧场景（没配 confirmIcon）才铺文字按钮；主场景单行动/无行动都用根图上的新版调查键
                    Button button = UIBuilder.Button(
                        buttonRow, "Action_" + option.Action,
                        ActionLabel(option.Action),
                        font, single ? 56f : 44f, Color.clear,
                        new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                        single ? new Vector2(420f, 170f) : actionButtonSize,
                        single ? Vector2.zero : new Vector2(i * actionSpacing, 0f),
                        labelColor: option.IsAvailable ? actionNormal : actionDim,
                        bold: true);

                    Image buttonBackground = button.GetComponent<Image>();
                    if (buttonBackground != null)
                    {
                        buttonBackground.color = Color.clear;
                    }

                    ActionKind kind = option.Action;
                    button.onClick.AddListener(() => OnActionClicked(kind));
                    _actionButtons.Add(button);

                    if (!option.IsAvailable)
                    {
                        button.interactable = false;
                    }
                }
            }

            SetConfirmEnabled(false);
            SetConfirmState(false);
        }

        /// <summary>
        /// 图标模式下把纸片衬底缩到"放大镜外圆 ≈ 衬底内边线内切圆"；
        /// 放大镜（Icon）尺寸不变，衬底通过改根图 RectTransform 尺寸缩小并保持视觉中心不动。
        /// </summary>
        private void ApplyIconBacking()
        {
            if (root == null)
            {
                return;
            }

            if (_iconMode)
            {
                float scale = Mathf.Clamp(iconBackingScale, 0.1f, 1.5f);
                Vector2 size = _defaultRootSize * scale;
                float lift = (0.5f - root.pivot.y) * root.localScale.y * (_defaultRootSize.y - size.y);
                root.sizeDelta = size;
                root.anchoredPosition = _defaultRootPosition + new Vector2(0f, lift);
            }
            else
            {
                root.sizeDelta = _defaultRootSize;
                root.anchoredPosition = _defaultRootPosition;
            }
        }

        public void Hide()
        {
            HideTutorialGlow();
            if (root != null)
            {
                root.gameObject.SetActive(false);
            }
        }

        /// <summary>教学：给指定行动按钮加一圈与外发光同参数的呼吸光晕。</summary>
        public void ShowTutorialGlow(ActionKind action, TutorGlowSettings settings)
        {
            HideTutorialGlow();
            if (root == null)
            {
                return;
            }

            // 「哪个东西是真的按钮」取决于当前行动数量：
            // 只有一个行动时（含隐藏了文字的测试样式），整张行动小卡就是按钮，
            // 不能再拿卡内那个 420×170 的透明文字块当目标，否则光晕会比可见按钮大一圈。
            RectTransform target = null;
            if (_options != null && _options.Count == 1 && root != null)
            {
                target = root;
            }
            else
            {
                for (int i = 0; i < _actionButtons.Count; i++)
                {
                    Button button = _actionButtons[i];
                    if (button != null && button.name == "Action_" + action)
                    {
                        target = button.transform as RectTransform;
                        break;
                    }
                }
            }

            if (target == null)
            {
                return;
            }

            _tutorialGlowSettings = settings.Clamped();

            var glowGo = new GameObject("TutorialGlow", typeof(RectTransform), typeof(Image));
            glowGo.transform.SetParent(target, false);
            glowGo.transform.SetAsFirstSibling();

            // 与卡牌光晕一致：贴图光带内缘对齐按钮本体轮廓，ButtonGlowScale 只改变
            // 光带向外扩出的边距大小（不整体缩放，避免光带缩进按钮内部）。
            var rect = glowGo.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            glowGo.transform.localScale = Vector3.one;
            ApplyTutorialGlowMargin(rect);

            _tutorialGlow = glowGo.GetComponent<Image>();
            _tutorialGlow.sprite = ResolveTutorialGlowSprite();
            _tutorialGlow.type = Image.Type.Sliced;
            _tutorialGlow.raycastTarget = false;
            ApplyTutorialGlowColor();
        }

        /// <summary>当前光晕向外扩出的边距：基础 28，按 ButtonGlowScale 缩放。</summary>
        private float CurrentTutorialGlowMargin()
        {
            float scale = _tutorialGlowSettings.ButtonGlowScale;
            return TutorialGlowMargin * Mathf.Clamp(scale, 0.2f, 3f);
        }

        /// <summary>把光晕九宫格矩形的外扩边距同步成当前配置（内缘始终贴住按钮）。</summary>
        private void ApplyTutorialGlowMargin(RectTransform rect)
        {
            if (rect == null)
            {
                return;
            }

            float margin = CurrentTutorialGlowMargin();
            rect.offsetMin = new Vector2(-margin, -margin);
            rect.offsetMax = new Vector2(margin, margin);
        }

        public void HideTutorialGlow()
        {
            if (_tutorialGlow != null)
            {
                Destroy(_tutorialGlow.gameObject);
            }

            _tutorialGlow = null;
        }

        /// <summary>
        /// 把配置里的光晕参数同步到已经显示出来的按钮光晕上。
        /// 这样在 Play 中改 TableConfig 的 ButtonGlowScale 就能立刻看到按钮光晕变大或变小。
        /// </summary>
        public void SetTutorialGlowSettings(TutorGlowSettings settings)
        {
            _tutorialGlowSettings = settings.Clamped();
            if (_tutorialGlow == null)
            {
                return;
            }

            ApplyTutorialGlowMargin(_tutorialGlow.rectTransform);
            _tutorialGlow.sprite = ResolveTutorialGlowSprite();
            ApplyTutorialGlowColor();
        }

        private Sprite ResolveTutorialGlowSprite()
        {
            Texture2D source = _tutorialGlowSettings.GlowTexture;
            if (source == null)
            {
                return null;
            }

            float margin = CurrentTutorialGlowMargin();
            if (_tutorialGlowSprite != null && _tutorialGlowTexture == source
                && Mathf.Approximately(_tutorialGlowSpriteMargin, margin))
            {
                return _tutorialGlowSprite;
            }

            if (_tutorialGlowSprite != null)
            {
                Destroy(_tutorialGlowSprite);
                _tutorialGlowSprite = null;
            }

            // 与卡牌光晕同一张 VFX_04：中央空腔贴住按钮本体，四周 42px 光带按
            // 九宫格映射到按钮外侧 margin 单位的边距里（PPU = 42 * 100 / margin）。
            _tutorialGlowTexture = source;
            _tutorialGlowSpriteMargin = margin;
            _tutorialGlowSprite = Sprite.Create(
                source,
                new Rect(0f, 0f, source.width, source.height),
                new Vector2(0.5f, 0.5f),
                TutorialGlowBorderPixels * 100f / margin,
                0,
                SpriteMeshType.FullRect,
                new Vector4(
                    TutorialGlowBorderPixels,
                    TutorialGlowBorderPixels,
                    TutorialGlowBorderPixels,
                    TutorialGlowBorderPixels));
            _tutorialGlowSprite.name = "ActionButtonTutorialGlowSprite";
            return _tutorialGlowSprite;
        }

        private void ApplyTutorialGlowColor()
        {
            if (_tutorialGlow == null)
            {
                return;
            }

            // 与卡牌外描边共用同一个时间基准，所有教学光晕同明同暗。
            float pulse = _tutorialGlowSettings.EvaluateBlink(Time.time);
            float alpha = _tutorialGlowSettings.AlphaMin
                + pulse * (_tutorialGlowSettings.AlphaMax - _tutorialGlowSettings.AlphaMin);
            Color color = _tutorialGlowSettings.Color * _tutorialGlowSettings.Intensity;
            color.a = alpha;
            _tutorialGlow.color = color;
        }

        private void Update()
        {
            if (_tutorialGlow == null)
            {
                return;
            }

            ApplyTutorialGlowColor();
        }

        private void OnDestroy()
        {
            if (_tutorialGlowSprite != null)
            {
                Destroy(_tutorialGlowSprite);
            }
        }

        public void SetActionSelected(ActionKind? action)
        {
            _selectedAction = action;

            for (int i = 0; i < _actionButtons.Count; i++)
            {
                bool selected = action.HasValue
                                && _actionButtons[i].name == "Action_" + action.Value;
                TMP_Text label = _actionButtons[i].GetComponentInChildren<TMP_Text>();
                if (label != null)
                {
                    label.color = UiColors.Desaturate(selected ? actionNormal : actionDim);
                    label.fontSize = selected ? 30f : 28f;
                }
            }
        }

        public void SetSlots(int count, IReadOnlyList<string> cardNames, int requiredCount = 0)
        {
            ClearRow(slotRow, _slotButtons);
            if (count <= 0)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                bool filled = cardNames != null && i < cardNames.Count && !string.IsNullOrEmpty(cardNames[i]);
                string label = filled ? cardNames[i] : "";
                int index = i;

                Button slot = UIBuilder.Button(
                    slotRow, "Slot_" + i, label, font, 15f,
                    filled ? new Color(0.92f, 0.86f, 0.72f, 1f) : new Color(0.6f, 0.57f, 0.52f, 1f),
                    new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                    slotSize, new Vector2(i * slotSpacing, 0f),
                    slotSprite);

                slot.onClick.AddListener(() => SlotClicked?.Invoke(index));
                _slotButtons.Add(slot);
            }
        }

        public void SetHint(string value)
        {
            if (hint != null) hint.text = value;
        }

        public void SetConfirmEnabled(bool enabled)
        {
            if (confirm == null)
            {
                return;
            }

            confirm.interactable = enabled;
            TMP_Text label = confirm.GetComponentInChildren<TMP_Text>();
            if (label != null)
            {
                label.color = UiColors.Desaturate(enabled ? confirmReady : confirmDim);
            }
        }

        public void ShowMessage(string value)
        {
            if (message != null) message.text = value;
        }

        public void ClearMessage()
        {
            if (message != null) message.text = "";
        }

        private void OnActionClicked(ActionKind kind)
        {
            if (message != null) message.text = "";
            ActionSelected?.Invoke(kind);
        }

        private static void ClearRow(RectTransform row, List<Button> cache)
        {
            // 只删缓存列表里的会漏掉旧按钮（列表被清过、或者对象是上一版逻辑建的），
            // 直接清空这一行的所有子物体更保险。先 SetActive(false)，
            // 让旧按钮当帧就不可见，Destroy 到帧末才真正执行。
            if (row != null)
            {
                for (int i = row.childCount - 1; i >= 0; i--)
                {
                    GameObject child = row.GetChild(i).gameObject;
                    child.SetActive(false);
                    Destroy(child);
                }
            }

            cache.Clear();
        }

        public static string ActionLabel(ActionKind action)
        {
            switch (action)
            {
                case ActionKind.Investigate: return "调查";
                case ActionKind.Talk: return "交谈";
                case ActionKind.Go: return "前往";
                default: return action.ToString();
            }
        }

        public static string ReasonText(UnavailableReason reason)
        {
            switch (reason)
            {
                case UnavailableReason.MissingPrerequisite: return "缺前提";
                case UnavailableReason.WrongDetective: return "换个办案人";
                default: return "暂不可用";
            }
        }
    }
}
