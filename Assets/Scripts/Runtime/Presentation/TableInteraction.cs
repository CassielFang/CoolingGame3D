using System;
using System.Collections.Generic;
using CoolingGame.Core;
using CoolingGame.Runtime.Art;
using CoolingGame.Runtime.Data;
using CoolingGame.Runtime.UI;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 桌面主控：接数据、管卡牌物体、处理点击选中与行动执行。
    ///
    /// 交互按主策流程图：点主卡 → 操作面板列行动 → 选行动 → 点别的卡填槽 → 确认。
    /// 拖放仍然由 <see cref="CardInteract"/> 负责，这里不碰拖拽/整摞逻辑。
    /// </summary>
    public sealed class TableInteraction : MonoBehaviour
    {
        [Header("引用")]
        [SerializeField] private ArtCatalog artCatalog;
        [SerializeField] private CardVisualProfile visualProfile;
        [SerializeField] private TMP_FontAsset uiFont;
        [Tooltip("结局滚动字幕顶部的游戏图标；留空则不显示图标")]
        [SerializeField] private Texture2D creditsIcon;
        [Tooltip("结局滚动字幕两侧的素材：0 胶片卡背、1 车票、2 裁布刀、3 信、4 文件夹")]
        [SerializeField] private Texture2D[] creditsDecorTextures;
        [SerializeField] private Transform cardRoot;

        [Header("摆放")]
        [Tooltip("卡牌中心的 Y。桌面顶面在 0 时用 0.012 左右")]
        [SerializeField] private float restHeight = 0.012f;

        [Header("桌面可用区域（卡牌只能放进来，发牌也落在这里）")]
        [Tooltip("区域中心（XZ），发牌位置就是这个点")]
        [SerializeField] private Vector2 playAreaCenter = new Vector2(0f, 0f);
        [Tooltip("区域大小（X = 左右宽，Y = 前后深）")]
        [SerializeField] private Vector2 playAreaSize = new Vector2(2.4f, 1.4f);
        [Tooltip("在 Game 视图里也画黄色线框（默认关，只在 Scene 视图用 Gizmos 显示）")]
        [SerializeField] private bool showAreaFrame = false;

        [Header("发牌区（新卡一张张从牌堆放过来）")]
        [Tooltip("牌堆位置（XZ），没有路线实现时的老发牌起点")]
        [SerializeField] private Vector2 deckPosition = new Vector2(1.22f, -0.78f);
        [Tooltip("发牌起点：屏幕归一化坐标（0,0 = 左下，1,1 = 右上）。默认左上角。TableConfig 里也有同一项，优先用 Config 的值")]
        [SerializeField] private Vector2 dealSpawnViewport = new Vector2(0f, 1f);
        [Tooltip("发牌落点（右上角偏移，0 就是区域正中间）")]
        [SerializeField] private Vector2 dealStart = new Vector2(0f, 0f);
        [SerializeField] private Vector2 dealCell = new Vector2(0.34f, 0.38f);
        [SerializeField, Min(1)] private int dealPerRow = 3;
        [SerializeField, Min(1)] private int dealMaxRows = 4;
        [Tooltip("一张卡飞过来的时长")]
        [SerializeField, Range(0.1f, 1f)] private float dealFlyDuration = 0.32f;
        [Tooltip("两张卡之间的间隔")]
        [SerializeField, Range(0f, 0.5f)] private float dealInterval = 0.08f;

        [Header("点击")]
        [Tooltip("按下到松开移动超过这么多像素就算拖拽，不算点击")]
        [SerializeField] private float clickTolerance = 8f;

        [Header("卡牌手感（生成时写给 CardInteract）")]
        [Tooltip("拿起来悬停的高度。太低影子会被卡自己盖住")]
        [SerializeField, Range(0.01f, 0.3f)] private float hoverHeight = 0.12f;
        [SerializeField, Range(1f, 60f)] private float followSpeed = 20f;
        [SerializeField, Range(0.005f, 0.05f)] private float liftClearance = 0.012f;
        [SerializeField, Range(0.05f, 1f)] private float flipDuration = 0.22f;

        private CaseSession _session;
        private ActionPanel _panel;
        private ICardPopup _popup;
        private ISceneProjectionTransition _sceneProjection;
        private PortraitLayer _portraits;
        private DialogueOverlay _dialogue;
        private NotebookPanel _notebook;
        private NewspaperPanel _newspaper;
        private TableEnvironment _environment;

        /// <summary>最近一次触发的报纸：报纸物件未指定固定报纸时，点开的就是这一份。</summary>
        private string _lastTriggeredNewspaperId;
        private TalkView _talkView;
        private bool _talkPending;

        /// <summary>MP01 第一次出现时的教学阶段。</summary>
        private enum Mp01TutorialPhase
        {
            None,
            Animating,
            WaitMp01,
            WaitI01,
            WaitInvestigate,
        }

        private Mp01TutorialPhase _mp01TutorialPhase;
        private CardView _tutorialGlowView;
        private CardView _openingGlowView;
        private string _openingTutorialCardId;
        private bool _mp01TutorialDone;

        private bool Mp01TutorialActive => _mp01TutorialPhase != Mp01TutorialPhase.None;

        /// <summary>教学期间只有当前带光晕的目标才允许点击/拖动。</summary>
        private bool IsCardAllowedByTutorial(string cardId)
        {
            if (!Mp01TutorialActive)
            {
                return true;
            }

            if (_mp01TutorialPhase == Mp01TutorialPhase.WaitMp01)
            {
                return cardId == "MP01";
            }

            if (_mp01TutorialPhase == Mp01TutorialPhase.WaitI01)
            {
                return cardId == "I01";
            }

            return false;
        }

        private TutorGlowSettings ResolveTutorGlow()
        {
            TableConfig config = ResolveTableConfig();
            return config != null ? config.TutorGlow : TutorGlowSettings.Default;
        }

        /// <summary>MP01 第一次发到桌上后开始一段引导：MP01 → I01 → 调查按钮。</summary>
        private void TryStartMp01Tutorial()
        {
            if (_mp01TutorialDone || Mp01TutorialActive)
            {
                return;
            }

            if (_session == null || _session.CurrentCaseStage != CaseStage.Stage1)
            {
                return;
            }

            if (_session.GetCard("MP01") == null)
            {
                return;
            }

            if (!_views.TryGetValue("MP01", out CardView view) || view == null)
            {
                return;
            }

            if (!view.gameObject.activeInHierarchy)
            {
                return;
            }

            StartCoroutine(Mp01TutorialStartRoutine(view));
        }

        private System.Collections.IEnumerator Mp01TutorialStartRoutine(CardView view)
        {
            _mp01TutorialPhase = Mp01TutorialPhase.Animating;
            ClearTutorialCardGlow();
            ClearOpeningCardGlow();
            _openingTutorialCardId = null;
            _panel?.HideTutorialGlow();
            RefreshCardsInteractable();

            CardState state = _session.GetCard("MP01");
            if (state != null && !state.IsFaceUp && _session.Reveal("MP01"))
            {
                yield return FlipCardVisual(view);
            }

            if (view == null)
            {
                _mp01TutorialPhase = Mp01TutorialPhase.None;
                RefreshCardsInteractable();
                yield break;
            }

            _mp01TutorialPhase = Mp01TutorialPhase.WaitMp01;
            ShowTutorialCardGlow(view);
            RefreshCardsInteractable();
        }

        private System.Collections.IEnumerator Mp01TutorialRevealI01Routine()
        {
            _mp01TutorialPhase = Mp01TutorialPhase.Animating;
            ClearTutorialCardGlow();
            RefreshCardsInteractable();

            if (!_views.TryGetValue("I01", out CardView view) || view == null)
            {
                FinishMp01Tutorial();
                yield break;
            }

            CardState state = _session.GetCard("I01");
            if (state != null && !state.IsFaceUp && _session.Reveal("I01"))
            {
                yield return FlipCardVisual(view);
            }

            if (view == null)
            {
                FinishMp01Tutorial();
                yield break;
            }

            _mp01TutorialPhase = Mp01TutorialPhase.WaitI01;
            ShowTutorialCardGlow(view);
            RefreshCardsInteractable();
        }

        private void EnterMp01InvestigateStep()
        {
            _mp01TutorialPhase = Mp01TutorialPhase.WaitInvestigate;
            ClearTutorialCardGlow();
            _panel?.ShowTutorialGlow(ActionKind.Investigate, ResolveTutorGlow());
            RefreshCardsInteractable();
        }

        private void FinishMp01Tutorial()
        {
            _mp01TutorialDone = true;
            _mp01TutorialPhase = Mp01TutorialPhase.None;
            ClearTutorialCardGlow();
            _panel?.HideTutorialGlow();
            RefreshCardsInteractable();
        }

        private void ShowTutorialCardGlow(CardView view)
        {
            ClearTutorialCardGlow();
            if (view == null)
            {
                return;
            }

            TutorHighlight.Attach(view.gameObject, ResolveTutorGlow());
            _tutorialGlowView = view;
        }

        private void ClearTutorialCardGlow()
        {
            if (_tutorialGlowView != null)
            {
                var old = _tutorialGlowView.GetComponentInChildren<TutorHighlight>(true);
                if (old != null)
                {
                    Destroy(old.gameObject);
                }
            }

            _tutorialGlowView = null;
        }

        /// <summary>
        /// 开局手牌（当前剧本为 I00）先套上外描边光晕，玩家点下它之后收起。
        /// 它不锁卡、不改变教学阶段，只是让第一步“点哪张牌”一进游戏就看得见。
        /// </summary>
        private void ShowOpeningCardGlow()
        {
            ClearOpeningCardGlow();
            _openingTutorialCardId = null;

            if (_session == null || _session.CurrentCaseStage != CaseStage.Stage1)
            {
                return;
            }

            foreach (CardState card in _session.Cards)
            {
                if (card == null || card.Id == null)
                {
                    continue;
                }

                if (!_views.TryGetValue(card.Id, out CardView view) || view == null)
                {
                    continue;
                }

                // 开局桌面可能还被主菜单挡着；这里和旧版开场教学一样不看 active。
                TutorHighlight.Attach(view.gameObject, ResolveTutorGlow());
                _openingGlowView = view;
                _openingTutorialCardId = view.CardId;
                return;
            }
        }

        private void ClearOpeningCardGlow()
        {
            if (_openingGlowView != null)
            {
                var old = _openingGlowView.GetComponentInChildren<TutorHighlight>(true);
                if (old != null)
                {
                    Destroy(old.gameObject);
                }
            }

            _openingGlowView = null;
        }

        /// <summary>玩家选中 / 确认调查的提示流程是否还在进行。</summary>
        internal bool IsMp01TutorialActive => Mp01TutorialActive;

        /// <summary>开局第一批发牌不弹感叹号，之后的才算"笔记本有变化"。</summary>
        private bool _gameStarted;

        private int _lastNotebookSignature = -1;

        /// <summary>笔记本里有玩家还没看的新内容。</summary>
        private bool _notebookHasNews;

        private TableProp _pressedProp;

        /// <summary>场景里的统一配置（卡牌缩放从它取）。没有就不缩放。</summary>
        private TableConfig _tableConfig;

        private readonly Dictionary<string, CardView> _views = new Dictionary<string, CardView>(StringComparer.Ordinal);
        private readonly List<string> _context = new List<string>();

        /// <summary>已经被收进卡槽、暂时从桌上藏起来的卡 → 它原来在桌上的位置。</summary>
        private readonly Dictionary<string, SlotCardState> _slotCards = new Dictionary<string, SlotCardState>(StringComparer.Ordinal);
        private readonly List<ActionOption> _currentOptions = new List<ActionOption>();
        private readonly Queue<DealRequest> _dealQueue = new Queue<DealRequest>();

        /// <summary>
        /// 已生成但还没真正发到桌上的卡：发牌前一直藏着。
        /// 场景切换中点刷新可见性、移除部分卡等操作不能把它们提前显形。
        /// </summary>
        private readonly HashSet<string> _hiddenUntilDeal = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>新卡出场路线（Assembly-CSharp 的 FocusTest.CardDealPath 实现）；没有就退回旧的中心堆叠。</summary>
        private ICardDealPath _dealPath;

        /// <summary>同一次行动 / 同一个阶段节点产出的卡算一批，这批共用一条发牌路线。</summary>
        private string _dealBatchSourceId;
        private bool _dealBatchOpen;
        private int _dealBatchIndex;

        /// <summary>正在执行的那次行动的主卡：这次行动产出的新卡就从它身上发出来。</summary>
        private string _pendingActionSourceId;

        /// <summary>行动开始时记下的主卡位置：主卡被消耗/销毁后，来源格还能继续发牌，不留空。</summary>
        private Vector3 _pendingActionSourcePosition;

        /// <summary>
        /// 排队等发的新卡。落点在真正发牌时才规划：那时行动已结算完，
        /// 来源卡有没有被消耗已经确定，来源格该不该让出来也就知道了。
        /// </summary>
        private struct DealRequest
        {
            public CardView View;

            /// <summary>没有路线实现时的兜底落点（中心叠放）。</summary>
            public Vector3 Target;

            /// <summary>这批新卡的来源卡（空 = 没有来源，从中心开始）。</summary>
            public string SourceId;

            /// <summary>来源卡在行动开始时的位置。</summary>
            public Vector3 SourcePosition;
        }

        /// <summary>侦探卡 id（MP01/MP02）：点它们可以切换办案人。</summary>
        private readonly HashSet<string> _bundleDetectiveIds = new HashSet<string>(StringComparer.Ordinal);

        private string _primaryId;
        private ActionKind? _selectedAction;
        private int _dealIndex;
        private bool _dealing;
        private bool _sceneTransitionInProgress;

        /// <summary>
        /// 正在同步处理一次行动确认（Perform + 结算演出入队）。
        /// 这期间流程不能提前推进到下一节点，否则下一节点的开场对白会排在本次行动的对白前面。
        /// </summary>
        private bool _actionInProgress;

        /// <summary>结局滚动字幕；播完后黑屏保留并继续挡住桌面输入，只显示右下角退出按钮。</summary>
        private EndingCreditsOverlay _endingCredits;
        private bool _endingCreditsStarted;
        private GameControls _endingGameControls;

        /// <summary>测试面板（G+M）直接预览滚动字幕时用；播完自动收起，不影响正式流程。</summary>
        private EndingCreditsOverlay _endingCreditsPreview;
        private GameControls _endingPreviewGameControls;
        private bool _endingPreviewControlsWereVisible;

        private bool _pressed;
        private Vector2 _pressPosition;
        private string _pressedCardId;

        public CaseSession Session => _session;
        public IReadOnlyCollection<CardView> CardViews => _views.Values;

        /// <summary>桌面可用区域中心（XZ）。外部工具（如网格吸附）只读。</summary>
        public Vector2 PlayAreaCenter => playAreaCenter;

        /// <summary>桌面可用区域大小（X = 左右宽，Y = 前后深）。</summary>
        public Vector2 PlayAreaSize => playAreaSize;

        private LineRenderer _areaFrame;

        /// <summary>调试用：牌堆位置的「一张卡大小」提示框（TableConfig 的开关控制）。</summary>
        private LineRenderer _dealPileHint;

        /// <summary>可见的桌面区域线框（不依赖 Gizmos 开关）。</summary>
        private void RefreshAreaFrame()
        {
            if (!showAreaFrame)
            {
                if (_areaFrame != null)
                {
                    _areaFrame.enabled = false;
                }

                return;
            }

            if (_areaFrame == null)
            {
                var go = new GameObject("PlayAreaFrame");
                go.transform.SetParent(transform, false);

                _areaFrame = go.AddComponent<LineRenderer>();
                _areaFrame.useWorldSpace = true;
                _areaFrame.loop = true;
                _areaFrame.positionCount = 4;
                _areaFrame.startWidth = 0.01f;
                _areaFrame.endWidth = 0.01f;
                _areaFrame.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _areaFrame.receiveShadows = false;

                var material = new Material(Shader.Find("Sprites/Default"))
                {
                    color = new Color(1f, 0.82f, 0.25f, 0.9f),
                };
                _areaFrame.material = material;
            }

            _areaFrame.enabled = true;

            const float y = 0.018f;
            float halfX = playAreaSize.x * 0.5f;
            float halfZ = playAreaSize.y * 0.5f;
            float cx = playAreaCenter.x;
            float cz = playAreaCenter.y;

            _areaFrame.SetPosition(0, new Vector3(cx - halfX, y, cz - halfZ));
            _areaFrame.SetPosition(1, new Vector3(cx - halfX, y, cz + halfZ));
            _areaFrame.SetPosition(2, new Vector3(cx + halfX, y, cz + halfZ));
            _areaFrame.SetPosition(3, new Vector3(cx + halfX, y, cz - halfZ));

            Color color = new Color(1f, 0.82f, 0.25f, 0.9f);
            _areaFrame.startColor = color;
            _areaFrame.endColor = color;
        }

        /// <summary>
        /// 调试用：在发牌牌堆位置画一个一张卡大小的方框（由 TableConfig 的 showDealPileHint 控制，默认关）。
        /// 每帧跟着牌堆位置刷新，方便在 Game 视图里对位置。
        /// </summary>
        private void RefreshDealPileHint()
        {
            TableConfig config = ResolveTableConfig();
            bool show = config != null && config.ShowDealPileHint;

            if (!show)
            {
                if (_dealPileHint != null)
                {
                    _dealPileHint.enabled = false;
                }

                return;
            }

            if (_dealPileHint == null)
            {
                var go = new GameObject("DealPileHint");
                go.transform.SetParent(transform, false);
                go.hideFlags = HideFlags.DontSave;

                _dealPileHint = go.AddComponent<LineRenderer>();
                _dealPileHint.useWorldSpace = true;
                _dealPileHint.loop = true;
                _dealPileHint.positionCount = 4;
                _dealPileHint.startWidth = 0.008f;
                _dealPileHint.endWidth = 0.008f;
                _dealPileHint.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _dealPileHint.receiveShadows = false;
                _dealPileHint.material = new Material(Shader.Find("Sprites/Default"));
            }

            _dealPileHint.enabled = true;

            Color color = new Color(0.45f, 0.85f, 1f, 0.9f);
            _dealPileHint.startColor = color;
            _dealPileHint.endColor = color;

            // 一张卡的世界尺寸：和卡牌统一缩放保持一致，高度随卡背贴图比例
            float scale = config.CardScale;
            Vector2 cardSize = CardFactory.ResolveCardSize(artCatalog, visualProfile);
            float width = Mathf.Max(0.01f, cardSize.x * scale);
            float height = Mathf.Max(0.01f, cardSize.y * scale);

            Vector3 point = DealSpawnPoint();
            float y = restHeight + 0.03f;
            float halfX = width * 0.5f;
            float halfZ = height * 0.5f;

            _dealPileHint.SetPosition(0, new Vector3(point.x - halfX, y, point.z - halfZ));
            _dealPileHint.SetPosition(1, new Vector3(point.x - halfX, y, point.z + halfZ));
            _dealPileHint.SetPosition(2, new Vector3(point.x + halfX, y, point.z + halfZ));
            _dealPileHint.SetPosition(3, new Vector3(point.x + halfX, y, point.z - halfZ));
        }

        /// <summary>在 Scene 视图里画出桌面可用区域（常显淡色，选中时加亮）。</summary>
        private void OnDrawGizmos()
        {
            DrawPlayArea(0.25f);
        }

        private void OnDrawGizmosSelected()
        {
            DrawPlayArea(0.9f);
        }

        private void DrawPlayArea(float alpha)
        {
            Vector3 center = new Vector3(playAreaCenter.x, 0.02f, playAreaCenter.y);
            Vector3 size = new Vector3(playAreaSize.x, 0.004f, playAreaSize.y);

            Gizmos.color = new Color(1f, 0.82f, 0.25f, alpha);
            Gizmos.DrawWireCube(center, size);

            // 发牌点
            Gizmos.color = new Color(0.4f, 0.9f, 1f, alpha);
            Gizmos.DrawWireSphere(
                new Vector3(playAreaCenter.x + dealStart.x, 0.03f, playAreaCenter.y + dealStart.y), 0.06f);
        }

        /// <summary>
        /// 测试用钩子：session 建好、事件还没订阅时调用，可以直接把桌面状态铺到某个进度点。
        /// 因为订阅之前没有任何监听者，回放过程不会触发剧情、报纸和逐张发牌动画。
        /// 编辑器和打包版都可用（G+M 调试面板用）。
        /// </summary>
        public static Action<CaseSession> EditorBeforeSubscribe;

        private bool _initialized;

        private void Start()
        {
            Initialize();
        }

        /// <summary>
        /// 启动（Start 之外再兜一层：万一 Start 没跑到，第一次 Update 也会初始化）。
        /// </summary>
        private void Initialize()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;

            try
            {
                Debug.Log("[桌面] Initialize 开始");

                // 清掉场景里可能残留的卡牌视图（编辑器里调试时留下的空卡）
                if (cardRoot != null)
                {
                    for (int i = cardRoot.childCount - 1; i >= 0; i--)
                    {
                        Destroy(cardRoot.GetChild(i).gameObject);
                    }
                }

                // 每次开局都重新读一遍案例数据：静态缓存会跨 Play 保留，
                // 改了 JSON 之后不清理会拿到上一版剧本。
                CaseContent.ClearCache();
                CaseBundle bundle = CaseContent.Load();

                _bundleDetectiveIds.Clear();
                foreach (DetectiveData detective in bundle.Detectives)
                {
                    if (detective != null && !string.IsNullOrEmpty(detective.Id))
                    {
                        _bundleDetectiveIds.Add(detective.Id);
                    }
                }
                Debug.Log("[桌面] 数据已加载：" + (bundle != null ? bundle.Cards.Count + " 张卡" : "null"));
                _session = new CaseSession(bundle);
                _session.CanAdvanceFlow = CanAdvanceFlow;
                Debug.Log("[桌面] Session 已建立：" + (_session != null));

                // 测试跳进度：先回放 session 状态，再订阅，回放就不会播剧情/动画。
                EditorBeforeSubscribe?.Invoke(_session);

                Subscribe();

                _panel = FindAnyObjectByType<ActionPanel>(FindObjectsInactive.Include);
                _portraits = FindAnyObjectByType<PortraitLayer>(FindObjectsInactive.Include);
                _dialogue = FindAnyObjectByType<DialogueOverlay>(FindObjectsInactive.Include);

                if (_panel == null || _portraits == null || _dialogue == null)
                {
                    Debug.LogError("[桌面] 场景里没有 GameUI 预制体（缺 ActionPanel / PortraitLayer / DialogueOverlay）");
                }

                if (_panel != null)
                {
                    _panel.ActionSelected += OnActionSelected;
                    _panel.ConfirmClicked += OnConfirm;
                    _panel.CancelClicked += OnCancel;
                    _panel.SlotClicked += OnSlotClicked;
                }

                _popup = FindCardPopup();
                if (_popup != null)
                {
                    _popup.SlotRemoveRequested += OnSlotRemoveRequested;
                }

                _dealPath = FindCardDealPath();
                if (_dealPath != null)
                {
                    Debug.Log("[桌面] 发牌路线：" + _dealPath.GetType().Name);
                }

                if (_dialogue != null)
                {
                    _dialogue.Finished += PlayNextDialogue;
                }

                _notebook = FindAnyObjectByType<NotebookPanel>(FindObjectsInactive.Include);
                if (_notebook != null)
                {
                    _notebook.Bind(_session);
                    _notebook.Closed += RestoreProp;
                }

                _newspaper = FindAnyObjectByType<NewspaperPanel>(FindObjectsInactive.Include);
                if (_newspaper != null && _session != null)
                {
                    _newspaper.Bind(_session);
                }
                if (_newspaper != null)
                {
                    _newspaper.Closed += RestoreProp;
                }

                _environment = FindAnyObjectByType<TableEnvironment>(FindObjectsInactive.Include);
                _sceneProjection = FindSceneProjectionTransition();
                _talkView = FindAnyObjectByType<TalkView>(FindObjectsInactive.Include);

                _session.Start();

                // case.json 的 StartingDetectiveId 只作为数据层的默认值/回放兜底；
                // 正式玩法必须由玩家先点办案人卡，再点主卡，所以开局不自动占着办案人。
                _session.ClearDetective();

                // 卡牌只能落在桌面区域内（发牌、拖放都受这个限制）
                CardInteract.PlayArea = new Bounds(
                    new Vector3(playAreaCenter.x, 0.05f, playAreaCenter.y),
                    new Vector3(playAreaSize.x, 0.4f, playAreaSize.y));

                RefreshAreaFrame();

                // 开局手牌直接摆到桌上（构造期没有订阅者，靠这里补生成）
                // 跳进度回放后会话里可能已经有较多牌，这里统一按桌面区域内的网格摆放。
                IReadOnlyList<CardState> initialCards = _session.Cards;
                for (int i = 0; i < initialCards.Count; i++)
                {
                    EnsureView(initialCards[i], i, initialCards.Count);
                }

                // 按当前地点摆好地点卡（警局里不该出现"前往警察局"）
                RefreshCardVisibility();

                // 跳进度回放时报纸事件发生在订阅之前，这里补上最近一份报纸的提示与阅读目标。
                if (!string.IsNullOrEmpty(_session.LastNewspaperId))
                {
                    OnNewspaper(_session.LastNewspaperId);
                }

                // 开局第一张牌先闪一圈外描边，提示玩家从这里开始；
                // 之后 MP01 出现时再接管为办案人教学。
                ShowOpeningCardGlow();
            }
            catch (Exception exception)
            {
                Debug.LogError("[桌面] 启动失败：" + exception);
            }
        }

        private void Subscribe()
        {
            _session.CardArrived += OnCardArrived;
            _session.CardsCleared += OnCardsCleared;
            _session.CardsRemoved += OnCardsRemoved;
            _session.DialogueRequested += OnDialogueRequested;
            _session.QuestionPageCompleted += OnQuestionPageCompleted;
            _session.NewspaperTriggered += OnNewspaper;
            _session.SceneChanged += OnSceneChanged;
            _session.ActionResolved += OnActionResolved;
            _session.FlowNodeEntered += OnFlowNodeEntered;
            _session.CaseStageChanged += OnCaseStageChanged;
        }

        /// <summary>
        /// 场景里实现 <see cref="ICardPopup"/> 的那个组件。
        /// 实现在 Assembly-CSharp（FocusTest），Runtime 的 asmdef 引用不到，所以按接口找。
        /// </summary>
        private ICardPopup FindCardPopup()
        {
            MonoBehaviour[] behaviours = FindObjectsByType<MonoBehaviour>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            for (int i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] is ICardPopup popup)
                {
                    return popup;
                }
            }

            return null;
        }

        /// <summary>
        /// 场景里实现 <see cref="ICardDealPath"/> 的那个组件（FocusTest.CardDealPath）。
        /// 和 <see cref="ICardPopup"/> 一样按接口找，找不到就用旧的发牌行为。
        /// </summary>
        private ICardDealPath FindCardDealPath()
        {
            MonoBehaviour[] behaviours = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include);

            for (int i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] is ICardDealPath path)
                {
                    return path;
                }
            }

            return null;
        }

        /// <summary>
        /// 场景里实现 <see cref="ISceneProjectionTransition"/> 的那个组件（FocusTest.SceneProjectionDirector）。
        /// 和 <see cref="ICardPopup"/> 一样按接口找；找不到时切场景直接换环境、不播动画。
        /// </summary>
        private ISceneProjectionTransition FindSceneProjectionTransition()
        {
            MonoBehaviour[] behaviours = FindObjectsByType<MonoBehaviour>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            for (int i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] is ISceneProjectionTransition transition)
                {
                    return transition;
                }
            }

            return null;
        }

        // ────────────────────────────────────────────────────────────────
        // 发牌批次
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// 行动结算完：后面阶段节点发出来的牌不算这次行动的产物，开新的一批。
        /// </summary>
        private void OnActionResolved(ActionResult result)
        {
            if (result != null && result.Success && _notebook != null && result.NewClues.Count > 0)
            {
                PlayClueFlight(result.NewClues);
            }

            _pendingActionSourceId = null;
            _pendingActionSourcePosition = Vector3.zero;
            CloseDealBatch();
        }

        /// <summary>
        /// 合成完成后，新线索从主卡所在位置飞向桌角的笔记本。
        /// </summary>
        private void PlayClueFlight(IReadOnlyList<ClueEntry> clues)
        {
            Camera cam = Camera.main;
            Vector2 from = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            if (cam != null && _pendingActionSourcePosition != Vector3.zero)
            {
                Vector3 screen = cam.WorldToScreenPoint(_pendingActionSourcePosition);
                if (screen.z >= 0f)
                {
                    from = new Vector2(screen.x, screen.y);
                }
            }

            // 目标优先是桌面上那个合着的笔记本；找不到就退到屏幕右上角。
            Vector2 to = new Vector2(Screen.width * 0.86f, Screen.height * 0.82f);
            TableProp notebookProp = null;
            var props = FindObjectsByType<TableProp>(FindObjectsInactive.Exclude);
            for (int i = 0; i < props.Length; i++)
            {
                if (props[i] != null && props[i].Kind == TableProp.PropKind.Notebook)
                {
                    notebookProp = props[i];
                    break;
                }
            }

            if (notebookProp != null && cam != null)
            {
                Vector3 screen = cam.WorldToScreenPoint(notebookProp.transform.position);
                if (screen.z >= 0f)
                {
                    to = new Vector2(screen.x, screen.y);
                }
            }

            _notebook.PlayClueFlight(clues, from, to);
        }

        /// <summary>进入阶段节点：一个节点发的牌是一批，节点结束就收口。</summary>
        private void OnFlowNodeEntered(FlowNodeData node)
        {
            CloseDealBatch();

            // 离线跳转/异常流程导致教学来不及结束就换阶段时，收掉教学状态。
            if (Mp01TutorialActive && node != null && node.Id != "ST1")
            {
                FinishMp01Tutorial();
            }
        }

        /// <summary>
        /// 这批新卡是不是还接在上一批后面。来源变了（行动产出的牌 → 阶段发的牌）就换一批。
        /// </summary>
        private void EnsureDealBatch(string sourceId, Vector3 sourcePosition, bool sourceAlive)
        {
            if (_dealBatchOpen && string.Equals(_dealBatchSourceId, sourceId, StringComparison.Ordinal))
            {
                return;
            }

            CloseDealBatch();

            _dealBatchOpen = true;
            _dealBatchSourceId = sourceId;
            _dealBatchIndex = 0;

            _dealPath?.BeginBatch(
                sourceId,
                sourcePosition,
                new Vector3(playAreaCenter.x, restHeight, playAreaCenter.y),
                sourceAlive);
        }

        private void CloseDealBatch()
        {
            if (!_dealBatchOpen)
            {
                return;
            }

            _dealBatchOpen = false;
            _dealPath?.EndBatch();
        }

        /// <summary>这张卡的视图现在还在桌上吗（被消耗/清场后就没了）。</summary>
        private bool IsViewAlive(string cardId)
        {
            return !string.IsNullOrEmpty(cardId)
                && _views.TryGetValue(cardId, out CardView view)
                && view != null;
        }

        // ────────────────────────────────────────────────────────────────
        // 输入
        // ────────────────────────────────────────────────────────────────

        private void Update()
        {
            if (!_initialized)
            {
                Initialize();
                return;
            }

            // 封面还挡着时，桌面不接受任何输入：按下的那个键只用来进入游戏，
            // 不会顺带打开笔记本或触发其他快捷键。
            if (MainMenuPanel.IsCoverVisible)
            {
                return;
            }

            // 汇总玩家当前状态；回到 Normal 时继续被演出拦下的流程推进
            RefreshPlayerState();

            // 区域数值改了，线框跟着动
            RefreshAreaFrame();

            // 牌堆位置的调试提示框（TableConfig 里开关，默认关）
            RefreshDealPileHint();

            // 笔记本内容变了就亮感叹号：线索数、问题页数、已填槽数任一变化都算
            if (_session != null)
            {
                int clueCount = _session.Notebook.Entries.Count;
                int pageCount = _session.QuestionBook.Count;
                int filledSlots = 0;
                for (int i = 0; i < _session.QuestionBook.Count; i++)
                {
                    filledSlots += _session.QuestionBook.Pages[i].FilledCount;
                }

                int signature = clueCount * 10000 + pageCount * 100 + filledSlots;
                if (_lastNotebookSignature >= 0 && signature != _lastNotebookSignature)
                {
                    _notebookHasNews = true;
                }

                _lastNotebookSignature = signature;

                // 每帧同步，物件被隐藏（打开笔记本时）再放回来也能正确显示
                SetPropAlert(TableProp.PropKind.Notebook, _notebookHasNews);
            }

            Mouse mouse = Mouse.current;
            if (mouse == null || _session == null)
            {
                return;
            }

            // 前景界面（对白 / 笔记本 / 报纸）打开时：桌面变暗、卡牌不响应鼠标，
            // 只保留"关闭/推进"的输入
            bool dialoguePlaying = _dialogue != null && _dialogue.IsPlaying;
            bool notebookOpen = _notebook != null && _notebook.IsOpen;
            bool newspaperOpen = _newspaper != null && _newspaper.IsOpen;
            bool cgPlaying = IsCgBusy;
            bool transitioning = _sceneTransitionInProgress;
            bool creditsPlaying = (_endingCredits != null && _endingCredits.IsPlaying)
                || (_endingCreditsPreview != null && _endingCreditsPreview.IsPlaying);
            bool modalOpen = dialoguePlaying || notebookOpen || newspaperOpen || cgPlaying || transitioning || creditsPlaying;

            SetCardsLocked(modalOpen);

            if (transitioning)
            {
                // 切场景动画期间玩家不能操作桌面（卡牌/快捷键/卡槽都锁住），动画结束后由 FinishSceneTransition 解锁
                return;
            }

            if (creditsPlaying)
            {
                // 结局滚动字幕接管全部输入；退出按钮由字幕播完后放出，走它自己的 Canvas
                return;
            }

            if (cgPlaying)
            {
                // 简单 CG 演出期间由 SimpleCgOverlay 独占点击；不响应桌面、笔记本与剧情快捷键。
                return;
            }

            if (dialoguePlaying)
            {
                // 推进输入（鼠标点击 / 长按快进 / 空格 / 回车）由 DialogueOverlay 统一处理。
                return;
            }

            if (notebookOpen)
            {
                Keyboard keyboard = Keyboard.current;
                if (keyboard != null
                    && (keyboard.nKey.wasPressedThisFrame || keyboard.escapeKey.wasPressedThisFrame))
                {
                    _notebook.Close();
                }

                return;
            }

            if (newspaperOpen)
            {
                Keyboard keyboard = Keyboard.current;
                if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
                {
                    _newspaper.Close();
                }

                return;
            }

            // 交谈视角：Esc 或点任意处退出（此时桌面被视角挡住、点不到卡牌，必须有出口）
            if (_talkView != null && _talkView.IsActive)
            {
                Keyboard talkKeys = Keyboard.current;
                bool escape = talkKeys != null && talkKeys.escapeKey.wasPressedThisFrame;
                bool click = mouse.leftButton.wasPressedThisFrame;

                if (escape || click)
                {
                    EndTalk();
                }

                return;
            }

            Keyboard keys = Keyboard.current;
            if (keys != null && keys.nKey.wasPressedThisFrame && _notebook != null && !Mp01TutorialActive)
            {
                _panel?.Hide();
                ClearSelection();
                _notebook.Open();
                return;
            }

            Vector2 screen = mouse.position.ReadValue();

            // 拖着一张牌横穿卡槽时让槽亮起来：可放入（红）/ 不可放入（暗）
            if (_popup != null)
            {
                CardInteract dragged = CardInteract.Dragged;
                bool overSlot = dragged != null && _popup.SlotContainsScreenPoint(screen);
                string draggedId = null;
                if (overSlot)
                {
                    CardView draggedView = dragged.GetComponent<CardView>();
                    draggedId = draggedView != null ? draggedView.CardId : null;
                }

                _popup.SetSlotHover(overSlot, overSlot && CanPlaceInSlot(draggedId));
            }

            if (mouse.leftButton.wasPressedThisFrame)
            {
                bool onSlot = _popup != null && _popup.SlotContainsScreenPoint(screen);

                // 点在操作条 / 卡槽上时，这一下整个交给 UI：
                // 不然会同时触发行动、又穿过去选中下面的卡牌或清掉选中。
                if ((_panel != null && _panel.ContainsScreenPoint(screen)) || onSlot)
                {
                    // 点一下已填的卡槽 = 把槽里最后放进去的卡退回来
                    if (onSlot && _context.Count > 0)
                    {
                        OnSlotRemoveRequested();
                    }

                    _pressed = false;
                    _pressedCardId = null;
                    _pressedProp = null;
                    return;
                }

                _pressed = true;
                _pressPosition = screen;
                _pressedCardId = PickCardId(screen);
                _pressedProp = string.IsNullOrEmpty(_pressedCardId) ? PickProp(screen) : null;
            }
            else if (_pressed && mouse.leftButton.wasReleasedThisFrame)
            {
                _pressed = false;
                float moved = (screen - _pressPosition).magnitude;
                if (moved <= clickTolerance && !string.IsNullOrEmpty(_pressedCardId))
                {
                    OnCardClicked(_pressedCardId);
                }
                else if (moved <= clickTolerance && _pressedProp != null)
                {
                    OnPropClicked(_pressedProp);
                }
                else if (moved <= clickTolerance && string.IsNullOrEmpty(_pressedCardId))
                {
                    // 教学期间点空桌不取消教学流程；平时点空桌才清掉办案人阴影。
                    if (!Mp01TutorialActive)
                    {
                        ClearSelection();
                        _portraits?.ClearDeskPortrait();
                        // 立绘收起来时，办案人状态也要一起清掉，避免“桌上没人但配方仍算有办案人”。
                        _session?.ClearDetective();
                    }
                }

                _pressedCardId = null;
                _pressedProp = null;
            }
        }

        /// <summary>射线找桌角物件（笔记本 / 报纸）。</summary>
        private TableProp PickProp(Vector2 screen)
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                return null;
            }

            Ray ray = cam.ScreenPointToRay(screen);
            RaycastHit[] hits = Physics.RaycastAll(ray, 100f);
            foreach (RaycastHit hit in hits)
            {
                if (hit.collider == null)
                {
                    continue;
                }

                var prop = hit.collider.GetComponentInParent<TableProp>();
                if (prop != null)
                {
                    return prop;
                }
            }

            return null;
        }

        /// <summary>
        /// 人物卡 → 立绘 key。P01 / P02 有自己的半身立绘（char/p01_default / char/p02_default）；
        /// 其他证人卡（P04 / P05）用的是剪影立绘 sp0x，和卡 ID 对不上，需要映射。
        /// </summary>
        private static string PortraitKeyOf(string cardId)
        {
            switch (cardId)
            {
                case "P01": return "char/p01_default";
                case "P02": return "char/p02_default";
                case "P04": return "char/sp03_default";
                case "P05": return "char/sp04_default";
                case "P06": return "char/p06_default";
                case "P07": return "char/p07_default";
                case "P08": return "char/p01_default"; // 监牢里的塞德里克：面对面用干净的立绘
                default: return "char/" + cardId.ToLowerInvariant() + "_default";
            }
        }

        private void OnPropClicked(TableProp prop)
        {
            if (Mp01TutorialActive)
            {
                return;
            }

            if (prop == null)
            {
                return;
            }

            _panel?.Hide();
            ClearSelection();

            switch (prop.Kind)
            {
                case TableProp.PropKind.Notebook:
                    HideProp(prop);
                    prop.SetAlert(false);
                    _notebookHasNews = false;   // 玩家已经打开看过了
                    _notebook?.Open();
                    break;

                case TableProp.PropKind.Newspaper:
                    HideProp(prop);
                    prop.SetAlert(false);
                    // 物件上指定了固定报纸就用它；没指定（主场景是空的）用最近触发的那一份
                    OpenNewspaper(string.IsNullOrEmpty(prop.NewspaperId)
                        ? _lastTriggeredNewspaperId
                        : prop.NewspaperId);
                    break;
            }
        }

        private TableProp _hiddenProp;

        /// <summary>打开界面时把桌面上的那个物件收走，关掉再放回去。</summary>
        private void HideProp(TableProp prop)
        {
            _hiddenProp = prop;
            if (prop != null)
            {
                prop.gameObject.SetActive(false);
            }
        }

        private void RestoreProp()
        {
            if (_hiddenProp != null)
            {
                _hiddenProp.gameObject.SetActive(true);
                _hiddenProp = null;
            }
        }

        private void OpenNewspaper(string newspaperId)
        {
            if (_newspaper == null || _session == null)
            {
                return;
            }

            NewspaperData data = null;
            foreach (NewspaperData candidate in _session.Bundle.Newspapers)
            {
                if (string.IsNullOrEmpty(newspaperId) || candidate.Id == newspaperId)
                {
                    data = candidate;
                    break;
                }
            }

            if (data != null)
            {
                _newspaper.Open(data);
            }
        }

        private string PickCardId(Vector2 screen)
        {
            Camera cam = Camera.main;
            return cam != null ? CardView.Pick(cam.ScreenPointToRay(screen), 100f)?.CardId : null;
        }

        /// <summary>
        /// 这张牌是否和别的牌在桌面上重叠（XZ 投影相交）。
        /// 翻牌前用它拦一下：卡边插进旁边的牌里会穿模。
        /// </summary>
        private bool HasCardOverlap(string cardId, float margin = 0.008f)
        {
            if (!_views.TryGetValue(cardId, out CardView view) || view == null)
            {
                return false;
            }

            Collider mine = view.GetComponent<Collider>();
            if (mine == null)
            {
                return false;
            }

            Bounds a = mine.bounds;

            foreach (var pair in _views)
            {
                if (pair.Key == cardId || pair.Value == null)
                {
                    continue;
                }

                Collider other = pair.Value.GetComponent<Collider>();
                if (other == null)
                {
                    continue;
                }

                Bounds b = other.bounds;
                bool overlapXZ =
                    a.min.x < b.max.x - margin && a.max.x > b.min.x + margin &&
                    a.min.z < b.max.z - margin && a.max.z > b.min.z + margin;

                if (overlapXZ && Mathf.Abs(a.center.y - b.center.y) < 0.06f)
                {
                    return true;
                }
            }

            return false;
        }

        private void OnCardClicked(string cardId)
        {
            CardState card = _session.GetCard(cardId);
            if (card == null)
            {
                return;
            }

            // MP01 教学期间只有带光晕的目标可点。
            if (!IsCardAllowedByTutorial(cardId))
            {
                return;
            }

            // 玩家点了开局光晕的那张牌，收起开场提示；之后由正常选中/教学接管。
            if (_openingGlowView != null && _openingGlowView.CardId == cardId)
            {
                ClearOpeningCardGlow();
            }

            // 点办案人卡（莫里森 / 雪莉）= 切换当前办案人。
            // 有些配方必须换人来才能触发（剧本里的「⇄ 切换办案人」）。
            if (card.Definition.Category == CardCategory.Person
                && _bundleDetectiveIds.Contains(cardId)
                && card.IsFaceUp)
            {
                if (_session.ActiveDetectiveId != cardId)
                {
                    _session.SetDetective(cardId);
                    _panel.Hide();
                    ClearSelection();
                    ShowToast("现在是 " + card.Definition.DisplayName + " 办案");
                }

                // 办案人选中后立绘常驻在阴影里；对白里同一张图会亮起，结束后再收回阴影。
                ShowDetectiveDeskPortrait(cardId);

                if (_mp01TutorialPhase == Mp01TutorialPhase.WaitMp01 && cardId == "MP01")
                {
                    StartCoroutine(Mp01TutorialRevealI01Routine());
                }

                return;
            }

            // 背面：先翻开（逻辑 + 视觉一起）
            if (!card.IsFaceUp)
            {
                if (_session.Reveal(cardId)
                    && _views.TryGetValue(cardId, out CardView view)
                    && view != null)
                {
                    StartCoroutine(FlipCardVisual(view));
                }

                return;
            }

            // 点同一张主卡 = 取消选中。
            // （附加卡不再靠"点一张牌"来填：现在是把牌拖进卡槽，见 HandleCardDrop）
            if (_primaryId == cardId && _panel.IsVisible)
            {
                ClearSelection();
                return;
            }

            SelectPrimary(cardId);

            // 选取人物卡不再弹出立绘：只有办案人卡（MP01 / MP02）会在上面的分支里常驻左侧阴影。
            if (_mp01TutorialPhase == Mp01TutorialPhase.WaitI01 && cardId == "I01")
            {
                EnterMp01InvestigateStep();
            }
        }

        /// <summary>办案人卡：常驻左侧阴影，直到换办案人或点空桌。</summary>
        private void ShowDetectiveDeskPortrait(string cardId)
        {
            if (artCatalog == null || _portraits == null)
            {
                return;
            }

            // 立绘就是办案人的视觉状态：只要这张办案人立绘被打开，
            // 立刻同步到 session，避免立绘与配方判定不同步。
            if (_session != null && _session.ActiveDetectiveId != cardId)
            {
                _session.SetDetective(cardId);
            }

            Texture2D portrait = artCatalog.PortraitOf(PortraitKeyOf(cardId));
            _portraits.ShowDeskPortrait(portrait, cardId == "MP02");
        }

        private void SelectPrimary(string cardId)
        {
            _session.Inspect(cardId);
            _primaryId = cardId;
            _context.Clear();
            _selectedAction = null;
            _currentOptions.Clear();
            _currentOptions.AddRange(_session.GetActions(cardId));

            CardState card = _session.GetCard(cardId);
            string title = card != null ? card.Definition.DisplayName : cardId;

            _panel.Show(title, _currentOptions);
            Highlight(cardId);

            if (_popup != null && _views.TryGetValue(cardId, out CardView popupCard) && popupCard != null)
            {
                _popup.ShowFor(popupCard.transform);
            }

            // 只有一个行动（本项目每张卡都是这样）：不用"先点方片、再点确认"，
            // 卡一选中就把这个行动挂上，确认键直接进入"亮起 / 灰掉"两态。
            if (_currentOptions.Count == 1 && _currentOptions[0].IsAvailable)
            {
                SelectAction(_currentOptions[0].Action);
            }
            else
            {
                _selectedAction = null;
                _panel.SetConfirmState(false);
                _popup?.SetSlot(false, false, null);
            }

            // 开局第一张卡的教学：点开卡后，「调查」按钮也要接着亮起来。
            // 取消选中/换卡时 ActionPanel.Hide() 会收掉光晕，重新选回这张卡会再次出现。
            if (_mp01TutorialPhase == Mp01TutorialPhase.None
                && !_mp01TutorialDone
                && !string.IsNullOrEmpty(_openingTutorialCardId)
                && _openingTutorialCardId == cardId
                && _selectedAction == ActionKind.Investigate)
            {
                _panel.ShowTutorialGlow(ActionKind.Investigate, ResolveTutorGlow());
            }
        }

        /// <summary>
        /// 选定一个行动（只是选中，不执行）：算当前这组选择有没有配方，
        /// 确认键亮/灰，需要附加卡就把卡槽亮出来。
        /// </summary>
        private void SelectAction(ActionKind action)
        {
            _selectedAction = action;
            _context.Clear();
            RestoreSlotCards();
            _panel.SetActionSelected(action);

            // 选「交谈」只是记下意图；真正抬镜头是在确认之后
            if (action == ActionKind.Talk && !string.IsNullOrEmpty(_primaryId))
            {
                _talkPending = true;
            }
            else
            {
                EndTalk();
            }

            RefreshConfirmState();
        }

        private void ClearSelection(bool keepTalkView = false)
        {
            _primaryId = null;
            _selectedAction = null;
            _context.Clear();
            _currentOptions.Clear();
            RestoreSlotCards();
            Highlight(null);
            if (_panel != null)
            {
                _panel.Hide();
            }

            _popup?.Hide();

            // 交谈触发的对白要在这个视角里播完，播放期间不能把镜头放回去
            if (!keepTalkView && (_dialogue == null || !_dialogue.IsPlaying))
            {
                EndTalk();
            }
        }

        private void OnActionSelected(ActionKind action)
        {
            // 点图标：还没选中就选中它；已经选中了，这一下就是确认
            // （没有对应配方时确认键是灰的、按钮本身就点不动）
            if (_selectedAction != action)
            {
                SelectAction(action);
                return;
            }

            OnConfirm();
        }

        /// <summary>
        /// 重新算"现在这一组选择行不行"：确认键亮/灰、卡槽要不要露、槽里是哪张卡。
        /// </summary>
        private void RefreshConfirmState()
        {
            if (!_selectedAction.HasValue || string.IsNullOrEmpty(_primaryId))
            {
                _panel.SetConfirmState(false);
                _popup?.SetSlot(false, false, null);
                return;
            }

            ActionKind action = _selectedAction.Value;
            ActionOption? found = FindOption(action);
            // 可选证据也要有入口。空槽是否能直接确认仍由 HasRecipeFor 判定。
            bool wantsContext = found?.SupportsContext == true;

            // 有对应配方 = 亮起；没有 = 第二态（灰）
            bool ready = _session.HasRecipeFor(_primaryId, action, _context);
            _panel.SetConfirmState(ready);

            if (_popup == null)
            {
                return;
            }

            bool filled = _context.Count > 0;
            string cardName = filled ? DisplayNameOf(_context[_context.Count - 1]) : null;

            // 这个行动确实要附加卡，才亮卡槽；已经填上了也让槽留着（点它能退回来）
            _popup.SetSlot(wantsContext || filled, filled, cardName);
        }

        private string DisplayNameOf(string cardId)
        {
            CardState card = _session.GetCard(cardId);
            return card != null ? card.Definition.DisplayName : cardId;
        }

        // ── 卡槽 ────────────────────────────────────────────────────────

        /// <summary>
        /// <see cref="CardInteract"/> 松手时问这里：这一下是普通落地，还是被卡槽收走。
        /// 拖到槽上但配不上 → Reject（牌退回原位，确认键保持灰）。
        /// </summary>
        private DropDisposition HandleCardDrop(string cardId, Vector2 screenPoint)
        {
            if (_popup == null || !_selectedAction.HasValue || string.IsNullOrEmpty(_primaryId))
            {
                return DropDisposition.Place;
            }

            if (!_popup.SlotContainsScreenPoint(screenPoint))
            {
                return DropDisposition.Place;
            }

            if (!CanPlaceInSlot(cardId))
            {
                return DropDisposition.Reject;
            }

            // 配得上：放进卡槽（缩小、斜放在槽上面，不隐藏；位置记下来，退槽时原样放回）
            _context.Add(cardId);
            HideSlotCard(cardId);
            _popup.SetSlotHover(false, false);
            RefreshConfirmState();
            return DropDisposition.Consume;
        }

        /// <summary>
        /// 这张卡现在能不能放进卡槽。
        /// 拖动悬停（红 / 暗）和松手裁决共用这一套规则，保证看到的颜色和实际结果一致。
        /// </summary>
        private bool CanPlaceInSlot(string cardId)
        {
            if (_popup == null || !_selectedAction.HasValue || string.IsNullOrEmpty(_primaryId)
                || string.IsNullOrEmpty(cardId))
            {
                return false;
            }

            ActionOption? found = FindOption(_selectedAction.Value);
            int slots = found.HasValue ? found.Value.ContextSlotCount : 0;

            if (cardId == _primaryId
                || slots <= 0
                || _context.Count >= slots
                || _context.Contains(cardId))
            {
                return false;
            }

            var attempt = new List<string>(_context) { cardId };
            return _session.HasRecipeFor(_primaryId, _selectedAction.Value, attempt);
        }

        /// <summary>把拖进卡槽的卡缩小、斜着摆到卡槽上面（不隐藏，退槽时原样放回）。</summary>
        private void HideSlotCard(string cardId)
        {
            if (!_views.TryGetValue(cardId, out CardView view) || view == null)
            {
                return;
            }

            var interact = view.GetComponent<CardInteract>();
            _slotCards[cardId] = new SlotCardState
            {
                Position = interact != null ? interact.GrabOrigin : view.transform.position,
                Rotation = view.transform.rotation,
                Scale = view.transform.localScale,
            };
            ApplySlotCardPose(cardId, view);
        }

        /// <summary>把槽里的卡按卡槽位姿缩小、斜放在槽上方，并停掉它的交互和物理。</summary>
        private void ApplySlotCardPose(string cardId, CardView view)
        {
            if (_popup == null
                || !_popup.TryGetSlotPose(out Vector3 slotPosition, out Quaternion slotRotation, out Vector2 slotSize))
            {
                return;
            }

            TableConfig config = ResolveTableConfig();
            float lift = config != null ? config.SlotCardLift : 0.006f;
            float tiltYaw = config != null ? config.SlotCardTiltYaw : 16f;
            float fitRatio = config != null ? config.SlotCardFit : 0.624f;

            view.gameObject.SetActive(true);
            view.transform.position = slotPosition + Vector3.up * lift;
            view.transform.rotation = slotRotation * Quaternion.Euler(0f, tiltYaw, 0f);

            CardState state = _session != null ? _session.GetCard(cardId) : null;
            if (state != null && !state.IsFaceUp)
            {
                view.transform.rotation *= Quaternion.Euler(180f, 0f, 0f);
            }

            BoxCollider box = view.GetComponent<BoxCollider>();
            if (box != null)
            {
                float fit = Mathf.Min(
                    slotSize.x * fitRatio / Mathf.Max(0.001f, box.size.x),
                    slotSize.y * fitRatio / Mathf.Max(0.001f, box.size.z));
                view.transform.localScale = Vector3.one * fit;
            }

            CardInteract interact = view.GetComponent<CardInteract>();
            if (interact != null)
            {
                interact.enabled = false;
            }

            Rigidbody body = view.GetComponent<Rigidbody>();
            if (body != null)
            {
                // 先清零速度再切 kinematic，避免在 kinematic 刚体上赋值速度产生告警
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
                body.isKinematic = true;
                body.useGravity = false;
            }

            Collider col = view.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;
            }
        }

        /// <summary>把一张槽里的卡恢复成放进槽之前的样子（位置、朝向、缩放、交互与物理）。</summary>
        private void RestoreSlotCard(string cardId, SlotCardState saved)
        {
            if (!_views.TryGetValue(cardId, out CardView view) || view == null)
            {
                return;
            }

            view.gameObject.SetActive(true);
            view.transform.SetPositionAndRotation(saved.Position, saved.Rotation);
            view.transform.localScale = saved.Scale;

            CardInteract interact = view.GetComponent<CardInteract>();
            if (interact != null)
            {
                interact.enabled = _cardsInteractable && IsCardAllowedByTutorial(cardId);
            }

            Rigidbody body = view.GetComponent<Rigidbody>();
            if (body != null)
            {
                body.isKinematic = false;
                body.useGravity = true;
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }

            Collider col = view.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = true;
            }
        }

        /// <summary>把卡槽里的卡原样放回桌上。</summary>
        private void RestoreSlotCards()
        {
            if (_slotCards.Count == 0)
            {
                return;
            }

            foreach (KeyValuePair<string, SlotCardState> pair in _slotCards)
            {
                RestoreSlotCard(pair.Key, pair.Value);
            }

            _slotCards.Clear();
            Physics.SyncTransforms();
        }

        /// <summary>点了一下已填的卡槽：退槽，确认键重新按配方算。</summary>
        private void OnSlotRemoveRequested()
        {
            if (_context.Count == 0)
            {
                return;
            }

            int last = _context.Count - 1;
            string cardId = _context[last];
            _context.RemoveAt(last);

            if (_slotCards.TryGetValue(cardId, out SlotCardState saved))
            {
                _slotCards.Remove(cardId);
                RestoreSlotCard(cardId, saved);
                Physics.SyncTransforms();
            }

            RefreshConfirmState();
        }

        private void LateUpdate()
        {
            if (_slotCards.Count == 0)
            {
                return;
            }

            foreach (KeyValuePair<string, SlotCardState> pair in _slotCards)
            {
                if (_views.TryGetValue(pair.Key, out CardView view) && view != null)
                {
                    ApplySlotCardPose(pair.Key, view);
                }
            }
        }

        private sealed class SlotCardState
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Scale;
        }

        private ActionOption? FindOption(ActionKind action)
        {
            foreach (ActionOption option in _currentOptions)
            {
                if (option.Action == action)
                {
                    return option;
                }
            }

            return null;
        }

        private void OnConfirm()
        {
            if (!_selectedAction.HasValue || string.IsNullOrEmpty(_primaryId))
            {
                return;
            }

            string primary = _primaryId;
            bool talking = _selectedAction.Value == ActionKind.Talk && _talkPending;

            // 这次行动产出的新卡从主卡身上发出来；Perform 内部的 ActionResolved 会清掉它，
            // 之后阶段节点发的牌就算"没有来源"。
            // 主卡位置现在就记下来：主卡可能在行动里被消耗，那来源格也该能继续发牌。
            _pendingActionSourceId = primary;
            _pendingActionSourcePosition = _views.TryGetValue(primary, out CardView primaryView) && primaryView != null
                ? primaryView.transform.position
                : Vector3.zero;

            ActionResult result;
            _actionInProgress = true;
            try
            {
                result = _session.Perform(primary, _selectedAction.Value, _context);
            }
            finally
            {
                _pendingActionSourceId = null;
                _pendingActionSourcePosition = Vector3.zero;
            }
            if (result.Success)
            {
                // 教学要求的最后一次点击：I01 的「调查」确认成功，教学结束。
                if (_mp01TutorialPhase == Mp01TutorialPhase.WaitInvestigate
                    && primary == "I01"
                    && _selectedAction == ActionKind.Investigate)
                {
                    FinishMp01Tutorial();
                }

                // 开局卡的教学在它自己的调查确认成功后结束，后续接着由 MP01 教学接管。
                if (!string.IsNullOrEmpty(_openingTutorialCardId) && primary == _openingTutorialCardId)
                {
                    _openingTutorialCardId = null;
                }

                // 被消耗的卡要从桌上消失（I00/I01/I02 这些文件夹）
                foreach (string consumedId in result.ConsumedCardIds)
                {
                    RemoveView(consumedId);
                }

                _panel.Hide();

                // [CHECKED] 不在这里盖：要等这次行动的视觉小说播完、或新卡刚出现时才判。
                // 判定条件是「当前阶段、以这张卡为主卡牌的配方全部做过」，见 CheckedStampRule。

                // 确认成功、而且是交谈 → 这时才抬镜头、摆对面立绘
                if (talking)
                {
                    EnterTalk(primary);
                }

                ClearSelection(keepTalkView: _talkPending);

                // 办案人与桌面立绘保持一致：行动完成后不丢办案人，
                // 否则玩家每次合成都得重新点一次办案人，且立绘还留在桌上。
                // 需要换人时由玩家点另一张办案人卡，点空桌时两者一起清除。

                // 配方的即时对白（VN04/VN05 这种）随 ActionResult 返回，由这里播
                if (result.ShowDialogueIds.Count > 0)
                {
                    QueueDialogues(result.ShowDialogueIds);
                }
                else if (talking)
                {
                    // 没有对白的交谈：停一下就把镜头放回来
                    StartCoroutine(EndTalkSoon());
                }

                // 没有对白要播（或没有对白控件）时，这里就是"该盖就盖"的时刻；
                // 有对白的话等 PlayNextDialogue 播完统一刷新。
                if (!IsDialogueBusy)
                {
                    RefreshCheckedStamps();
                }
            }
            else
            {
                _panel.ShowMessage(result.Message);
            }

            // 到这里本次行动的结算和它对白都已经入队/开始，流程推进解除拦截，
            // 下一帧由 RefreshPlayerState 在玩家恢复到 Normal 时继续。
            _actionInProgress = false;
        }

        /// <summary>确认交谈后进入：抬镜头 + 对面立绘，普通立绘层收起来。</summary>
        private void EnterTalk(string cardId)
        {
            _talkPending = true;

            if (_portraits != null)
            {
                _portraits.HideAll();
                _portraits.gameObject.SetActive(false);
            }

            _talkView?.Enter(PortraitKeyOf(cardId), artCatalog);
        }

        private System.Collections.IEnumerator EndTalkSoon()
        {
            yield return new WaitForSeconds(1.2f);
            EndTalk();
        }

        private void OnCancel()
        {
            // 教学调查步骤只有"调查"这一个带光晕的出口；此时取消会把操作栏和光晕一起收掉，
            // 而所有卡牌仍处于教学锁中，玩家会卡死。直接忽略这次取消。
            if (_mp01TutorialPhase == Mp01TutorialPhase.WaitInvestigate)
            {
                return;
            }

            ClearSelection();
        }

        // ────────────────────────────────────────────────────────────────
        // [CHECKED] 印章：这个阶段的配方全部做过才盖
        // ────────────────────────────────────────────────────────────────

        /// <summary>全桌重算：当前阶段里"以该卡为主卡牌的配方都做过"的卡盖章，其余收起来。</summary>
        private void RefreshCheckedStamps()
        {
            foreach (KeyValuePair<string, CardView> pair in _views)
            {
                ApplyCheckedStamp(pair.Key, pair.Value);
            }
        }

        /// <summary>单张卡重算。卡刚出现时也会先判一次。</summary>
        private void ApplyCheckedStamp(string cardId, CardView view)
        {
            if (view == null)
            {
                return;
            }

            bool on = CheckedStampRule.IsFullyChecked(
                _session.Bundle.Recipes, cardId, _session.CurrentCaseStage);
            view.SetChecked(on);
        }

        /// <summary>换阶段：上一阶段的章全部失效，按新阶段重算。</summary>
        private void OnCaseStageChanged(CaseStage stage)
        {
            if (stage != CaseStage.Stage1)
            {
                _openingTutorialCardId = null;
            }

            RefreshCheckedStamps();
        }

        /// <summary>旧底部条时代的槽位行，现在统一走卡牌旁边的卡槽。</summary>
        private void OnSlotClicked(int index)
        {
            OnSlotRemoveRequested();
        }

        // ────────────────────────────────────────────────────────────────
        // 卡牌物体
        // ────────────────────────────────────────────────────────────────

        private void OnCardArrived(CardState card)
        {
            // 这批新卡从哪张卡身上发出来：行动产出的牌记行动主卡；
            // 阶段节点发的牌（ActionResolved 之后）算没有来源，从桌面中心开始。
            // 来源卡可能在这回行动里被消耗：位置先记着，批次和落点等真正发牌时再定。
            string sourceId = _pendingActionSourceId;
            Vector3 sourcePosition = _pendingActionSourcePosition;

            if (!string.IsNullOrEmpty(sourceId) && sourcePosition == Vector3.zero)
            {
                // 位置没记到，退回"没有来源"。
                sourceId = null;
            }

            // 新卡都从屏幕左上角的"牌堆"飞进来，落点是路线规划出来的格子。
            Vector3 spawn = DealSpawnPoint();

            Vector3 target = DealSlot(_dealIndex);
            _dealIndex++;

            CardView view = SpawnAt(card, spawn);

            // 从屏幕外左上角的“牌堆”出发，可能先出现在别的牌上方：先锁住物理、收起碰撞，
            // 等飞到落点再恢复，免得一出现就把桌上的牌顶飞。
            FreezeForDeal(view);

            // 新牌先藏起来：只在真正开始发牌（飞出去的那一刻）才显形，
            // 免得视觉小说播完之前牌堆位置就摆着一排牌。
            if (view != null)
            {
                view.gameObject.SetActive(false);
                _hiddenUntilDeal.Add(view.CardId);
            }

            // 只有带线索的新卡才提示"笔记本里有新东西"；开局那批发牌不算
            if (_gameStarted && !string.IsNullOrEmpty(card.Definition.ClueId))
            {
                SetPropAlert(TableProp.PropKind.Notebook, true);
            }

            _gameStarted = true;
            if (view == null)
            {
                return;
            }

            _dealQueue.Enqueue(new DealRequest
            {
                View = view,
                Target = target,
                SourceId = sourceId,
                SourcePosition = sourcePosition,
            });

            if (!_dealing && !_sceneTransitionInProgress)
            {
                StartCoroutine(DealLoop());
            }
        }

        /// <summary>发牌期间锁住这张牌的物理：它可能正叠在来源卡身上。</summary>
        private void FreezeForDeal(CardView view)
        {
            if (view == null)
            {
                return;
            }

            var body = view.GetComponent<Rigidbody>();
            if (body != null)
            {
                body.isKinematic = true;
                body.useGravity = false;
            }

            var collider = view.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;
            }
        }

        private void OnCardsCleared()
        {
            _dealQueue.Clear();
            _hiddenUntilDeal.Clear();
            _dealing = false;
            StopAllCoroutines();

            CloseDealBatch();
            _dealPath?.ClearClaims();
            _dealBatchSourceId = null;
            _dealBatchIndex = 0;

            foreach (CardView view in _views.Values)
            {
                if (view != null)
                {
                    Destroy(view.gameObject);
                }
            }

            _views.Clear();
            _dealIndex = 0;
            ClearSelection();
        }

        /// <summary>
        /// 只移除了部分卡（RemoveNonPersonCards）：只销毁这些卡的视图，人物卡视图必须保留。
        /// 同时清掉发牌队列 / 教学高亮 / 卡槽 / 选中状态里对它们的引用。
        /// 不能走 OnCardsCleared：那会把人物卡视图一起销毁。
        /// </summary>
        private void OnCardsRemoved(IReadOnlyList<string> cardIds)
        {
            if (cardIds == null || cardIds.Count == 0)
            {
                return;
            }

            var removed = new HashSet<string>(StringComparer.Ordinal);
            foreach (string cardId in cardIds)
            {
                if (!string.IsNullOrEmpty(cardId))
                {
                    removed.Add(cardId);
                }
            }

            if (removed.Count == 0)
            {
                return;
            }

            _hiddenUntilDeal.RemoveWhere(removed.Contains);

            // 1. 还没发出去的：从队列里剔掉。正在飞的那张由 DealLoop / FlyTo 的 view == null 兜底。
            if (_dealQueue.Count > 0)
            {
                var keep = new List<DealRequest>(_dealQueue.Count);
                while (_dealQueue.Count > 0)
                {
                    DealRequest request = _dealQueue.Dequeue();
                    if (request.View != null && !removed.Contains(request.View.CardId))
                    {
                        keep.Add(request);
                    }
                }

                foreach (DealRequest request in keep)
                {
                    _dealQueue.Enqueue(request);
                }
            }

            // 2. 选中的附加卡、卡槽里的卡
            bool primaryRemoved = !string.IsNullOrEmpty(_primaryId) && removed.Contains(_primaryId);
            _context.RemoveAll(cardId => removed.Contains(cardId));
            foreach (string cardId in removed)
            {
                _slotCards.Remove(cardId);
            }

            // 4. 只销毁被移除卡的视图（人物卡不在此列）
            foreach (string cardId in removed)
            {
                RemoveView(cardId);
            }

            // 5. 选择状态：主卡没了就完整清一次；否则保留选择，重算确认键 / 卡槽
            if (primaryRemoved)
            {
                ClearSelection();
            }
            else
            {
                RefreshConfirmState();
            }

            // 6. 按最新会话状态刷新剩下的视图（人物卡保留、被收起的隐藏）
            RefreshCardVisibility();
        }

        private void EnsureView(CardState card, int index, int total)
        {
            // 开局手牌 / 跳进度落地：在桌面区域内排成网格，不飞
            int columns = Mathf.Clamp(total, 1, 5);
            int rows = Mathf.CeilToInt(total / (float)columns);
            float spacingX = Mathf.Min(0.5f, (playAreaSize.x - 0.2f) / columns);
            float spacingZ = Mathf.Min(0.55f, (playAreaSize.y - 0.2f) / rows);
            int column = index % columns;
            int row = index / columns;
            float x = playAreaCenter.x + (column - (columns - 1) * 0.5f) * spacingX;
            float z = playAreaCenter.y + (row - (rows - 1) * 0.5f) * spacingZ;
            SpawnAt(card, new Vector3(x, restHeight, z));
        }

        private static Quaternion CardYawRotation(CardState card)
        {
            if (card == null || card.Definition == null
                || card.Definition.Category != CoolingGame.Core.CardCategory.Location)
            {
                return Quaternion.identity;
            }

            // 长方形的地点票：正面朝上时向左斜，翻到背面后要向右斜
            return Quaternion.Euler(0f, card.IsFaceUp ? 20f : -20f, 0f);
        }

        private static Quaternion FullCardRotation(CardState card)
        {
            Quaternion yaw = CardYawRotation(card);
            return card != null && card.IsFaceUp
                ? yaw
                : yaw * Quaternion.Euler(180f, 0f, 0f);
        }

        private CardView SpawnAt(CardState card, Vector3 position)
        {
            if (card == null)
            {
                return null;
            }

            if (_views.TryGetValue(card.Id, out CardView existing) && existing != null)
            {
                return existing;
            }

            CardView view = CardFactory.Create(
                card.Definition, artCatalog, visualProfile,
                cardRoot != null ? cardRoot : transform,
                position, CardYawRotation(card), card.IsFaceUp,
                uiFont, _session != null ? _session.CurrentSceneId : null);

            _views[card.Id] = view;

            // 落章动画参数由场景里的 TableConfig 统一给（Tools/策划/游戏设置 里可调）
            TableConfig config = ResolveTableConfig();
            if (config != null)
            {
                view.ConfigureStamp(config.Stamp);
            }

            // 刚出现：这张卡在当前阶段的配方如果早就全做过了（例如被重新发出来），
            // 一落地就带 [CHECKED] 章。
            ApplyCheckedStamp(card.Id, view);

            var interact = view.GetComponent<CardInteract>();
            if (interact != null)
            {
                interact.ApplyConfig(hoverHeight, followSpeed, liftClearance, flipDuration);

                // 松手时问一下：这一下是不是拖到卡槽上了（收不收由 HandleCardDrop 定）
                string droppedId = card.Id;
                interact.DropFilter = screenPoint => HandleCardDrop(droppedId, screenPoint);

                // 新生成的卡也要立刻跟 TableConfig 的统一缩放对齐；
                // 地点牌在统一缩放基础上再乘地点牌倍率。
                float baseScale = config != null ? config.CardScale : 1f;
                if (config != null && card.Definition.Category == CoolingGame.Core.CardCategory.Location)
                {
                    baseScale *= config.LocationCardScale;
                }

                interact.ApplyScale(baseScale, config != null ? config.SelectedScale : 1.08f);
            }

            return view;
        }

        /// <summary>场景里的 TableConfig，找不到就返回 null（按 1 倍缩放处理）。</summary>
        private TableConfig ResolveTableConfig()
        {
            if (_tableConfig == null)
            {
                _tableConfig = FindAnyObjectByType<TableConfig>(FindObjectsInactive.Include);
            }

            return _tableConfig;
        }

        private Vector3 DeckPoint()
        {
            return new Vector3(deckPosition.x, restHeight + 0.004f, deckPosition.y);
        }

        /// <summary>
        /// 发牌起点：屏幕左上角在桌面高度上的落点，看上去就像从屏幕外的一副牌堆里发出来。
        /// 位置优先读 TableConfig 的 dealPileViewport（方便 Play 中调），没有 Config 时用本组件的值。
        /// 所有新卡都从这里出发，再飞到规划好的格子。
        /// </summary>
        private Vector3 DealSpawnPoint()
        {
            Camera camera = Camera.main;
            if (camera != null)
            {
                TableConfig config = ResolveTableConfig();
                Vector2 viewport = config != null ? config.DealPileViewport : dealSpawnViewport;
                Ray ray = camera.ViewportPointToRay(new Vector3(viewport.x, viewport.y, 0f));
                var plane = new Plane(Vector3.up, new Vector3(0f, restHeight, 0f));
                if (plane.Raycast(ray, out float distance) && distance > 0f)
                {
                    Vector3 point = ray.GetPoint(distance);
                    return new Vector3(point.x, restHeight + 0.02f, point.z);
                }
            }

            return DeckPoint();
        }

        /// <summary>
        /// 发牌位：都落在区域中心附近，每张错开一点叠成一摞。
        /// Y 留出高度，恢复物理后自然落到桌面（不是瞬间贴桌）。
        /// </summary>
        private Vector3 DealSlot(int index)
        {
            int stack = index % 8;

            // 错开量要大于卡厚的一截，否则物理落定后会被推正、看不出叠边
            float gapX = (stack % 4) * 0.035f;
            float gapZ = (stack / 4) * 0.028f;

            return new Vector3(
                playAreaCenter.x + dealStart.x + gapX,
                restHeight + 0.05f + stack * 0.004f,
                playAreaCenter.y + dealStart.y + gapZ);
        }

        // ── 发牌手感：优先读 TableConfig「发牌牌堆（调试）」，没有 Config 时用组件自己的值 ──

        /// <summary>单张牌的飞行时长。</summary>
        private float FlyDuration
        {
            get
            {
                TableConfig config = ResolveTableConfig();
                return config != null ? config.DealFlyDuration : dealFlyDuration;
            }
        }

        /// <summary>两张牌之间的间隔。</summary>
        private float DealIntervalSeconds
        {
            get
            {
                TableConfig config = ResolveTableConfig();
                return config != null ? config.DealInterval : dealInterval;
            }
        }

        /// <summary>飞行进度曲线（可能为空，为空时用 SmoothStep）。</summary>
        private AnimationCurve MotionCurve
        {
            get
            {
                TableConfig config = ResolveTableConfig();
                return config != null ? config.DealMotionCurve : null;
            }
        }

        /// <summary>
        /// 等视觉小说播完（队列里没有排着的剧情段）。
        /// 发牌流程调用：新牌的「发牌」要排在这次行动触发的剧情之后。
        /// </summary>
        private System.Collections.IEnumerator WaitForDialogueIdle()
        {
            while (IsDialogueBusy)
            {
                yield return null;
            }
        }

        /// <summary>
        /// 等桌上的 [CHECKED] 落章动画播完（<paramref name="except"/> 自己除外）。
        /// 发牌流程调用：合成/新牌的发牌要排在这个效果之后。
        /// </summary>
        private System.Collections.IEnumerator WaitForStampEffects(CardView except)
        {
            while (true)
            {
                bool stamping = false;
                foreach (CardView other in _views.Values)
                {
                    if (other != null && other != except && other.isActiveAndEnabled && other.IsStamping)
                    {
                        stamping = true;
                        break;
                    }
                }

                if (!stamping)
                {
                    yield break;
                }

                yield return null;
            }
        }

        private System.Collections.IEnumerator DealLoop()
        {
            _dealing = true;

            // 等一帧再开批：行动结算（消耗来源卡、移除它的视图）和 ActionResolved 收口
            // 都在同一帧里完成，等它们做完才知道来源格空不空。
            // 不然第一批会在来源卡还被当成“在桌上”时就规划好起点，第一张牌跳过来源格；
            // 等第二批再算又变成空，第二张反而落回来源格——顺序就反了。
            yield return null;

            // 演出排在发牌前：行动结算是同步的，Perform 里「产卡 → CardArrived」
            // 发生在行动自己的 VN（result.ShowDialogueIds，OnConfirm 里才入队）
            // 和流程节点对白（DialogueRequested）之前。所以先等剧情队列播空，
            // 否则新牌会在视觉小说播放期间一路飞到桌上。
            yield return WaitForDialogueIdle();

            while (_dealQueue.Count > 0)
            {
                DealRequest request = _dealQueue.Dequeue();
                CardView view = request.View;
                if (view == null || !_views.ContainsKey(view.CardId))
                {
                    continue;
                }

                // 桌上还有卡在播 [CHECKED] 落章动画时，这一张先别发：
                // 「合成/新牌」的发牌排在这个效果之后（等待时视图已冻结在牌堆位置）
                yield return WaitForDialogueIdle();
                yield return WaitForStampEffects(view);

                // 逻辑上此刻不该露面的牌（已收起 / 当前地点自己的地点牌）不发
                CardState state = _session.GetCard(view.CardId);
                if (state == null || !ShouldShowCard(state))
                {
                    _hiddenUntilDeal.Remove(view.CardId);
                    if (view != null && view.gameObject != null)
                    {
                        view.gameObject.SetActive(false);
                    }

                    continue;
                }

                // 到这里才显形：前面等剧情、等落章期间这张牌一直是藏着的
                _hiddenUntilDeal.Remove(view.CardId);
                if (view.gameObject != null && !view.gameObject.activeSelf)
                {
                    view.gameObject.SetActive(true);
                }

                // 严格按逻辑状态定朝向：逻辑背面朝上，视觉就背面朝上；地点票保留斜放角度
                view.transform.rotation = FullCardRotation(state);

                Vector3 target = request.Target;
                bool fromPath = false;

                if (_dealPath != null)
                {
                    // 发牌这一刻才定批次：这时行动已经结算完、被消耗的来源卡也从桌上移走了，
                    // 来源格该不该让出来是确定的。
                    EnsureDealBatch(request.SourceId, request.SourcePosition, IsViewAlive(request.SourceId));

                    if (_dealPath.TryGetTarget(_dealBatchIndex, out Vector3 planned))
                    {
                        target = planned;
                        fromPath = true;
                    }

                    _dealBatchIndex++;
                }

                // 路线落点：压着别的牌就落在它上面，和拖放同一套规则
                if (fromPath)
                {
                    target.y = LandingHeight(target, view);
                }

                yield return FlyTo(view, target, FlyDuration, MotionCurve);
                yield return new WaitForSeconds(DealIntervalSeconds);
            }

            // 桌上没有牌在飞了，路线记的临时占位可以清掉
            _dealPath?.ClearClaims();
            _dealing = false;

            // MP01（R001 产出）发到桌上后，开始第一次办案人教学。
            TryStartMp01Tutorial();
        }

        private System.Collections.IEnumerator FlyTo(
            CardView view, Vector3 target, float duration, AnimationCurve curve)
        {
            var body = view.GetComponent<Rigidbody>();
            if (body != null)
            {
                body.isKinematic = true;
                body.useGravity = false;
            }

            // 飞行途中收起碰撞体：从屏幕角上的牌堆飞进来、又从别的牌上方掠过，
            // 不关的话会一路推着桌上的牌走。落点处再打开。
            var collider = view.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;
            }

            Vector3 from = view.transform.position;
            Quaternion fromRotation = view.transform.rotation;

            float t = 0f;
            while (t < 1f)
            {
                if (view == null)
                {
                    yield break;
                }

                t += Time.deltaTime / Mathf.Max(0.01f, duration);
                float eased = curve != null && curve.length > 0
                    ? Mathf.Clamp01(curve.Evaluate(Mathf.Clamp01(t)))
                    : Mathf.SmoothStep(0f, 1f, t);

                Vector3 position = Vector3.Lerp(from, target, eased);
                position.y += Mathf.Sin(eased * Mathf.PI) * 0.1f;

                // 只动位置，不动朝向：卡片生成时是"背面朝上"就必须一直背面朝上
                view.transform.SetPositionAndRotation(position, fromRotation);

                yield return null;
            }

            if (view == null)
            {
                yield break;
            }

            view.transform.SetPositionAndRotation(target, fromRotation);
            Physics.SyncTransforms();

            if (collider != null)
            {
                collider.enabled = true;
            }

            if (body != null)
            {
                body.isKinematic = false;
                body.useGravity = true;
                body.rotation = fromRotation;
            }
        }

        /// <summary>
        /// 落点处如果压着别的牌，就叠在它上面（和 CardInteract.Drop 同一套规则），
        /// 免得新牌和邻卡插在一起被物理弹飞。没压着就落到桌面默认高度。
        /// </summary>
        private float LandingHeight(Vector3 target, CardView view)
        {
            float height = restHeight;

            Collider[] below = Physics.OverlapBox(
                new Vector3(target.x, 0.08f, target.z),
                new Vector3(0.12f, 0.07f, 0.14f),
                Quaternion.identity,
                ~0,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < below.Length; i++)
            {
                Collider hit = below[i];
                if (hit == null)
                {
                    continue;
                }

                if (view != null && hit.transform.IsChildOf(view.transform))
                {
                    continue;
                }

                if (hit.GetComponentInParent<CardInteract>() == null)
                {
                    continue;
                }

                height = Mathf.Max(height, hit.bounds.max.y + 0.002f);
            }

            return height;
        }

        /// <summary>
        /// 把卡翻过来：先抬离桌面（翻到 90° 时卡边不会插进桌子），转 180°，再落回去。
        /// CardView 会在 90° 这一刻自动换成正/反面。
        /// </summary>
        private System.Collections.IEnumerator FlipCardVisual(CardView view)
        {
            var body = view.GetComponent<Rigidbody>();
            if (body != null)
            {
                body.isKinematic = true;
                body.useGravity = false;
            }

            // 翻转动画期间关掉碰撞：卡抬起/落下会扫过旁边那张牌的位置，
            // kinematic 刚体扫过去会把那张牌顶飞（表现为"另一张卡消失"）。
            var cardCollider = view.GetComponent<Collider>();
            if (cardCollider != null)
            {
                cardCollider.enabled = false;
            }

            Vector3 start = view.transform.position;
            // 抬得高一点：翻到 90° 时卡边不会插进桌子，也不会扫到旁边压着的牌
            Vector3 lifted = start + Vector3.up * 0.12f;
            Quaternion fromRotation = view.transform.rotation;

            // 翻面后的目标朝向按翻面后的逻辑状态定：地点票背面朝上时要反向斜放
            CardState flipState = _session != null ? _session.GetCard(view.CardId) : null;
            Quaternion toRotation = flipState != null
                ? FullCardRotation(flipState)
                : fromRotation * Quaternion.Euler(180f, 0f, 0f);

            const float liftTime = 0.08f;
            const float flipTime = 0.22f;
            const float dropTime = 0.08f;

            float t = 0f;
            while (t < 1f)
            {
                if (view == null) yield break;
                t += Time.deltaTime / liftTime;
                view.transform.position = Vector3.Lerp(start, lifted, Mathf.SmoothStep(0f, 1f, t));
                yield return null;
            }

            t = 0f;
            while (t < 1f)
            {
                if (view == null) yield break;
                t += Time.deltaTime / flipTime;
                view.transform.rotation = Quaternion.Slerp(
                    fromRotation, toRotation, Mathf.SmoothStep(0f, 1f, t));
                yield return null;
            }

            t = 0f;
            while (t < 1f)
            {
                if (view == null) yield break;
                t += Time.deltaTime / dropTime;
                view.transform.position = Vector3.Lerp(lifted, start, Mathf.SmoothStep(0f, 1f, t));
                yield return null;
            }

            if (view == null) yield break;

            // 落回时取"所有重叠牌的顶面"作为落点：
            // 只落到原位会和压在上面的牌体积重叠，恢复物理时上面那张会被顶飞（y 跑到几百米外）。
            float groundY = start.y;

            Collider[] overlap = Physics.OverlapBox(
                new Vector3(start.x, 0.08f, start.z),
                new Vector3(0.12f, 0.07f, 0.14f),
                Quaternion.identity,
                ~0,
                QueryTriggerInteraction.Ignore);

            foreach (Collider otherCollider in overlap)
            {
                if (otherCollider == null)
                {
                    continue;
                }

                var other = otherCollider.GetComponentInParent<CardView>();
                if (other == null || other == view)
                {
                    continue;
                }

                groundY = Mathf.Max(groundY, otherCollider.bounds.max.y + 0.004f);
            }

            view.transform.SetPositionAndRotation(new Vector3(start.x, groundY, start.z), toRotation);
            Physics.SyncTransforms();

            if (cardCollider != null)
            {
                cardCollider.enabled = true;
            }

            if (body != null)
            {
                body.isKinematic = false;
                body.useGravity = true;
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        private void RemoveView(string cardId)
        {
            if (_views.TryGetValue(cardId, out CardView view) && view != null)
            {
                // 先隐藏再 Destroy：Destroy 要到帧末才生效，编辑器失焦时帧可能不推进
                view.gameObject.SetActive(false);
                Destroy(view.gameObject);
            }

            _views.Remove(cardId);
        }

        /// <summary>被点中的卡：抬高并关掉碰撞体，和"没选中的卡"分开。</summary>
        private void Highlight(string cardId)
        {
            foreach (KeyValuePair<string, CardView> pair in _views)
            {
                CardView view = pair.Value;
                if (view == null)
                {
                    continue;
                }

                bool on = pair.Key == cardId;

                var interact = view.GetComponent<CardInteract>();
                if (interact != null)
                {
                    // 缩放和抬高的既有逻辑都在 CardInteract 里，这里不要直接改 localScale，
                    // 否则会把 TableConfig 的统一缩放覆盖掉
                    interact.SetSelected(on);
                }
                else
                {
                    // 手摆的、没有 CardInteract 的卡：至少让缩放跟着配置走
                    TableConfig config = ResolveTableConfig();
                    view.transform.localScale = Vector3.one
                        * (config != null ? config.ScaleFor(on) : (on ? 1.08f : 1f));
                }
            }
        }

        // ────────────────────────────────────────────────────────────────
        // 事件转发（剧情/报纸/场景先做占位，后面接 UI）
        // ────────────────────────────────────────────────────────────────

        private void OnDialogueRequested(string dialogueId)
        {
            QueueDialogues(new[] { dialogueId });
        }

        private SimpleCgOverlay _cgOverlay;
        private bool _q03CgPending;
        private bool _q03CgShown;

        private bool IsCgBusy => _q03CgPending || (_cgOverlay != null && _cgOverlay.IsPlaying);

        /// <summary>
        /// Q03 填完后先播单帧 CG，再让流程排队中的 VN01/VN27 继续。
        /// 直接在 QuestionPageCompleted 事件内启动，确保它早于同一个流程里的 DialogueRequested。
        /// </summary>
        private void OnQuestionPageCompleted(string pageId, bool isCorrect)
        {
            if (_q03CgShown || !isCorrect || pageId != "Q03")
            {
                return;
            }

            _q03CgShown = true;
            _q03CgPending = true;
            StartCoroutine(PlayQ03CgRoutine());
        }

        private System.Collections.IEnumerator PlayQ03CgRoutine()
        {
            // 完成 Q03 时玩家还在笔记本里；收起它并隐藏行动面板，让 CG 独占画面。
            _panel?.Hide();
            if (_notebook != null && _notebook.IsOpen)
            {
                _notebook.Close();
            }

            // 等一帧，避免把完成 Q03 的那次点击/松键带进 CG 的判断。
            yield return null;

            _q03CgPending = false;
            _cgOverlay = SimpleCgOverlay.Show("UI/CG/Q03_SuspectProfile");
            if (_cgOverlay == null)
            {
                OnQ03CgFinished();
                yield break;
            }

            _cgOverlay.Finished += OnQ03CgFinished;
        }

        private void OnQ03CgFinished()
        {
            if (_cgOverlay != null)
            {
                _cgOverlay.Finished -= OnQ03CgFinished;
                _cgOverlay = null;
            }

            if (_dialogueQueue.Count > 0)
            {
                PlayNextDialogue();
                return;
            }

            ReleaseDeferredCardGrants();
            SetCardsInteractable(true);
            RefreshCheckedStamps();
        }

        private readonly Queue<string> _dialogueQueue = new Queue<string>();

        /// <summary>有视觉小说在播，或还有剧情段排队没播完。</summary>
        private bool IsDialogueBusy =>
            _dialogue != null && (_dialogue.IsPlaying || _dialogueQueue.Count > 0);

        /// <summary>
        /// 释放流程节点延迟到开场对白之后的发牌。正常流程由对白队列清空时自动调用；
        /// 测试面板的自定义回放（不走本类队列）在补播结束后也要调用它。
        /// </summary>
        public bool ReleaseDeferredCardGrants()
        {
            if (_session == null || !_session.HasPendingCardGrants)
            {
                return false;
            }

            return _session.ReleaseDeferredCardGrants();
        }

        /// <summary>把要播的剧情段排进队列，一段放完自动接下一段。</summary>
        private void QueueDialogues(IEnumerable<string> dialogueIds)
        {
            foreach (string id in dialogueIds)
            {
                if (!string.IsNullOrEmpty(id))
                {
                    _dialogueQueue.Enqueue(id);
                }
            }

            if (_dialogue != null && !_dialogue.IsPlaying && !IsCgBusy && !_sceneTransitionInProgress)
            {
                PlayNextDialogue();
            }
        }

        private void PlayNextDialogue()
        {
            if (_dialogue == null || IsCgBusy)
            {
                return;
            }

            while (_dialogueQueue.Count > 0)
            {
                string id = _dialogueQueue.Dequeue();
                DialogueScript script = _session.Bundle.FindDialogue(id);
                if (script == null)
                {
                    Debug.LogWarning("[剧情] 找不到剧情段：" + id);
                    continue;
                }

                _panel?.Hide();
                ClearSelection(keepTalkView: true);
                SetCardsInteractable(false);
                _dialogue.Play(script);
                return;
            }

            // 队列空了：先补发流程节点延迟到「开场对白播完」的牌（如 ST2 的四张），
            // 再恢复桌面可操作；发牌动画会由 DealLoop 在下一帧自行开始。
            ReleaseDeferredCardGrants();
            SetCardsInteractable(true);

            // 这次的视觉小说播完了 → 该盖的 [CHECKED] 现在盖
            RefreshCheckedStamps();

            // 交谈触发的对白播完，才把镜头放回俯视
            if (_talkPending)
            {
                EndTalk();
            }

            // 结局对白（VN26）播完：进入黑屏滚动字幕；字幕播完才放出右下角退出按钮
            if (_session.IsEnded && !_endingCreditsStarted)
            {
                BeginEndingCredits();
            }
        }

        /// <summary>
        /// 结局字幕两侧装饰素材：优先用场景里挂的数组，没挂就回退到 ArtCatalog 资产里配的，
        /// 这样即使场景没重新加载也能拿到素材。
        /// </summary>
        private Texture2D[] ResolveCreditsDecorTextures()
        {
            if (creditsDecorTextures != null && creditsDecorTextures.Length > 0)
            {
                return creditsDecorTextures;
            }

            return artCatalog != null ? artCatalog.CreditsDecorTextures : null;
        }

        /// <summary>结局对白播完后：黑屏滚动字幕，期间隐藏退出按钮。</summary>
        private void BeginEndingCredits()
        {
            _endingCreditsStarted = true;
            _panel?.Hide();
            ClearSelection();

            _endingGameControls = FindAnyObjectByType<GameControls>(FindObjectsInactive.Include);
            if (_endingGameControls != null)
            {
                _endingGameControls.SetVisible(false);
            }

            TableConfig config = ResolveTableConfig();
            float scrollSpeed = config != null ? config.EndingCreditsScrollSpeed : 78f;
            float filmStrength = config != null ? config.EndingCreditsFilmStrength : 1f;
            Sprite creditsBackground = _dialogue != null ? _dialogue.ChapterBackground : null;
            _endingCredits = EndingCreditsOverlay.Show(
                uiFont, scrollSpeed, filmStrength, creditsIcon, creditsBackground, ResolveCreditsDecorTextures());
            if (_endingCredits != null)
            {
                _endingCredits.Finished += OnEndingCreditsFinished;
            }
            else
            {
                OnEndingCreditsFinished();
            }
        }

        /// <summary>滚动字幕播完：放出右下角退出按钮（黑屏保留，桌面输入继续被挡住）。</summary>
        private void OnEndingCreditsFinished()
        {
            if (_endingCredits != null)
            {
                _endingCredits.Finished -= OnEndingCreditsFinished;
            }

            if (_endingGameControls == null)
            {
                _endingGameControls = FindAnyObjectByType<GameControls>(FindObjectsInactive.Include);
            }

            if (_endingGameControls != null)
            {
                _endingGameControls.SetVisible(true);
            }
        }

        /// <summary>
        /// 测试面板（G+M）用：直接预览结局滚动字幕，不改流程、不播对白。
        /// 字幕期间同样锁住桌面；播完自动收起字幕并恢复右下角按钮，方便反复预览。
        /// </summary>
        public void PreviewEndingCredits()
        {
            if (_endingCreditsPreview != null)
            {
                FinishEndingCreditsPreview();
            }

            TableConfig config = ResolveTableConfig();
            float scrollSpeed = config != null ? config.EndingCreditsScrollSpeed : 78f;
            float filmStrength = config != null ? config.EndingCreditsFilmStrength : 1f;
            Sprite creditsBackground = _dialogue != null ? _dialogue.ChapterBackground : null;

            _endingPreviewGameControls = FindAnyObjectByType<GameControls>(FindObjectsInactive.Include);
            _endingPreviewControlsWereVisible = _endingPreviewGameControls != null && _endingPreviewGameControls.IsVisible;
            if (_endingPreviewGameControls != null)
            {
                _endingPreviewGameControls.SetVisible(false);
            }

            _endingCreditsPreview = EndingCreditsOverlay.Show(
                uiFont, scrollSpeed, filmStrength, creditsIcon, creditsBackground, ResolveCreditsDecorTextures());
            if (_endingCreditsPreview != null)
            {
                _endingCreditsPreview.Finished += OnEndingCreditsPreviewFinished;
            }
            else
            {
                FinishEndingCreditsPreview();
            }
        }

        private void OnEndingCreditsPreviewFinished()
        {
            FinishEndingCreditsPreview();
        }

        private void FinishEndingCreditsPreview()
        {
            if (_endingCreditsPreview != null)
            {
                _endingCreditsPreview.Finished -= OnEndingCreditsPreviewFinished;
                Destroy(_endingCreditsPreview.gameObject);
                _endingCreditsPreview = null;
            }

            if (_endingPreviewGameControls != null)
            {
                _endingPreviewGameControls.SetVisible(_endingPreviewControlsWereVisible);
                _endingPreviewGameControls = null;
            }
        }

        /// <summary>结束交谈：镜头落回、普通立绘层重新打开（并清掉残留立绘）。</summary>
        private void EndTalk()
        {
            _talkView?.Exit();
            _talkPending = false;

            if (_portraits != null)
            {
                _portraits.HideAll();
                _portraits.gameObject.SetActive(true);
            }
        }

        private bool _cardsLocked;
        private bool _cardsInteractable = true;

        /// <summary>玩家当前状态（每帧由 RefreshPlayerState 汇总）。</summary>
        public PlayerState State { get; private set; } = PlayerState.Normal;

        /// <summary>流程推进只能发生在玩家完全可操作（Normal）时。</summary>
        private bool CanAdvanceFlow()
        {
            return !_actionInProgress && ResolvePlayerState() == PlayerState.Normal;
        }

        /// <summary>
        /// 按优先级汇总玩家状态：切场景/对白/CG/报纸/笔记本/交谈/发牌/教学，都没占用才是 Normal。
        /// 新加占用表面前景的演出时，只要在这里补一条即可，不需要各处再各自判断能不能操作。
        /// </summary>
        private PlayerState ResolvePlayerState()
        {
            if (_sceneTransitionInProgress)
            {
                return PlayerState.SceneTransition;
            }

            if ((_endingCredits != null && _endingCredits.IsPlaying)
                || (_endingCreditsPreview != null && _endingCreditsPreview.IsPlaying))
            {
                return PlayerState.EndingCredits;
            }

            if (_dialogue != null && (_dialogue.IsPlaying || _dialogueQueue.Count > 0))
            {
                return PlayerState.Dialogue;
            }

            if (IsCgBusy)
            {
                return PlayerState.Cg;
            }

            if (_newspaper != null && _newspaper.IsOpen)
            {
                return PlayerState.Newspaper;
            }

            if (_notebook != null && _notebook.IsOpen)
            {
                return PlayerState.Notebook;
            }

            if (_talkView != null && _talkView.IsActive)
            {
                return PlayerState.TalkView;
            }

            if (_dealing || _dealQueue.Count > 0)
            {
                return PlayerState.Dealing;
            }

            if (Mp01TutorialActive)
            {
                return PlayerState.Tutorial;
            }

            return PlayerState.Normal;
        }

        /// <summary>每帧刷新状态；刚从占用状态回到 Normal 时，立刻检查被拦下的流程推进。</summary>
        private void RefreshPlayerState()
        {
            PlayerState next = ResolvePlayerState();
            if (next != State)
            {
                State = next;
            }

            // 问题页填完、流程其实已经在等推进（例如 Q05 填完等 ST4 发牌），
            // 但玩家还停在笔记本里时直接合上笔记本回到桌面，不用玩家再手动点关闭。
            // 注意用 CloseImmediate：滑出动画要等闭合并触发 Closed 才结束，每帧再调 Close 会把动画重启，
            // 笔记本永远合不上，流程也就永远卡在 Notebook 状态。
            if (State == PlayerState.Notebook
                && _notebook != null
                && _notebook.IsOpen
                && _session != null
                && _session.HasPendingAdvance)
            {
                _notebook.CloseImmediate();
            }

            // 即使状态没有变化（例如一次同步行动刚结束，状态本来就叫 Normal），
            // 只要还有被拦下的流程推进，在 Normal 的每一帧都尝试继续一次。
            if (State == PlayerState.Normal
                && !_actionInProgress
                && _session != null
                && _session.HasPendingAdvance)
            {
                _session.EvaluateFlow();
            }
        }

        /// <summary>桌面上有前景界面时锁住卡牌（只在状态切换时遍历一次）。</summary>
        private void SetCardsLocked(bool locked)
        {
            if (_cardsLocked == locked)
            {
                return;
            }

            _cardsLocked = locked;
            SetCardsInteractable(!locked);
        }

        /// <summary>剧情/界面/教学三把锁合成后的状态；教学期间只有带光晕的目标卡可操作。</summary>
        private void SetCardsInteractable(bool value)
        {
            _cardsInteractable = value;
            RefreshCardsInteractable();
        }

        private void RefreshCardsInteractable()
        {
            foreach (KeyValuePair<string, CardView> pair in _views)
            {
                CardView view = pair.Value;
                if (view == null)
                {
                    continue;
                }

                var interact = view.GetComponent<CardInteract>();
                if (interact != null)
                {
                    interact.enabled = _cardsInteractable && IsCardAllowedByTutorial(pair.Key);
                }
            }
        }

        private void OnNewspaper(string newspaperId)
        {
            Debug.Log("[报纸] " + newspaperId);
            _lastTriggeredNewspaperId = newspaperId;
            SetPropAlert(TableProp.PropKind.Newspaper, true);
        }

        /// <summary>更新桌角物件上的"有新内容"感叹号。</summary>
        private void SetPropAlert(TableProp.PropKind kind, bool on)
        {
            var props = FindObjectsByType<TableProp>(FindObjectsInactive.Include);
            for (int i = 0; i < props.Length; i++)
            {
                if (props[i] != null && props[i].Kind == kind)
                {
                    props[i].SetAlert(on);
                }
            }
        }

        private void OnSceneChanged(string sceneId)
        {
            Debug.Log("[场景] 切换到 " + sceneId);

            // 阶段结束时（切场景）玩家可能还开着笔记本，自动合上
            if (_notebook != null && _notebook.IsOpen)
            {
                _notebook.Close();
            }

            // 换地点时清掉桌面上的选中/卡槽/操作条，避免旧场景的交互残留
            ClearSelection();

            // 没有投影切换动画（例如测试场景没放 SceneProjectionDirector）时直接换环境
            if (_sceneProjection == null)
            {
                ApplySceneMidpoint(sceneId);
                return;
            }

            // 极端情况：上一段切场动画还没播完又切场景。
            // PlaySceneTransition 内部会先停掉上一段协程，这里直接按最新场景重新开始。
            if (_sceneTransitionInProgress)
            {
                _sceneProjection.PlaySceneTransition(
                    sceneId,
                    () => ApplySceneMidpoint(sceneId),
                    () => FinishSceneTransition(sceneId));
                return;
            }

            // 动画期间：锁住桌面操作，延迟发牌与对白（PlayerState.SceneTransition）
            _sceneTransitionInProgress = true;
            _sceneProjection.PlaySceneTransition(
                sceneId,
                () => ApplySceneMidpoint(sceneId),
                () => FinishSceneTransition(sceneId));
        }

        /// <summary>切场景动画中点：旧投影已移去，换上新场景的环境/卡面/可见性。</summary>
        private void ApplySceneMidpoint(string sceneId)
        {
            if (_sceneProjection != null)
            {
                // 有投影动画时，灯光/环境光/背景由动画在整个切场过程里连续插值，
                // 这里只换与灯光无关的内容（桌布贴图/当前地点），避免中点硬切。
                _environment?.ApplySceneContent(sceneId);
            }
            else
            {
                // 没有投影动画的测试场景：直接换环境（桌面贴图、灯光、背景），卡牌位置不动
                _environment?.ApplyById(sceneId);
            }

            // 同一张地点牌在不同场景可能要用不同车票正面（例如回警局的牌）
            RefreshLocationCardFaces();

            // 但"留在警局"的牌要跟着收起/放回
            RefreshCardVisibility();
        }

        /// <summary>切场景动画结束：恢复玩家操作，再开始补发新场景的牌、补播排队的对白。</summary>
        private void FinishSceneTransition(string sceneId)
        {
            if (!_sceneTransitionInProgress)
            {
                return;
            }

            _sceneTransitionInProgress = false;

            // 动画期间排队的对白现在开始；发牌流程自己会等对白播完
            if (_dialogueQueue.Count > 0 && _dialogue != null && !_dialogue.IsPlaying && !IsCgBusy)
            {
                PlayNextDialogue();
            }

            // 动画期间到达的新牌一直藏在牌堆位置，现在才真正开始发牌
            if (_dealQueue.Count > 0 && !_dealing)
            {
                StartCoroutine(DealLoop());
            }
        }

        private void RefreshLocationCardFaces()
        {
            if (_session == null)
            {
                return;
            }

            string sceneId = _session.CurrentSceneId;
            foreach (KeyValuePair<string, CardView> pair in _views)
            {
                CardView view = pair.Value;
                if (view == null)
                {
                    continue;
                }

                CardState card = _session.GetCard(pair.Key);
                if (card == null || card.Definition.Category != CoolingGame.Core.CardCategory.Location)
                {
                    continue;
                }

                CardFactory.ApplyFace(view, card.Definition, artCatalog, visualProfile, uiFont, sceneId);
            }
        }

        /// <summary>临时提示（切换办案人这类轻量反馈）。</summary>
        private void ShowToast(string message)
        {
            Debug.Log("[提示] " + message);

            if (_panel != null)
            {
                _panel.ShowMessage(message);
            }
        }

        /// <summary>让视图跟上卡牌状态：被收起的牌隐藏，回到警局再显示。</summary>
        private void RefreshCardVisibility()
        {
            if (_session == null)
            {
                return;
            }

            foreach (KeyValuePair<string, CardView> pair in _views)
            {
                CardView view = pair.Value;
                if (view == null)
                {
                    continue;
                }

                CardState card = _session.GetCard(pair.Key);
                // 还没真正发到桌上的牌保持隐藏：中途刷新可见性不能让它提前露面
                bool show = ShouldShowCard(card) && !_hiddenUntilDeal.Contains(pair.Key);
                view.gameObject.SetActive(show);
            }
        }

        /// <summary>
        /// 这张牌此刻该不该出现在桌面上。
        /// 不跨场景的牌（含地点牌）只在它被拿到时的场景显示；
        /// 用掉/收起的牌（Zone = Consumed）不再显示。
        /// </summary>
        private bool ShouldShowCard(CardState card)
        {
            if (card == null || _session == null)
            {
                return false;
            }

            if (card.Zone == CoolingGame.Core.CardZone.Consumed)
            {
                return false;
            }

            // 现场拿到的牌属于那个现场，回警局不带回来（地点牌同样遵守）
            bool belongsHere = card.Definition.CrossScene
                               || string.IsNullOrEmpty(card.AcquiredSceneId)
                               || card.AcquiredSceneId == _session.CurrentSceneId;

            return belongsHere;
        }
    }
}
