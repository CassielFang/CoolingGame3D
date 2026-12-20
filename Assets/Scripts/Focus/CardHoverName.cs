using System.Collections.Generic;
using CoolingGame.Runtime.Presentation;
using CoolingGame.Runtime.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FocusTest
{
    /// <summary>
    /// 鼠标悬停在卡牌上时，在鼠标右下侧浮现这张牌的名字。
    ///
    /// 设计取舍：
    /// - 名字是纯文字（无衬底），Overlay Canvas 由代码自建，不需要往场景里摆 Canvas/Prefab；
    /// - 正常情况用物理射线决定"正指着哪张牌"，和玩家看到的遮挡关系一致；
    /// - 被选中的卡牌会关掉碰撞体（CardInteract.SetSelected），射线穿过去打不到它，
    ///   所以对"碰撞体被关掉的牌"再做一次屏幕矩形兜底判定 —— 这样选中后名字依然浮现；
    /// - 所有外观/位置参数直接序列化在 CardHoverName 组件上，Inspector 里改（Play 中也实时生效）；
    ///   名字的锚点是文字左上角，_mouseOffset 就是"从这个左上角相对鼠标偏多少"；
    /// - 卡牌被场景物体或 UI 遮挡时不浮现名字；视觉小说 / CG 播放、打开笔记本、报纸、主菜单
    ///   等前景界面期间，无论卡牌是否被遮挡都不浮现名字。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CardHoverName : MonoBehaviour
    {
        [SerializeField] private Camera _camera;

        [Header("字体")]
        [SerializeField, Tooltip("留空则使用 TMP Settings 里的默认字体")]
        private TMP_FontAsset _font;

        [SerializeField, Tooltip("加粗。若下面指定了 Bold SDF 字体则直接用真粗体，否则用 TMP 的伪加粗")]
        private bool _bold = true;

        [SerializeField, Tooltip("可选：真正的粗体 SDF 字体。指定后在 _bold = true 时自动换用它（比伪加粗更结实）")]
        private TMP_FontAsset _boldFont;

        [SerializeField, Tooltip("字号（像素）")]
        private float _fontSize = 34f;

        [SerializeField, Tooltip("字间距（TMP Character Spacing 原值，正值拉开、负值收紧）")]
        private float _characterSpacing = 0f;

        [Header("颜色")]
        [SerializeField]
        private Color _color = new Color(1f, 0.96f, 0.88f, 1f);

        [Header("位置（锚点 = 名字左上角）")]
        [SerializeField, Tooltip("名字左上角相对鼠标的偏移（屏幕像素，x 向右、y 向上为正）。默认 (18,-18) 即落在鼠标右下侧")]
        private Vector2 _mouseOffset = new Vector2(18f, -18f);

        [SerializeField, Tooltip("名字最大宽度（像素），0 = 不限宽，名字一直单行向右铺开")]
        private float _maxWidth = 0f;

        [Header("跟随（延迟 + 平滑）")]
        [SerializeField, Tooltip("跟随延迟（秒）：名字位置落后鼠标这么久，避免贴得太紧。0 = 不延迟")]
        private float _followDelay = 0.06f;

        [SerializeField, Tooltip("跟随平滑时间（秒）：越大越\"拖后\"，0 = 立刻停到位")]
        private float _followSmoothTime = 0.12f;

        [Header("出现 / 消失")]
        [SerializeField, Tooltip("悬停维持多久（秒）后才开始浮现名字；期间离开会取消这次浮现")]
        private float _hoverDelay = 0.8f;

        [SerializeField, Tooltip("淡入时长（秒），淡入时同时从下方升起 _fadeRiseDistance 像素")]
        private float _fadeInDuration = 0.6f;

        [SerializeField, Tooltip("淡出时长（秒），淡出时反向下降")]
        private float _fadeOutDuration = 0.35f;

        [SerializeField, Tooltip("淡入时从下方多少像素升上来（淡出反向下降同样的距离）")]
        private float _fadeRiseDistance = 8f;

        [Header("边缘辉光")]
        [SerializeField, Tooltip("开启字体材质里的边缘辉光（TMP Glow）")]
        private bool _glow = true;

        [SerializeField, Tooltip("辉光颜色")]
        private Color _glowColor = new Color(1f, 0.85f, 0.6f, 1f);

        [SerializeField, Range(0f, 1f), Tooltip("辉光向外扩散范围（TMP Glow Outer）")]
        private float _glowOuter = 0.25f;

        [SerializeField, Range(0f, 1f), Tooltip("辉光向内渗透范围（TMP Glow Inner）")]
        private float _glowInner = 0.05f;

        [SerializeField, Range(0f, 1f), Tooltip("衰减（TMP Glow Falloff）：越小越柔、越大越锐")]
        private float _glowPower = 0.35f;

        [SerializeField, Range(-1f, 1f), Tooltip("辉光偏移（TMP Glow Offset），0 = 均匀包裹")]
        private float _glowOffset = 0f;

        [Header("判定")]
        [SerializeField, Tooltip("屏幕像素外扩：鼠标离卡牌边缘这么近也算悬停")]
        private float _hitPadding = 0f;

        [SerializeField, Tooltip("拖着卡牌走的时候是否还显示名字")]
        private bool _showWhileDragging = false;

        [SerializeField, Tooltip("卡牌没有名字时显示的兜底文本")]
        private string _fallbackName = "未命名";

        private const int SortingOrder = 5000;
        private const float CardListRefreshInterval = 0.35f;
        private const int RaycastBufferSize = 32;

        private Canvas _canvas;
        private CanvasScaler _scaler;
        private RectTransform _labelRect;
        private TextMeshProUGUI _label;

        private readonly List<CardView> _cards = new List<CardView>();
        private readonly RaycastHit[] _hits = new RaycastHit[RaycastBufferSize];

        // 前景界面引用（视觉小说 / CG / 笔记本 / 报纸）：缓存查找，避免每帧 Find
        private DialogueOverlay _dialogueOverlay;
        private NotebookPanel _notebookPanel;
        private NewspaperPanel _newspaperPanel;
        private TalkView _talkView;
        private float _overlayRefreshTimer;
        private const float OverlayRefreshInterval = 0.5f;

        // UI 遮挡判定
        private EventSystem _uiEventSystem;
        private PointerEventData _uiPointerData;
        private readonly List<RaycastResult> _uiResults = new List<RaycastResult>();

        private CardView _hovered;
        private CardView _hoverCandidate;
        private float _hoverTimer;
        private float _cardRefreshTimer;
        private float _fadeAlpha;

        // 强制显示（截图工具/测试用），优先级高于真实悬停
        private bool _forced;
        private CardView _forcedCard;

        // 样式缓存：只有参数真的变了才重刷文字网格，避免每帧重建
        private TMP_FontAsset _styleFont;
        private float _styleSize = -1f;
        private bool _styleBold;
        private float _styleSpacing;
        private Color _styleColor;
        private float _styleMaxWidth = -1f;
        private string _styleFallback;
        private bool _styleInitialized;

        // 辉光材质缓存：每个字体会克隆一份材质实例，只改这份实例的 _Glow* 参数
        private Material _glowMaterial;
        private TMP_FontAsset _glowMaterialFont;
        private bool _styleGlow;
        private Color _styleGlowColor;
        private float _styleGlowOuter = -1f;
        private float _styleGlowInner = -1f;
        private float _styleGlowPower = -1f;
        private float _styleGlowOffset = -2f;

        // 位置跟随：先按 _followDelay 从历史采样里取位置，再做 SmoothDamp 平滑
        private readonly List<FollowSample> _followSamples = new List<FollowSample>();
        private Vector2 _followPos;
        private Vector2 _followVelocity;
        private bool _followInitialized;

        private struct FollowSample
        {
            public float Time;
            public Vector2 Position;
        }

        /// <summary>当前真正被判为悬停的卡（没有则为 null）。</summary>
        public CardView HoveredCard => _hovered;

        /// <summary>名字当前是否可见（淡入到一定透明度）。</summary>
        public bool IsVisible => _label != null && _fadeAlpha > 0.01f;

        /// <summary>当前显示的文本，便于测试/调试。</summary>
        public string CurrentText => _label != null ? _label.text : null;

        private void Awake()
        {
            EnsureUi();
        }

        private void OnEnable()
        {
            EnsureUi();
        }

        private void OnDisable()
        {
            _hovered = null;
            _forced = false;
            _forcedCard = null;
            _fadeAlpha = 0f;
            _followInitialized = false;
            _followSamples.Clear();
            _followVelocity = Vector2.zero;
            ApplyAlpha();
        }

        private void OnDestroy()
        {
            if (_glowMaterial != null)
            {
                Destroy(_glowMaterial);
                _glowMaterial = null;
                _glowMaterialFont = null;
            }
        }

        private void LateUpdate()
        {
            if (_forced)
            {
                // 外部强制显示期间，位置/文字由 ShowNameFor 决定，这里只维持可见
                _fadeAlpha = Mathf.MoveTowards(_fadeAlpha, 1f, FadeStep(1f));
                ApplyFadeAndPosition();
                return;
            }

            RefreshOverlaysIfNeeded();
            if (IsForegroundOverlayActive())
            {
                // 视觉小说/CG/笔记本/报纸/主菜单等前景界面打开时立刻隐藏，不留下淡出残影
                _hovered = null;
                _hoverCandidate = null;
                _hoverTimer = 0f;
                _fadeAlpha = 0f;
                ApplyAlpha();
                ApplyPosition();
                return;
            }

            Vector2? pointer = ReadPointerPosition();
            if (!pointer.HasValue)
            {
                UpdateHoverCandidate(null);
                ApplyFadeAndPosition();
                return;
            }

            RefreshCardsIfNeeded();

            Vector2 screenPoint = pointer.Value;
            CardView hovered = FindHoveredCard(screenPoint);
            UpdateHoverCandidate(hovered);

            if (_hovered != null)
            {
                PlaceAt(screenPoint);
            }

            ApplyFadeAndPosition();
        }

        /// <summary>按当前悬停状态推进淡入/淡出，并同步位置（升降偏移绑定透明度）。</summary>
        private void ApplyFadeAndPosition()
        {
            float target = _hovered != null ? 1f : 0f;
            _fadeAlpha = Mathf.MoveTowards(_fadeAlpha, target, FadeStep(target));
            ApplyAlpha();
            ApplyPosition();
        }

        /// <summary>
        /// 悬停维持 _hoverDelay 秒后才开始浮现；计时期间离开/换牌都会打断并让上一个名字淡出。
        /// 淡出阶段不再跟随鼠标：_hovered 为空时 LateUpdate 不会调用 PlaceAt，位置停在最后一点。
        /// </summary>
        private void UpdateHoverCandidate(CardView card)
        {
            if (card == null)
            {
                _hoverCandidate = null;
                _hoverTimer = 0f;
                SetHovered(null);
                return;
            }

            if (_hoverCandidate != card)
            {
                // 换目标：上一个名字立即开始淡出，新名字重新计时
                if (_hoverCandidate != null)
                {
                    SetHovered(null);
                }

                _hoverCandidate = card;
                _hoverTimer = 0f;
            }

            _hoverTimer += Time.unscaledDeltaTime;
            if (_hoverTimer >= Mathf.Max(0f, _hoverDelay))
            {
                SetHovered(card);
            }
        }

        /// <summary>
        /// 判定屏幕某点悬停在哪张卡上（没有则 null）。
        /// 物理射线优先（尊重真实遮挡）；打不到牌时，对碰撞体被关掉的牌（选中/拖拽中）用屏幕矩形兜底。
        /// </summary>
        public CardView FindHoveredCard(Vector2 screenPoint)
        {
            RefreshCardsIfNeeded();
            RefreshOverlaysIfNeeded();

            if (IsForegroundOverlayActive())
            {
                return null;
            }

            if (CardInteract.Dragged != null && !_showWhileDragging)
            {
                return null;
            }

            // 指针落在 UI 上时，后面的卡牌已被 UI 挡住
            if (IsScreenPointBlockedByUi(screenPoint))
            {
                return null;
            }

            CardView physical = RaycastCard(screenPoint);
            if (physical != null)
            {
                // 背面朝上的牌不浮现名字；它挡住下面的牌时也不往下判
                if (!physical.IsFaceUp || IsCardOccluded(physical))
                {
                    return null;
                }

                return physical;
            }

            CardView fallback = FallbackHitDisabledCard(screenPoint);
            return (fallback != null && fallback.IsFaceUp) ? fallback : null;
        }

        /// <summary>
        /// 强制显示某张牌的名字（截图/自动化测试用）。参数 screenPoint 只影响这一次摆放位置。
        /// 调 HideName() 或重新进入正常悬停判定即恢复。
        /// </summary>
        public void ShowNameFor(CardView card, Vector2 screenPoint)
        {
            if (card == null)
            {
                HideName();
                return;
            }

            EnsureUi();
            ApplyStyleIfNeeded();

            _forced = true;
            _forcedCard = card;
            _hovered = card;
            _hoverCandidate = null;
            _hoverTimer = 0f;
            _fadeAlpha = 1f;

            _label.text = ResolveDisplayName(card);
            ApplyAlpha();
            PlaceAt(screenPoint, true);
        }

        /// <summary>关掉强制显示，回到正常悬停判定。</summary>
        public void HideName()
        {
            _forced = false;
            _forcedCard = null;
            _hovered = null;
            _hoverCandidate = null;
            _hoverTimer = 0f;
            _fadeAlpha = 0f;
            ApplyAlpha();
        }

        /// <summary>
        /// 改完 Inspector 里的样式参数后调用，立刻重刷字号/字距/颜色/偏移等样式。
        /// 正常悬停时 LateUpdate 每帧会自动检测参数变化，一般不需要手动调。
        /// </summary>
        public void RefreshStyle()
        {
            _styleInitialized = false;
            EnsureUi();
            ApplyStyleIfNeeded();
            ApplyAlpha();

            if (_hovered != null && _label != null)
            {
                _label.text = ResolveDisplayName(_hovered);
            }
        }

        /// <summary>把名字摆到某个屏幕点（带延迟/平滑跟随，不改变显示状态）。</summary>
        public void PlaceAt(Vector2 screenPoint)
        {
            PlaceAt(screenPoint, false);
        }

        private void PlaceAt(Vector2 screenPoint, bool snap)
        {
            if (_labelRect == null)
            {
                return;
            }

            Vector2 target = ComputeTarget(screenPoint);

            // 淡入过程中必须紧跟鼠标：不做历史采样、不做 SmoothDamp，
            // 否则文字刚浮现的这段时间会明显落在指针后面，看起来像“反应慢半拍”。
            bool fadingIn = _fadeAlpha < 0.9999f;
            if (snap || !_followInitialized || fadingIn)
            {
                // 刚出现/强制摆位/淡入中：直接落位，每帧刷新采样，淡入结束后再交给延迟+平滑跟随
                _followSamples.Clear();
                _followPos = target;
                _followVelocity = Vector2.zero;
                _followInitialized = true;
                _followSamples.Add(new FollowSample { Time = Time.unscaledTime, Position = target });
            }
            else
            {
                // 隔了很久才重新悬停：旧采样已经没意义，直接落位，避免从上一张牌的位置滑过来
                if (_followSamples.Count > 0)
                {
                    float lastTime = _followSamples[_followSamples.Count - 1].Time;
                    if (Time.unscaledTime - lastTime > Mathf.Max(0f, _followDelay) + 0.2f)
                    {
                        _followSamples.Clear();
                        _followPos = target;
                        _followVelocity = Vector2.zero;
                        _followSamples.Add(new FollowSample { Time = Time.unscaledTime, Position = target });
                        ApplyPosition();
                        return;
                    }
                }

                Vector2 delayed = AdvanceFollowSamples(target);
                float smooth = Mathf.Max(0f, _followSmoothTime);
                if (smooth <= 0.0001f)
                {
                    _followPos = delayed;
                }
                else
                {
                    _followPos = Vector2.SmoothDamp(
                        _followPos,
                        delayed,
                        ref _followVelocity,
                        smooth,
                        Mathf.Infinity,
                        Time.unscaledDeltaTime);
                }
            }

            ApplyPosition();
        }

        /// <summary>目标位置：鼠标点 + 偏移，并保证文字不会被屏幕边缘裁掉。</summary>
        private Vector2 ComputeTarget(Vector2 screenPoint)
        {
            Vector2 pos = new Vector2(screenPoint.x + _mouseOffset.x, screenPoint.y + _mouseOffset.y);

            float width = _label != null ? _label.preferredWidth : 0f;
            if (width > 0f && pos.x + width > Screen.width)
            {
                pos.x = Mathf.Max(0f, Screen.width - width);
            }

            pos.y = Mathf.Clamp(pos.y, 0f, Screen.height);
            return pos;
        }

        /// <summary>
        /// 记录每一帧的目标位置，返回 _followDelay 秒之前的位置：
        /// 名字会先"落后"鼠标一段时间，再交给 SmoothDamp 平滑追上。
        /// </summary>
        private Vector2 AdvanceFollowSamples(Vector2 target)
        {
            float now = Time.unscaledTime;
            _followSamples.Add(new FollowSample { Time = now, Position = target });

            float cutoff = now - Mathf.Max(0f, _followDelay);
            while (_followSamples.Count > 2 && _followSamples[1].Time <= cutoff)
            {
                _followSamples.RemoveAt(0);
            }

            return _followSamples[0].Position;
        }

        /// <summary>实际写 anchoredPosition：透明度低时把名字按 _fadeRiseDistance 往下压（淡入上升/淡出下降）。</summary>
        private void ApplyPosition()
        {
            if (_labelRect == null)
            {
                return;
            }

            Vector2 pos = _followPos;
            pos.y -= (1f - Mathf.Clamp01(_fadeAlpha)) * Mathf.Max(0f, _fadeRiseDistance);
            pos.y = Mathf.Clamp(pos.y, 0f, Screen.height);
            _labelRect.anchoredPosition = pos;
        }

        private void SetHovered(CardView card)
        {
            if (card == null)
            {
                // 不在这里立刻清透明度：交给 ApplyFadeAndPosition 走淡出
                _hovered = null;
                return;
            }

            if (card != _hovered)
            {
                _hovered = card;
                EnsureUi();
                ApplyStyleIfNeeded();
                _label.text = ResolveDisplayName(card);
            }
            else
            {
                ApplyStyleIfNeeded();
            }
        }

        private string ResolveDisplayName(CardView card)
        {
            string display = card.DisplayName;
            if (string.IsNullOrWhiteSpace(display))
            {
                display = _fallbackName;
            }

            // 数据或临时物体名可能带着 Card_<Id>_ 前缀，悬停名字不能再把它漏给玩家。
            const string debugPrefix = "Card_";
            if (display.StartsWith(debugPrefix, System.StringComparison.Ordinal))
            {
                int separator = display.IndexOf('_', debugPrefix.Length);
                if (separator >= 0)
                {
                    display = separator + 1 < display.Length ? display.Substring(separator + 1) : _fallbackName;
                }
                else
                {
                    display = display.Substring(debugPrefix.Length);
                }
            }

            return display;
        }

        private Vector2? ReadPointerPosition()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                return null;
            }

            return mouse.position.ReadValue();
        }

        /// <summary>每帧最大透明度增量：淡入用 _fadeInDuration，淡出用 _fadeOutDuration。</summary>
        private float FadeStep(float target)
        {
            float duration = target > _fadeAlpha ? _fadeInDuration : _fadeOutDuration;
            if (duration <= 0.0001f)
            {
                return 1f;
            }

            return Time.unscaledDeltaTime / duration;
        }

        private void ApplyAlpha()
        {
            if (_label == null)
            {
                return;
            }

            Color color = UiColors.Desaturate(_color);
            color.a *= Mathf.Clamp01(_fadeAlpha);
            _label.color = color;
        }

        // ------------------------------------------------------------------
        // 悬停判定
        // ------------------------------------------------------------------

        private CardView RaycastCard(Vector2 screenPoint)
        {
            Camera cam = ResolveCamera();
            if (cam == null)
            {
                return null;
            }

            CardView card = CardView.Pick(cam.ScreenPointToRay(screenPoint), 500f);
            if (card == null || (!_showWhileDragging && CardInteract.Dragged != null &&
                card.gameObject == CardInteract.Dragged.gameObject)) return null;
            return card;
        }

        /// <summary>碰撞体被关掉的牌（选中/拖拽）射线打不到，用屏幕矩形兜底。</summary>
        private CardView FallbackHitDisabledCard(Vector2 screenPoint)
        {
            Camera cam = ResolveCamera();
            if (cam == null)
            {
                return null;
            }

            CardView best = null;
            float bestDepth = float.PositiveInfinity;

            for (int i = 0; i < _cards.Count; i++)
            {
                CardView card = _cards[i];
                if (card == null || !card.IsFaceUp)
                {
                    continue;
                }

                Collider cardCollider = card.GetComponent<Collider>();
                if (cardCollider == null)
                {
                    cardCollider = card.GetComponentInChildren<Collider>();
                }

                // 碰撞体还开着的牌交给物理射线，不在这里重复判定
                if (cardCollider != null && cardCollider.enabled)
                {
                    continue;
                }

                CardInteract interact = card.GetComponentInParent<CardInteract>();
                if (interact != null && interact == CardInteract.Dragged && !_showWhileDragging)
                {
                    continue;
                }

                if (!TryGetScreenRect(card, cam, out Rect rect) || !rect.Contains(screenPoint))
                {
                    continue;
                }

                if (!card.Covers(cam.ScreenPointToRay(screenPoint)) || IsCardOccluded(card))
                {
                    continue;
                }

                float depth = cam.WorldToScreenPoint(card.transform.position).z;
                if (depth < bestDepth)
                {
                    bestDepth = depth;
                    best = card;
                }
            }

            return best;
        }

        private bool TryGetScreenRect(CardView card, Camera cam, out Rect rect)
        {
            rect = default;

            Renderer renderer = card.VisibleFaceRenderer;
            if (renderer == null)
            {
                return false;
            }

            Bounds bounds = renderer.bounds;
            Vector3 center = bounds.center;
            Vector3 extents = bounds.extents;

            float minX = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity;
            float maxY = float.NegativeInfinity;

            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = center + new Vector3(
                    (i & 1) == 0 ? -extents.x : extents.x,
                    (i & 2) == 0 ? -extents.y : extents.y,
                    (i & 4) == 0 ? -extents.z : extents.z);

                Vector3 projected = cam.WorldToScreenPoint(corner);
                if (projected.z < 0f)
                {
                    return false;
                }

                if (projected.x < minX) minX = projected.x;
                if (projected.x > maxX) maxX = projected.x;
                if (projected.y < minY) minY = projected.y;
                if (projected.y > maxY) maxY = projected.y;
            }

            float padding = _hitPadding;
            rect = Rect.MinMaxRect(minX - padding, minY - padding, maxX + padding, maxY + padding);
            return true;
        }

        private Camera ResolveCamera()
        {
            if (_camera != null)
            {
                return _camera;
            }

            _camera = Camera.main;
            if (_camera == null)
            {
                Camera[] cameras = Camera.allCameras;
                if (cameras.Length > 0)
                {
                    _camera = cameras[0];
                }
            }

            return _camera;
        }

        private void RefreshOverlaysIfNeeded()
        {
            _overlayRefreshTimer -= Time.unscaledDeltaTime;
            if (_overlayRefreshTimer > 0f)
            {
                return;
            }

            _overlayRefreshTimer = OverlayRefreshInterval;
            if (_dialogueOverlay == null)
            {
                _dialogueOverlay = Object.FindAnyObjectByType<DialogueOverlay>(FindObjectsInactive.Include);
            }

            if (_notebookPanel == null)
            {
                _notebookPanel = Object.FindAnyObjectByType<NotebookPanel>(FindObjectsInactive.Include);
            }

            if (_newspaperPanel == null)
            {
                _newspaperPanel = Object.FindAnyObjectByType<NewspaperPanel>(FindObjectsInactive.Include);
            }

            if (_talkView == null)
            {
                _talkView = Object.FindAnyObjectByType<TalkView>(FindObjectsInactive.Include);
            }
        }

        /// <summary>
        /// 视觉小说 / CG 播放中、交谈立绘视角、笔记本 / 报纸打开、主菜单遮罩显示时，
        /// 全局不显示名字（与卡牌是否被挡住无关）。
        /// </summary>
        private bool IsForegroundOverlayActive()
        {
            if (MainMenuPanel.IsCoverVisible)
            {
                return true;
            }

            if (_talkView != null && _talkView.IsActive)
            {
                return true;
            }

            if (_dialogueOverlay != null && _dialogueOverlay.IsPlaying)
            {
                return true;
            }

            if (_notebookPanel != null && _notebookPanel.IsOpen)
            {
                return true;
            }

            if (_newspaperPanel != null && _newspaperPanel.IsOpen)
            {
                return true;
            }

            return false;
        }

        private bool IsScreenPointBlockedByUi(Vector2 screenPoint)
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null)
            {
                return false;
            }

            if (_uiPointerData == null || _uiEventSystem != eventSystem)
            {
                _uiEventSystem = eventSystem;
                _uiPointerData = new PointerEventData(eventSystem);
            }

            _uiPointerData.position = screenPoint;
            _uiResults.Clear();
            eventSystem.RaycastAll(_uiPointerData, _uiResults);
            return _uiResults.Count > 0;
        }

        /// <summary>
        /// 卡牌是否被遮挡：在可见牌面上取 9 个采样点，
        /// 场景物件和 UI 仍可挡住提示，牌与牌之间只看指针实际落点。
        /// </summary>
        private bool IsCardOccluded(CardView card)
        {
            if (card == null)
            {
                return true;
            }

            Camera cam = ResolveCamera();
            if (cam == null)
            {
                return true;
            }

            Renderer renderer = card.VisibleFaceRenderer;
            if (renderer == null)
            {
                return false;
            }

            Bounds local = renderer.localBounds;
            Transform rt = renderer.transform;
            float halfX = local.extents.x * 0.8f;
            float halfZ = local.extents.z * 0.8f;
            float y = local.max.y + 0.001f;
            Vector3 center = new Vector3(local.center.x, y, local.center.z);
            Vector3 origin = cam.transform.position;

            for (int iz = -1; iz <= 1; iz++)
            {
                for (int ix = -1; ix <= 1; ix++)
                {
                    Vector3 localPoint = center + new Vector3(ix * halfX, 0f, iz * halfZ);
                    Vector3 worldPoint = rt.TransformPoint(localPoint);
                    Vector3 screen = cam.WorldToScreenPoint(worldPoint);
                    if (screen.z <= 0f)
                    {
                        return true;
                    }

                    if (IsScreenPointBlockedByUi(screen))
                    {
                        return true;
                    }

                    Vector3 toPoint = worldPoint - origin;
                    float distance = toPoint.magnitude;
                    if (distance <= 0.0001f)
                    {
                        continue;
                    }

                    int count = Physics.RaycastNonAlloc(
                        new Ray(origin, toPoint / distance),
                        _hits,
                        distance,
                        ~0,
                        QueryTriggerInteraction.Ignore);

                    for (int i = 0; i < count; i++)
                    {
                        Collider hitCollider = _hits[i].collider;
                        if (hitCollider == null || hitCollider.GetComponentInParent<CardView>() != null)
                        {
                            continue;
                        }

                        // 忽略卡牌自身的碰撞体
                        if (hitCollider.transform == card.transform
                            || hitCollider.transform.IsChildOf(card.transform))
                        {
                            continue;
                        }

                        if (_hits[i].distance < distance - 0.003f)
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private void RefreshCardsIfNeeded()
        {
            _cardRefreshTimer -= Time.unscaledDeltaTime;
            if (_cardRefreshTimer > 0f && _cards.Count > 0)
            {
                return;
            }

            _cardRefreshTimer = CardListRefreshInterval;
            _cards.Clear();
            CardView[] found = Object.FindObjectsByType<CardView>();
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null)
                {
                    _cards.Add(found[i]);
                }
            }
        }

        // ------------------------------------------------------------------
        // UI 与样式
        // ------------------------------------------------------------------

        private void EnsureUi()
        {
            if (_label != null || !Application.isPlaying)
            {
                return;
            }

            var canvasGo = new GameObject("CardHoverNameCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            canvasGo.transform.SetParent(transform, false);
            canvasGo.layer = gameObject.layer;

            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = SortingOrder;
            _canvas.pixelPerfect = false;

            _scaler = canvasGo.GetComponent<CanvasScaler>();
            _scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            _scaler.scaleFactor = 1f;
            _scaler.referencePixelsPerUnit = 100f;

            var labelGo = new GameObject("CardHoverNameLabel", typeof(RectTransform));
            labelGo.transform.SetParent(canvasGo.transform, false);
            labelGo.layer = gameObject.layer;

            _labelRect = labelGo.GetComponent<RectTransform>();
            _labelRect.anchorMin = Vector2.zero;
            _labelRect.anchorMax = Vector2.zero;
            _labelRect.pivot = new Vector2(0f, 1f);       // 左上角为锚，文字向右下铺开
            _labelRect.sizeDelta = new Vector2(900f, 120f);

            _label = labelGo.AddComponent<TextMeshProUGUI>();
            _label.raycastTarget = false;
            _label.textWrappingMode = TextWrappingModes.NoWrap;
            _label.overflowMode = TextOverflowModes.Overflow;
            _label.alignment = TextAlignmentOptions.TopLeft;
            _label.enableAutoSizing = false;
            _label.richText = false;
            _label.text = string.Empty;

            _styleInitialized = false;
            ApplyStyleIfNeeded();
            ApplyAlpha();
        }

        private void ApplyStyleIfNeeded()
        {
            if (_label == null)
            {
                return;
            }

            TMP_FontAsset font = _font != null ? _font : TMP_Settings.defaultFontAsset;
            bool bold = _bold;
            bool useBoldFace = bold && _boldFont != null;
            if (useBoldFace)
            {
                font = _boldFont;
            }

            float size = Mathf.Max(1f, _fontSize);
            float spacing = _characterSpacing;
            Color color = UiColors.Desaturate(_color);
            float maxWidth = Mathf.Max(0f, _maxWidth);
            string fallback = _fallbackName ?? string.Empty;

            bool changed = !_styleInitialized
                           || font != _styleFont
                           || !Mathf.Approximately(size, _styleSize)
                           || bold != _styleBold
                           || !Mathf.Approximately(spacing, _styleSpacing)
                           || color != _styleColor
                           || !Mathf.Approximately(maxWidth, _styleMaxWidth)
                           || fallback != _styleFallback
                           || _glow != _styleGlow
                           || _glowColor != _styleGlowColor
                           || !Mathf.Approximately(_glowOuter, _styleGlowOuter)
                           || !Mathf.Approximately(_glowInner, _styleGlowInner)
                           || !Mathf.Approximately(_glowPower, _styleGlowPower)
                           || !Mathf.Approximately(_glowOffset, _styleGlowOffset);

            if (!changed)
            {
                return;
            }

            _styleInitialized = true;
            _styleFont = font;
            _styleSize = size;
            _styleBold = bold;
            _styleSpacing = spacing;
            _styleColor = color;
            _styleMaxWidth = maxWidth;
            _styleFallback = fallback;
            _styleGlow = _glow;
            _styleGlowColor = _glowColor;
            _styleGlowOuter = _glowOuter;
            _styleGlowInner = _glowInner;
            _styleGlowPower = _glowPower;
            _styleGlowOffset = _glowOffset;

            if (font != null)
            {
                _label.font = font;
            }

            _label.fontSize = size;
            _label.fontStyle = (bold && !useBoldFace) ? FontStyles.Bold : FontStyles.Normal;
            _label.characterSpacing = spacing;
            _label.color = color;

            ApplyGlow(font);

            if (maxWidth > 0f)
            {
                _labelRect.sizeDelta = new Vector2(maxWidth, _labelRect.sizeDelta.y);
            }
            else
            {
                _labelRect.sizeDelta = new Vector2(900f, _labelRect.sizeDelta.y);
            }

            // 当前悬停中的名字也要按新样式重排
            if (_hovered != null && !_forced)
            {
                _label.text = ResolveDisplayName(_hovered);
            }

            if (_forced && _forcedCard != null)
            {
                _label.text = ResolveDisplayName(_forcedCard);
            }
        }

        /// <summary>
        /// 边缘辉光：克隆一份字体材质实例（不动原始字体材质），写入 TMP 的 _Glow* 参数，
        /// 需要时打开 GLOW_ON 关键字，并让文字重建网格生效。
        /// </summary>
        private void ApplyGlow(TMP_FontAsset font)
        {
            if (_label == null)
            {
                return;
            }

            TMP_FontAsset materialFont = font != null ? font : TMP_Settings.defaultFontAsset;
            if (_glowMaterial == null || _glowMaterialFont != materialFont)
            {
                Material source = materialFont != null ? materialFont.material : null;
                if (source == null)
                {
                    _glowMaterial = null;
                    _glowMaterialFont = null;
                    return;
                }

                if (_glowMaterial != null)
                {
                    Destroy(_glowMaterial);
                }

                _glowMaterial = new Material(source) { name = source.name + " (CardHoverName)" };
                _glowMaterialFont = materialFont;

                // 辉光只在完整版 SDF 着色器里存在；字体资产如果是 Mobile 版材质，切到完整版
                Shader fullSdf = Shader.Find("TextMeshPro/Distance Field");
                if (fullSdf != null && _glowMaterial.shader != null && _glowMaterial.shader != fullSdf)
                {
                    _glowMaterial.shader = fullSdf;
                }
            }

            if (_glow)
            {
                _glowMaterial.EnableKeyword("GLOW_ON");
            }
            else
            {
                _glowMaterial.DisableKeyword("GLOW_ON");
            }

            _glowMaterial.SetColor("_GlowColor", UiColors.Desaturate(_glowColor));
            _glowMaterial.SetFloat("_GlowOffset", _glowOffset);
            _glowMaterial.SetFloat("_GlowInner", _glowInner);
            _glowMaterial.SetFloat("_GlowOuter", _glowOuter);
            _glowMaterial.SetFloat("_GlowPower", _glowPower);

            _label.fontSharedMaterial = _glowMaterial;
            _label.UpdateMeshPadding();
            _label.SetAllDirty();
        }
    }
}
