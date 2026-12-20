using CoolingGame.Runtime.Presentation;
using CoolingGame.Runtime.UI;
using UnityEngine;

/// <summary>
/// 桌面场景的统一配置。挂在场景根节点的一个空物体上，
/// 所有可调参数都在 Inspector 里，改完立刻生效（编辑模式也能看到）。
///
/// 设计取舍：不用独立的设置资产、也不用编辑器窗口。
/// 一个组件放在场景里，打开场景就能看到所有旋钮，
/// 和 Unity 的常规工作流一致。
/// </summary>
[DisallowMultipleComponent]
public class TableConfig : MonoBehaviour
{
    /// <summary>scenes.json 里的地点枚举。需要按地点调灯光时直接选这个枚举，不用手填字符串。</summary>
    public enum PlaceId
    {
        S00 = 0,
        S01 = 1,
        S02 = 2,
        S03 = 3,
        S04 = 4,
    }

    /// <summary>单个地点的灯光覆盖参数；主光灯 + 环境光，改完由 TableEnvironment 统一切换。</summary>
    [System.Serializable]
    public sealed class PlaceLightSetting
    {
        [Tooltip("地点枚举（S00~S04）")]
        public PlaceId place = PlaceId.S00;

        [Tooltip("主光颜色")]
        public Color lightColor = Color.white;

        [Tooltip("主光强度；地点中心亮度由这里决定。S00 是全局亮度的基准")]
        [Range(0f, 12f)] public float lightIntensity = 4f;

        [Tooltip("主光照射范围")]
        [Range(0.5f, 12f)] public float lightRange = 4f;

        [Tooltip("阴影强度（0 = 无阴影，1 = 全强度）")]
        [Range(0f, 1f)] public float shadowStrength = 1f;

        [Tooltip("聚光灯外角")]
        [Range(0f, 179f)] public float spotAngle = 120f;

        [Tooltip("聚光灯内角")]
        [Range(0f, 179f)] public float innerSpotAngle = 40f;

        [Tooltip("环境光颜色")]
        public Color ambientColor = new Color(0.26f, 0.26f, 0.2652f, 1f);
    }

    /// <summary>分地点灯光在 TableConfig / 编辑器「游戏设置」窗口里的分组名。</summary>
    public const string PlaceLightTabHeader = "分地点灯光（按地点）";

    [Header("引用")]
    [SerializeField] private Light keyLight;
    [SerializeField] private Camera sceneCamera;

    [Header("主光")]
    [SerializeField] private Color lightColor = new Color(1f, 0.84f, 0.62f, 1f);
    [SerializeField, Range(0f, 12f)] private float lightIntensity = 3f;
    [SerializeField, Range(0.5f, 12f)] private float lightRange = 4f;
    [SerializeField, Range(0f, 1f)] private float shadowStrength = 1f;
    [SerializeField, Range(0f, 179f)] private float spotAngle = 85f;
    [SerializeField, Range(0f, 179f)] private float innerSpotAngle = 40f;

    [Header("闪烁")]
    [SerializeField] private bool flickerEnabled = true;
    [SerializeField, Range(0f, 3f)] private float flickerAmount = 0.3f;
    [SerializeField, Range(0.1f, 10f)] private float flickerSpeed = 2.5f;
    [SerializeField, Range(0f, 1f)] private float jitterAmount = 0.08f;

    [Header("环境")]
    [SerializeField] private Color ambientColor = new Color(0.38f, 0.35f, 0.32f, 1f);
    [SerializeField] private Color cameraBackground = new Color(0.03f, 0.03f, 0.03f, 1f);

    [Header(PlaceLightTabHeader)]
    [Tooltip("按地点覆盖主光与环境光；切换到对应地点时由 TableEnvironment 应用。留空则回退到上方全局灯光")]
    [SerializeField] private PlaceLightSetting[] placeLights = CreateDefaultPlaceLights();

    /// <summary>场景切换动画参数在 TableConfig / 编辑器「游戏设置」窗口里的分组名。</summary>
    public const string SceneProjectionTabHeader = "场景切换动画";

    [Header(SceneProjectionTabHeader)]
    [Tooltip("投影光源平移到远处所用时间（秒）")]
    [SerializeField, Range(0f, 3f)] private float sceneLightMoveAwayDuration = 0.35f;

    [Tooltip("新场景投影光源从远处移回原位所用时间（秒）")]
    [SerializeField, Range(0f, 3f)] private float sceneLightMoveInDuration = 0.45f;

    [Tooltip("投影光源平移到远处时的距离（米）")]
    [SerializeField, Range(0f, 500f)] private float sceneLightMoveAwayDistance = 80f;

    [Header("卡牌手感")]
    [SerializeField, Range(0.01f, 0.3f)] private float hoverHeight = 0.06f;
    [SerializeField, Range(1f, 60f)] private float followSpeed = 20f;
    [SerializeField, Range(0.005f, 0.05f)] private float liftClearance = 0.006f;
    [SerializeField, Range(0.05f, 1f)] private float flipDuration = 0.22f;

    [Header("卡牌尺寸")]
    [Tooltip("所有卡牌统一的 localScale（X/Y/Z 用同一个值）。1 = 卡面原尺寸")]
    [SerializeField, Range(0.05f, 3f)] private float cardScale = 1f;

    [Tooltip("选中一张卡时，在统一缩放的基础上再放大的倍数")]
    [SerializeField, Range(1f, 1.5f)] private float selectedScale = 1.08f;

    [Tooltip("地点牌在统一缩放基础上额外放大的倍数")]
    [SerializeField, Range(0.5f, 3f)] private float locationCardScale = 1.4f;

    [Header("盖章")]
    [Tooltip("章是贴在卡面上的；起手高度抬太高会浮到别的牌前面，看起来像穿模。0.004 约等于卡牌厚度")]
    [SerializeField, Range(0f, 0.05f)] private float stampStartLift = 0.004f;

    [Tooltip("落章起手缩放：1 = 最终尺寸，大于 1 会盖到邻卡上")]
    [SerializeField, Range(0.01f, 2f)] private float stampStartScale = 1.05f;

    [Tooltip("砸到底时压扁到的比例")]
    [SerializeField, Range(0.01f, 1.5f)] private float stampPressScale = 0.94f;

    [Tooltip("回弹时弹到的比例，之后回到 1")]
    [SerializeField, Range(0.5f, 2f)] private float stampBounceScale = 1.02f;

    [Tooltip("砸下来所用的时间（秒）")]
    [SerializeField, Range(0.01f, 2f)] private float stampDropDuration = 0.30f;

    [Tooltip("回弹所用的时间（秒）")]
    [SerializeField, Range(0f, 2f)] private float stampBounceDuration = 0.20f;

    [Tooltip("从回弹尺寸定回最终尺寸所用的时间（秒）")]
    [SerializeField, Range(0f, 2f)] private float stampSettleDuration = 0.20f;

    /// <summary>卡槽颜色在 TableConfig / 编辑器「游戏设置」窗口里的分组名。</summary>
    public const string CardSlotTabHeader = "卡槽";

    [Header(CardSlotTabHeader)]
    [Tooltip("空卡槽的底色")]
    [SerializeField] private Color slotIdleColor = new Color(0.55f, 0.55f, 0.58f, 1f);

    [Tooltip("可放入的牌拖到卡槽上方时的底色")]
    [SerializeField] private Color slotHoverColor = new Color(0.9f, 0.2f, 0.16f, 1f);

    [Tooltip("不可放入的牌拖到卡槽上方时的底色")]
    [SerializeField] private Color slotRejectColor = new Color(0.22f, 0.22f, 0.24f, 1f);

    [Tooltip("卡槽里已经有卡时的底色")]
    [SerializeField] private Color slotFilledColor = new Color(0.88f, 0.76f, 0.5f, 1f);

    [Tooltip("卡槽相对主卡高度的比例")]
    [SerializeField, Range(0.4f, 1.3f)] private float slotHeightFactor = 0.95f;

    [Tooltip("卡槽与主卡之间的水平间距（米）")]
    [SerializeField, Range(0f, 0.5f)] private float slotWorldGap = 0.02f;

    [Tooltip("卡槽里的卡占卡槽的比例")]
    [SerializeField, Range(0.1f, 1.5f)] private float slotCardFit = 0.624f;

    [Tooltip("卡槽里的卡相对卡槽的偏航角（度）")]
    [SerializeField, Range(-60f, 60f)] private float slotCardTiltYaw = 16f;

    [Tooltip("卡槽里的卡离卡槽表面的高度（米）")]
    [SerializeField, Range(0f, 0.05f)] private float slotCardLift = 0.006f;

    /// <summary>卡槽底色（供 CardActionPopup 读取）。</summary>
    public Color SlotIdleColor => slotIdleColor;

    public Color SlotHoverColor => slotHoverColor;

    public Color SlotRejectColor => slotRejectColor;

    public Color SlotFilledColor => slotFilledColor;

    public float SlotHeightFactor => Mathf.Max(0.01f, slotHeightFactor);

    public float SlotWorldGap => Mathf.Max(0f, slotWorldGap);

    public float SlotCardFit => Mathf.Max(0.01f, slotCardFit);

    public float SlotCardTiltYaw => slotCardTiltYaw;

    public float SlotCardLift => Mathf.Max(0f, slotCardLift);

    /// <summary>光晕参数在 TableConfig / 编辑器「游戏设置」窗口里的分组名。</summary>
    public const string TutorGlowTabHeader = "开局教学高亮（光晕）";

    [Header(TutorGlowTabHeader)]
    [Tooltip("光晕的全部可调参数；Play 中改会立即重建或刷新")]
    [SerializeField] private TutorGlowSettings tutorGlow = TutorGlowSettings.Default;

    [Tooltip("保存后的预设资产。Play 开始时自动加载；编辑器「游戏设置」窗口或 TableConfig Inspector 的「保存当前光晕设置」按钮会写入它")]
    [SerializeField] private TutorGlowProfile tutorGlowProfile;

    [Header("桌面物件出场（报纸 / 笔记本）")]
    [Tooltip("开局把桌角的报纸、笔记本藏起来：笔记本等第一条线索入册、报纸等第一篇报纸触发，各自滑进桌面")]
    [SerializeField] private bool propIntroEnabled = true;

    [Tooltip("触发后等多久才开始滑入（秒）")]
    [SerializeField, Range(0f, 3f)] private float propIntroDelay = 0.15f;

    [Tooltip("滑入时长（秒）")]
    [SerializeField, Range(0.05f, 3f)] private float propIntroDuration = 0.55f;

    [Tooltip("起点离终点多远（米，沿桌面平面）。要足够大，起点才会在画面外")]
    [SerializeField, Range(0f, 5f)] private float propIntroDistance = 1.4f;

    [Tooltip("滑入方向（度）：0 = 从屏幕右侧进来，90 = 从上方，180 = 左侧，-90 = 下方")]
    [SerializeField, Range(-180f, 180f)] private float propIntroAngle = 0f;

    [Tooltip("滑入曲线：横轴 = 进度（0~1），纵轴 = 已经滑过的比例。默认缓入缓出")]
    [SerializeField] private AnimationCurve propIntroCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Tooltip("笔记本滑入起点：勾 Use Override 直接用世界坐标，否则按「方向 + 距离」推算")]
    [SerializeField] private PropIntroStart propIntroNotebookStart = new PropIntroStart();

    [Tooltip("报纸滑入起点：勾 Use Override 直接用世界坐标，否则按「方向 + 距离」推算")]
    [SerializeField] private PropIntroStart propIntroNewspaperStart = new PropIntroStart();

    [Tooltip("调试：在 Scene 视图画出两件的滑入轨迹、起点和终点（Game 视图需要打开 Gizmos）")]
    [SerializeField] private bool propIntroShowPath;

    [Header("发牌牌堆（调试）")]
    [Tooltip("发牌牌堆在屏幕上的位置：视口坐标（0,0 = 左下角，1,1 = 右上角）。默认左上角，牌像从屏幕外的一副牌堆里飞出来")]
    [SerializeField] private Vector2 dealPileViewport = new Vector2(0f, 1f);

    [Tooltip("在牌堆位置画一个一张卡大小的提示框，方便在 Game 视图里对位置；默认关闭")]
    [SerializeField] private bool showDealPileHint = false;

    [Tooltip("发牌飞行时长（秒）：越小牌飞得越快")]
    [SerializeField, Range(0.1f, 1f)] private float dealFlyDuration = 0.32f;

    [Tooltip("两张牌之间的间隔（秒）")]
    [SerializeField, Range(0f, 0.5f)] private float dealInterval = 0.08f;

    [Tooltip("发牌运动曲线：横轴 = 飞行进度（0~1），纵轴 = 已飞过的比例。默认缓入缓出")]
    [SerializeField] private AnimationCurve dealMotionCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Header("右下角按钮（退出）")]
    [Tooltip("按钮宽高，单位是参考分辨率 1920×1080 下的像素；图标按原比例显示")]
    [SerializeField, Range(20f, 400f)] private float buttonWidth = 120f;
    [SerializeField, Range(20f, 400f)] private float buttonHeight = 120f;

    [Tooltip("按钮距屏幕右边 / 下边的边距")]
    [SerializeField, Range(0f, 200f)] private float buttonMargin = 24f;

    /// <summary>结局滚动字幕参数在 TableConfig / 编辑器「游戏设置」窗口里的分组名。</summary>
    public const string EndingCreditsTabHeader = "结局字幕";

    [Header(EndingCreditsTabHeader)]
    [Tooltip("结局滚动字幕的向上滚动速度（参考分辨率 1920×1080 下每秒移动的像素）")]
    [SerializeField, Range(20f, 300f)] private float endingCreditsScrollSpeed = 78f;

    [Tooltip("老电影效果强度：文字闪烁 / 轻微画面抖动（字幕背景复用章首背景，不再叠颗粒），0 = 关闭")]
    [SerializeField, Range(0f, 2f)] private float endingCreditsFilmStrength = 1f;

    /// <summary>笔记本底图参数在 TableConfig / 编辑器「游戏设置」窗口里的分组名。</summary>
    public const string NotebookBackgroundTabHeader = "笔记本底图（调试）";

    /// <summary>笔记本提示文本参数在 TableConfig / 编辑器「游戏设置」窗口里的分组名。</summary>
    public const string NotebookHintTabHeader = "提示文本（调试）";

    [Header(NotebookBackgroundTabHeader)]
    [Tooltip("替换右侧半本底图；留空 = 使用预制体默认底图")]
    [SerializeField] private Sprite notebookBackgroundSprite;

    [Tooltip("底图在右侧 Dock 内的 AnchoredPosition（Canvas 单位）；默认 (0,0) 为原位置")]
    [SerializeField] private Vector2 notebookBackgroundOffset = Vector2.zero;

    [Tooltip("底图缩放；默认 (1,1) 为原大小")]
    [SerializeField] private Vector2 notebookBackgroundScale = Vector2.one;

    [Header(NotebookHintTabHeader)]
    [Tooltip("笔记本左下角提示文本的字号")]
    [SerializeField, Range(8f, 48f)] private float notebookHintFontSize = 14f;

    [Tooltip("提示文本对齐方式；位置为对齐基准点相对屏幕左下角的偏移")]
    [SerializeField] private NotebookHintAlignment notebookHintAlignment = NotebookHintAlignment.Left;

    [Tooltip("对齐基准点距屏幕左下角的 AnchoredPosition（Canvas 单位）；左对齐取左边、居中取中心、右对齐取右边")]
    [SerializeField] private Vector2 notebookHintPosition = new Vector2(58f, 22f);

    /// <summary>统一缩放。留一个很小的下限，避免缩成 0 卡住物理。</summary>
    public float CardScale => Mathf.Max(0.001f, cardScale);

    /// <summary>地点牌在统一缩放基础上额外放大的倍数。</summary>
    public float LocationCardScale => Mathf.Max(0.001f, locationCardScale);

    /// <summary>投影光源移开所用时间（秒）。</summary>
    public float SceneLightMoveAwayDuration => Mathf.Max(0f, sceneLightMoveAwayDuration);

    /// <summary>投影光源移回所用时间（秒）。</summary>
    public float SceneLightMoveInDuration => Mathf.Max(0f, sceneLightMoveInDuration);

    /// <summary>投影光源移开的距离（米）。</summary>
    public float SceneLightMoveAwayDistance => Mathf.Max(0f, sceneLightMoveAwayDistance);

    /// <summary>结局滚动字幕速度（参考分辨率像素/秒）。</summary>
    public float EndingCreditsScrollSpeed => Mathf.Max(10f, endingCreditsScrollSpeed);

    /// <summary>结局字幕老电影效果强度（0~2）。</summary>
    public float EndingCreditsFilmStrength => Mathf.Clamp(endingCreditsFilmStrength, 0f, 2f);

    /// <summary>发牌牌堆的屏幕视口坐标（0,0 左下，1,1 右上）。</summary>
    public Vector2 DealPileViewport => dealPileViewport;

    /// <summary>是否在牌堆位置显示一张卡大小的提示框。</summary>
    public bool ShowDealPileHint => showDealPileHint;

    /// <summary>发牌飞行时长（秒）。</summary>
    public float DealFlyDuration => Mathf.Max(0.01f, dealFlyDuration);

    /// <summary>两张牌之间的发牌间隔（秒）。</summary>
    public float DealInterval => Mathf.Max(0f, dealInterval);

    /// <summary>发牌运动曲线（横轴 = 进度，纵轴 = 已飞过的比例）。</summary>
    public AnimationCurve DealMotionCurve => dealMotionCurve;

    /// <summary>是否把桌角物件藏到第一条线索 / 第一篇报纸出现再放出来。</summary>
    public bool PropIntroEnabled => propIntroEnabled;

    /// <summary>触发后等多久开始滑入（秒）。</summary>
    public float PropIntroDelay => Mathf.Max(0f, propIntroDelay);

    /// <summary>滑入时长（秒）。</summary>
    public float PropIntroDuration => Mathf.Max(0.01f, propIntroDuration);

    /// <summary>滑入起点偏离终点的距离（米）。</summary>
    public float PropIntroDistance => Mathf.Max(0f, propIntroDistance);

    /// <summary>滑入方向（度，桌面平面内）。</summary>
    public float PropIntroAngle => propIntroAngle;

    /// <summary>滑入曲线。</summary>
    public AnimationCurve PropIntroCurve => propIntroCurve;

    /// <summary>调试：是否画出滑入轨迹。</summary>
    public bool PropIntroShowPath => propIntroShowPath;

    /// <summary>某件物件的滑入起点；没手填就按「方向 + 距离」从终点推算。</summary>
    public Vector3 ResolvePropIntroStart(TableProp.PropKind kind, Vector3 rest)
    {
        PropIntroStart custom = kind == TableProp.PropKind.Notebook
            ? propIntroNotebookStart
            : propIntroNewspaperStart;

        if (custom != null && custom.useOverride)
        {
            return custom.position;
        }

        float angle = propIntroAngle * Mathf.Deg2Rad;
        Vector3 direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        return rest + direction * PropIntroDistance;
    }

    /// <summary>开局教学卡边缘光晕的全部参数。</summary>
    public TutorGlowSettings TutorGlow => tutorGlow.Clamped();

    /// <summary>编辑器按钮用：把单次闪烁曲线重置成默认的正弦脉冲。</summary>
    public void ResetBlinkCurve()
    {
        tutorGlow.BlinkCurve = TutorGlowSettings.CreatePulseCurve();
        ApplyTutorGlow();
    }

    /// <summary>
    /// 恢复默认配置：把所有可调参数还原成字段初始值。
    /// 场景对象引用（主光 Light、相机、光晕预设）不算可调参数，保留不动。
    /// </summary>
    public void ResetToDefaults()
    {
        // 主光
        lightColor = new Color(1f, 0.84f, 0.62f, 1f);
        lightIntensity = 3f;
        lightRange = 4f;
        shadowStrength = 1f;
        spotAngle = 85f;
        innerSpotAngle = 40f;

        // 闪烁
        flickerEnabled = true;
        flickerAmount = 0.3f;
        flickerSpeed = 2.5f;
        jitterAmount = 0.08f;

        // 环境
        ambientColor = new Color(0.38f, 0.35f, 0.32f, 1f);
        cameraBackground = new Color(0.03f, 0.03f, 0.03f, 1f);

        // 分地点灯光
        placeLights = CreateDefaultPlaceLights();

        // 场景切换动画
        sceneLightMoveAwayDuration = 0.35f;
        sceneLightMoveInDuration = 0.45f;
        sceneLightMoveAwayDistance = 80f;

        // 卡牌手感
        hoverHeight = 0.06f;
        followSpeed = 20f;
        liftClearance = 0.006f;
        flipDuration = 0.22f;

        // 卡牌尺寸
        cardScale = 1f;
        selectedScale = 1.08f;
        locationCardScale = 1.4f;

        // 盖章
        stampStartLift = 0.004f;
        stampStartScale = 1.05f;
        stampPressScale = 0.94f;
        stampBounceScale = 1.02f;
        stampDropDuration = 0.30f;
        stampBounceDuration = 0.20f;
        stampSettleDuration = 0.20f;

        // 卡槽
        slotIdleColor = new Color(0.55f, 0.55f, 0.58f, 1f);
        slotHoverColor = new Color(0.9f, 0.2f, 0.16f, 1f);
        slotRejectColor = new Color(0.22f, 0.22f, 0.24f, 1f);
        slotFilledColor = new Color(0.88f, 0.76f, 0.5f, 1f);
        slotHeightFactor = 0.95f;
        slotWorldGap = 0.02f;
        slotCardFit = 0.624f;
        slotCardTiltYaw = 16f;
        slotCardLift = 0.006f;

        // 开局教学光晕（tutorGlowProfile 引用保留）
        tutorGlow = TutorGlowSettings.Default;

        // 桌面物件出场
        propIntroEnabled = true;
        propIntroDelay = 0.15f;
        propIntroDuration = 0.55f;
        propIntroDistance = 1.4f;
        propIntroAngle = 0f;
        propIntroCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        propIntroNotebookStart = new PropIntroStart();
        propIntroNewspaperStart = new PropIntroStart();
        propIntroShowPath = false;

        // 发牌牌堆
        dealPileViewport = new Vector2(0f, 1f);
        showDealPileHint = false;
        dealFlyDuration = 0.32f;
        dealInterval = 0.08f;
        dealMotionCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        // 右下角按钮
        buttonWidth = 120f;
        buttonHeight = 120f;
        buttonMargin = 24f;

        // 结局字幕
        endingCreditsScrollSpeed = 78f;
        endingCreditsFilmStrength = 1f;

        // 笔记本底图
        notebookBackgroundSprite = null;
        notebookBackgroundOffset = Vector2.zero;
        notebookBackgroundScale = Vector2.one;

        // 笔记本提示文本
        notebookHintFontSize = 14f;
        notebookHintAlignment = NotebookHintAlignment.Left;
        notebookHintPosition = new Vector2(58f, 22f);

        Apply();
    }

    /// <summary>保存光晕预设用的资产（可能为空，Awake 时会自动找）。</summary>
    public TutorGlowProfile TutorGlowProfile => tutorGlowProfile;

    /// <summary>供编辑器保存按钮把新建的预设挂回来。</summary>
    public void AssignTutorGlowProfile(TutorGlowProfile profile)
    {
        tutorGlowProfile = profile;
        if (profile != null)
        {
            tutorGlow = profile.Settings;
        }
    }

    /// <summary>选中时的放大倍数（至少 1，选中只会变大不会变小）。</summary>
    public float SelectedScale => Mathf.Max(1f, selectedScale);

    /// <summary>[CHECKED] 落章动画参数，发牌时下发给每张卡；改完立刻推给场上的卡。</summary>
    public StampSettings Stamp => new StampSettings
    {
        DropDuration = stampDropDuration,
        BounceDuration = stampBounceDuration,
        SettleDuration = stampSettleDuration,
        StartLift = stampStartLift,
        StartScale = stampStartScale,
        PressScale = stampPressScale,
        BounceScale = stampBounceScale,
    }.Clamped();

    /// <summary>
    /// 某张卡该用的 localScale：未选中 = 统一缩放，选中 = 再乘选中倍数。
    /// 运行时生成卡牌的代码（CardSpawner / TableInteraction）也调它，
    /// 保证新生成的卡和 Inspector 里调的值一致。
    /// </summary>
    public float ScaleFor(bool selected)
    {
        return selected ? CardScale * SelectedScale : CardScale;
    }

    /// <summary>Inspector 里改任何值都会调用，编辑模式下也能立刻看到效果。</summary>
    private void OnValidate()
    {
        Apply();
    }

    private void Awake()
    {
        LoadTutorGlowPreset();
        Apply();
    }

    /// <summary>
    /// 进 Play 时优先用保存下来的预设；场景里没挂资产时在编辑器里自动找
    /// Assets/Data 下的 TutorGlowProfile，保证"点一次保存，下次直接生效"。
    /// </summary>
    private void LoadTutorGlowPreset()
    {
#if UNITY_EDITOR
        if (tutorGlowProfile == null)
        {
            string[] guids = UnityEditor.AssetDatabase.FindAssets("t:TutorGlowProfile");
            if (guids.Length > 0)
            {
                tutorGlowProfile = UnityEditor.AssetDatabase.LoadAssetAtPath<TutorGlowProfile>(
                    UnityEditor.AssetDatabase.GUIDToAssetPath(guids[0]));
            }
        }
#endif
        if (tutorGlowProfile != null)
        {
            tutorGlow = tutorGlowProfile.Settings;
        }
    }

    /// <summary>把当前配置推给场景里的灯、环境、所有卡牌和右下角按钮。</summary>
    public void Apply()
    {
        EnsureBlinkCurve();
        EnsurePlaceLights();
        ResolveRefs();
        ApplyLighting();
        ApplyEnvironment();
        ApplyCards();
        ApplyTutorGlow();
        ApplyGameControls();
        ApplyNotebookBackground();
        ApplyNotebookHintTuning();
    }

    /// <summary>
    /// 应用某个地点的灯光覆盖（主光 + 环境光）。返回 false 时调用方应退回自己的地点配置。
    /// 供 TableEnvironment 在切换地点时调用；编辑器的场景投影截图也走这条路径。
    /// </summary>
    public bool ApplyPlaceLighting(string sceneId)
    {
        ResolveRefs();

        if (!TryGetPlaceLight(sceneId, out PlaceLightSetting setting))
        {
            return false;
        }

        appliedPlaceLight = setting;
        ApplyLightToKeyLight(
            setting.lightColor,
            setting.lightIntensity,
            setting.lightRange,
            setting.shadowStrength,
            setting.spotAngle,
            setting.innerSpotAngle);
        RenderSettings.ambientLight = setting.ambientColor;
        return true;
    }

    /// <summary>按场景 ID（S00~S04）取地点灯光覆盖；没有配置时返回 false。</summary>
    public bool TryGetPlaceLight(string sceneId, out PlaceLightSetting setting)
    {
        setting = null;
        if (placeLights == null || !TryParsePlaceId(sceneId, out PlaceId place))
        {
            return false;
        }

        foreach (PlaceLightSetting item in placeLights)
        {
            if (item != null && item.place == place)
            {
                setting = item;
                return true;
            }
        }

        return false;
    }

    public static bool TryParsePlaceId(string sceneId, out PlaceId place)
    {
        switch (sceneId)
        {
            case "S00": place = PlaceId.S00; return true;
            case "S01": place = PlaceId.S01; return true;
            case "S02": place = PlaceId.S02; return true;
            case "S03": place = PlaceId.S03; return true;
            case "S04": place = PlaceId.S04; return true;
            default: place = PlaceId.S00; return false;
        }
    }

    private void EnsurePlaceLights()
    {
        if (placeLights == null || placeLights.Length == 0)
        {
            placeLights = CreateDefaultPlaceLights();
        }
    }

    private static PlaceLightSetting[] CreateDefaultPlaceLights()
    {
        return new[]
        {
            new PlaceLightSetting
            {
                place = PlaceId.S00,
                lightIntensity = 3.06f,
                lightRange = 4f,
                ambientColor = new Color(0.26f, 0.26f, 0.2652f, 1f),
            },
            new PlaceLightSetting
            {
                place = PlaceId.S01,
                lightIntensity = 2.68f,
                lightRange = 4f,
                ambientColor = new Color(0.21f, 0.21f, 0.2142f, 1f),
            },
            new PlaceLightSetting
            {
                place = PlaceId.S02,
                lightIntensity = 8.03f,
                lightRange = 4f,
                ambientColor = new Color(0.15f, 0.15f, 0.153f, 1f),
            },
            new PlaceLightSetting
            {
                place = PlaceId.S03,
                lightIntensity = 5.19f,
                lightRange = 4f,
                ambientColor = new Color(0.23f, 0.23f, 0.2346f, 1f),
            },
            new PlaceLightSetting
            {
                place = PlaceId.S04,
                lightIntensity = 6.15f,
                lightRange = 4f,
                ambientColor = new Color(0.26f, 0.26f, 0.2652f, 1f),
            },
        };
    }

    /// <summary>旧场景/旧预设里没有曲线字段时，补一条默认的正弦脉冲。</summary>
    private void EnsureBlinkCurve()
    {
        if (tutorGlow.BlinkCurve == null || tutorGlow.BlinkCurve.length == 0)
        {
            tutorGlow.BlinkCurve = TutorGlowSettings.CreatePulseCurve();
        }
    }

    private TableEnvironment tableEnvironment;
    private PlaceLightSetting appliedPlaceLight;

    private void ResolveRefs()
    {
        if (keyLight == null)
        {
            GameObject go = GameObject.Find("KeyLight");
            if (go != null)
            {
                keyLight = go.GetComponent<Light>();
            }
        }

        if (sceneCamera == null)
        {
            sceneCamera = Camera.main;
        }

        if (tableEnvironment == null)
        {
            tableEnvironment = FindAnyObjectByType<TableEnvironment>(FindObjectsInactive.Include);
        }
    }

    private void ApplyLighting()
    {
        appliedPlaceLight = null;

        // 主场景里地点切换由 TableEnvironment 驱动，这里按它当前的地点取覆盖参数；
        // 没有地点配置（或地点不在枚举内）时回退到上方全局灯光。
        if (tableEnvironment != null && ApplyPlaceLighting(tableEnvironment.CurrentSceneId))
        {
            return;
        }

        ApplyLightToKeyLight(
            lightColor,
            lightIntensity,
            lightRange,
            shadowStrength,
            spotAngle,
            innerSpotAngle);
    }

    private void ApplyLightToKeyLight(
        Color color,
        float intensity,
        float range,
        float shadow,
        float spot,
        float innerSpot)
    {
        if (keyLight == null)
        {
            return;
        }

        keyLight.color = color;
        keyLight.range = range;
        keyLight.shadowStrength = shadow;

        if (keyLight.type == LightType.Spot)
        {
            keyLight.spotAngle = spot;
            keyLight.innerSpotAngle = innerSpot;
        }

        // "主光 → 强度"就是基准亮度：闪烁开的时候 LampFlicker 在这个值上波动，
        // 关掉的时候直接用它。之前把两者拆成两个参数，
        // 导致闪烁开着时调"主光强度"完全没反应。
        keyLight.intensity = Mathf.Max(0f, intensity);

        var flicker = keyLight.GetComponent<LampFlicker>();
        if (flicker != null)
        {
            flicker.Configure(
                flickerEnabled, keyLight.intensity, flickerAmount, flickerSpeed, jitterAmount);
        }
    }

    private void ApplyEnvironment()
    {
        RenderSettings.ambientLight = appliedPlaceLight != null
            ? appliedPlaceLight.ambientColor
            : ambientColor;

        if (sceneCamera != null)
        {
            sceneCamera.backgroundColor = cameraBackground;
        }
    }

    private void ApplyCards()
    {
        foreach (CardInteract card in FindObjectsByType<CardInteract>(FindObjectsInactive.Include))
        {
            card.ApplyConfig(hoverHeight, followSpeed, liftClearance, flipDuration);

            // 统一缩放写在 CardInteract 里：选中放大要基于这个值算，
            // 否则一选中就把卡缩回 1（之前的写死 1.08 就是这个毛病）。
            // 地点牌在统一缩放的基础上再放大（「卡牌尺寸」里的地点牌倍率）。
            var view = card.GetComponent<CardView>();
            float baseScale = CardScale;
            if (view != null && view.IsLocation)
            {
                baseScale *= LocationCardScale;
            }

            card.ApplyScale(baseScale, SelectedScale);

            // 落章动画的参数也一起推给卡：菜单里改完立刻生效
            if (view != null)
            {
                view.ConfigureStamp(Stamp);
            }
        }
    }

    private GameControls gameControls;

    /// <summary>把整组光晕参数推给场上所有教学高亮；Play 中调滑条会立刻重建或刷新。</summary>
    private void ApplyTutorGlow()
    {
        foreach (TutorHighlight highlight in FindObjectsByType<TutorHighlight>(FindObjectsInactive.Include))
        {
            highlight.SetSettings(tutorGlow);
        }

        // 行动按钮上的教学光晕与卡牌光晕共用一组参数；单独同步一次，
        // 保证 Play 中拖动 ButtonGlowScale 时已经显示的按钮光晕也会立即缩放。
        foreach (ActionPanel panel in FindObjectsByType<ActionPanel>(FindObjectsInactive.Include))
        {
            panel.SetTutorialGlowSettings(tutorGlow);
        }
    }

    /// <summary>
    /// 右下角退出按钮的尺寸。GameControls 是自己建 Canvas 的，
    /// 所以只能由 Config 把参数推过去；Inspector 里一改就走 OnValidate → Apply，
    /// Play 中也能立刻看到按钮变大变小。
    /// </summary>
    private void ApplyGameControls()
    {
        if (gameControls == null)
        {
            gameControls = FindFirstObjectByType<GameControls>(FindObjectsInactive.Include);
        }

        if (gameControls == null)
        {
            return;
        }

        gameControls.ApplyLayout(buttonWidth, buttonHeight, buttonMargin);
    }

    /// <summary>
    /// 把笔记本底图的替换图 / 位置 / 缩放推给场景里的 NotebookPanel。
    /// 编辑模式下也会执行，因此不进 Play 也能在 Game 视图预览。
    /// </summary>
    private void ApplyNotebookBackground()
    {
        if (notebookBackgroundScale.x <= 0f && notebookBackgroundScale.y <= 0f)
        {
            notebookBackgroundScale = Vector2.one;
        }

        foreach (NotebookPanel panel in FindObjectsByType<NotebookPanel>(FindObjectsInactive.Include))
        {
            panel.ApplyBackgroundTuning(
                notebookBackgroundSprite,
                notebookBackgroundOffset,
                notebookBackgroundScale);
        }
    }

    /// <summary>
    /// 把笔记本提示文本的字号 / 对齐 / 位置推给场景里的 NotebookPanel。
    /// 编辑模式下也会执行，保存到场景后不进 Play 也能在 Game 视图预览。
    /// </summary>
    private void ApplyNotebookHintTuning()
    {
        float fontSize = Mathf.Clamp(notebookHintFontSize, 6f, 96f);
        foreach (NotebookPanel panel in FindObjectsByType<NotebookPanel>(FindObjectsInactive.Include))
        {
            panel.ApplyHintTuning(fontSize, notebookHintAlignment, notebookHintPosition);
        }
    }
}

/// <summary>笔记本左下角提示文本的对齐方式。</summary>
public enum NotebookHintAlignment
{
    [InspectorName("左对齐")] Left = 0,
    [InspectorName("居中")] Center = 1,
    [InspectorName("右对齐")] Right = 2,
}

/// <summary>
/// 单件桌面物件的滑入起点。手填世界坐标方便对准画面边缘；
/// 不勾 Override 就退回 TableConfig 里的「方向 + 距离」推算。
/// </summary>
[System.Serializable]
public sealed class PropIntroStart
{
    [Tooltip("勾上就用下面的世界坐标当起点；不勾则用「方向 + 距离」推算")]
    public bool useOverride;

    [Tooltip("起点世界坐标（桌面平面）。Y 一般跟物件齐平，只改 X / Z 就行")]
    public Vector3 position;
}

