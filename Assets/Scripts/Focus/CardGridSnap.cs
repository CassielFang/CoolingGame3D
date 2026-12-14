using System.Collections.Generic;
using CoolingGame.Runtime.Art;
using CoolingGame.Runtime.Presentation;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 桌面卡牌的自动吸附网格（基础测试）。
    ///
    /// 规则：
    /// 1. 网格按 **胶片卡背** 的尺寸算，不按每张卡各自的卡面轮廓：单格宽高 = 卡背宽高 × 0.5，
    ///    也就是面积约为卡牌的 1/4（长宽各半）。这样卡与卡之间允许重叠。
    /// 2. 吸附的是卡牌的 **左上角**：俯视相机下是世界的 -X / +Z 角。
    /// 3. 格点在整个桌面可用区域里铺开，左上角对齐区域的左上角。
    /// 4. 每格最多一张牌：目标格被占用时，吸到离目标最近的一个空格（允许邻格重叠）。
    ///
    /// 网格只修正落点的 XZ，不改朝向；Y 仍由叠放规则决定。
    /// 落点会用一个短位移（默认 0.18 秒）过渡到格点，避免瞬间跳过去。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CardGridSnap : MonoBehaviour
    {
        [Header("引用")]
        [Tooltip("卡背尺寸的来源（胶片卡背）。为空时用 0.26 × 0.30 兜底。")]
        [SerializeField] private CardVisualProfile cardProfile;

        [Tooltip("桌面主控，用来读取桌面可用区域。为空时尝试用 CardInteract.PlayArea。")]
        [SerializeField] private TableInteraction table;

        [Tooltip("统一卡牌缩放。为空时从同物体上的 TableConfig 取。")]
        [SerializeField] private TableConfig tableConfig;

        [Header("网格")]
        [Tooltip("单格尺寸 = 卡背尺寸 × 这个系数。0.5 = 长宽各半（面积 1/4）。")]
        [SerializeField, Range(0.1f, 1f)] private float cellSizeFactor = 0.5f;

        [Tooltip("关闭后松手不再吸附，已经放下的牌不动。")]
        [SerializeField] private bool snapEnabled = true;

        [Header("吸附过程")]
        [Tooltip("吸附移动的时长（秒）。设为 0 则直接落位。")]
        [SerializeField, Range(0f, 0.5f)] private float snapDuration = 0.18f;

        [Header("调试")]
        [Tooltip("在 Scene 视图里画出网格。")]
        [SerializeField] private bool drawGrid = true;
        [SerializeField] private Color gridColor = new Color(0.3f, 0.9f, 0.7f, 0.55f);

        private float _cardWidth;
        private float _cardHeight;
        private float _cellWidth;
        private float _cellHeight;
        private int _columns;
        private int _rows;

        /// <summary>网格左上角（XZ；Y 不用）。</summary>
        private Vector3 _origin;

        private bool _built;
        private float _scanTimer;

        private readonly Dictionary<Vector2Int, CardInteract> _cells =
            new Dictionary<Vector2Int, CardInteract>();

        private readonly Dictionary<CardInteract, Vector2Int> _cardCells =
            new Dictionary<CardInteract, Vector2Int>();

        private readonly List<CardInteract> _attached = new List<CardInteract>();
        private readonly List<Vector2Int> _deadCells = new List<Vector2Int>();
        private readonly List<CardInteract> _deadCards = new List<CardInteract>();

        // 发牌时用：新牌先挂上过滤器，等它停稳（或发牌飞行动画结束）后再吸到网格。
        private readonly HashSet<CardInteract> _pendingSnap = new HashSet<CardInteract>();
        private readonly Dictionary<CardInteract, Vector3> _lastPositions =
            new Dictionary<CardInteract, Vector3>();
        private readonly List<CardInteract> _settledCards = new List<CardInteract>();

        // 松手后先算好目标格，等 CardInteract 把牌放到松手位置后，下一帧再平滑移过去。
        private readonly Dictionary<CardInteract, Vector3> _queuedSnaps =
            new Dictionary<CardInteract, Vector3>();
        private readonly List<CardInteract> _queuedKeys = new List<CardInteract>();

        // 正在做吸附移动的牌，避免移动过程中被别的吸附当成"已被移走"而释放格子。
        private readonly List<SnapMove> _moves = new List<SnapMove>();

        private sealed class SnapMove
        {
            public CardInteract Card;
            public Vector3 From;
            public Vector3 To;
            public float Elapsed;
            public bool RestorePhysics;
            public bool WasKinematic;
            public bool UsedGravity;
            public Collider Collider;
            public bool ColliderWasEnabled;
        }

        private System.Func<CardInteract, Vector3, Vector3> _snapDelegate;

        public bool SnapEnabled
        {
            get => snapEnabled;
            set => snapEnabled = value;
        }

        public float CardWidth => _cardWidth;
        public float CardHeight => _cardHeight;
        public float CellWidth => _cellWidth;
        public float CellHeight => _cellHeight;
        public int Columns => _columns;
        public int Rows => _rows;
        public Vector3 GridOrigin => _origin;
        public bool IsGridBuilt => _built;

        /// <summary>
        /// 世界里的卡牌中心会落到哪一格（只换算，不改占位；越界夹到边缘格）。
        /// 发牌路线用它把「来源卡的位置」换算成起始格。
        /// </summary>
        public Vector2Int WorldToCell(Vector3 cardCenter)
        {
            EnsureGrid();

            float left = cardCenter.x - _cardWidth * 0.5f;
            float top = cardCenter.z + _cardHeight * 0.5f;

            return new Vector2Int(
                Mathf.Clamp(Mathf.RoundToInt((left - _origin.x) / _cellWidth), 0, _columns - 1),
                Mathf.Clamp(Mathf.RoundToInt((_origin.z - top) / _cellHeight), 0, _rows - 1));
        }

        /// <summary>这一格现在空着吗（越界一律算不空）。</summary>
        public bool IsCellFree(Vector2Int cell)
        {
            EnsureGrid();

            if (cell.x < 0 || cell.y < 0 || cell.x >= _columns || cell.y >= _rows)
            {
                return false;
            }

            return !IsOccupied(cell);
        }

        /// <summary>格子中心对应的卡牌中心（世界坐标，Y = 0）。</summary>
        public Vector3 CellCenterWorld(Vector2Int cell)
        {
            EnsureGrid();

            Vector2 xz = CellCenterXZ(cell);
            return new Vector3(xz.x, 0f, xz.y);
        }

        private void Awake()
        {
            _snapDelegate = SnapFromDrop;
            RebuildGrid();
        }

        private void Start()
        {
            AttachCards();
        }

        private void OnDisable()
        {
            if (_snapDelegate != null)
            {
                for (int i = 0; i < _attached.Count; i++)
                {
                    CardInteract card = _attached[i];
                    if (card != null && card.DropPositionFilter == _snapDelegate)
                    {
                        card.DropPositionFilter = null;
                    }
                }
            }

            _attached.Clear();
            _pendingSnap.Clear();
            _lastPositions.Clear();
            _queuedSnaps.Clear();
            _queuedKeys.Clear();
            ClearSnapMoves(true);
            ClearOccupancy();
        }

        private void LateUpdate()
        {
            if (!snapEnabled)
            {
                // 播放中关掉吸附时，别让正在移动的牌停在 kinematic 状态。
                if (_moves.Count > 0)
                {
                    ClearSnapMoves(true);
                }

                _queuedSnaps.Clear();
                return;
            }

            EnsureGrid();

            // 先推进上一帧开始的吸附移动，再处理这一帧新排队的落点。
            UpdateSnapMoves(Time.deltaTime);
            BeginQueuedMoves();

            // 发牌：新牌落桌后吸到网格；飞行中/在牌堆里等待的牌不吸。
            UpdatePendingSnaps();

            // 卡牌是运行时生成的，隔一小段时间扫一次新牌，避免每帧 FindObjectsByType。
            _scanTimer -= Time.unscaledDeltaTime;
            if (_scanTimer > 0f)
            {
                return;
            }

            _scanTimer = 0.15f;
            AttachCards();
        }

        /// <summary>
        /// 按当前卡背尺寸、统一缩放和桌面可用区域重建网格（会清空占位）。
        /// 编辑器里改参数或点 Inspector 按钮时调用。
        /// </summary>
        public void RebuildGrid()
        {
            _cardWidth = cardProfile != null ? cardProfile.CardWidth : 0.26f;
            _cardHeight = cardProfile != null ? cardProfile.CardHeight : 0.30f;

            if (tableConfig == null)
            {
                tableConfig = GetComponent<TableConfig>();
            }

            float scale = tableConfig != null ? tableConfig.CardScale : 1f;
            _cardWidth = Mathf.Max(0.01f, _cardWidth * scale);
            _cardHeight = Mathf.Max(0.01f, _cardHeight * scale);

            // 单格按“卡背贴图的真实长宽”取一半，而不是按卡牌模型高度算：
            // 卡牌模型仍是 0.26×0.30，卡背贴图 450×600（3:4），
            // 按贴图比例换算出的卡背视觉高度 = 卡宽 ÷ 贴图宽高比，格子再取它的一半。
            float backHeight = ResolveBackHeight();
            _cellWidth = Mathf.Max(0.01f, _cardWidth * cellSizeFactor);
            _cellHeight = Mathf.Max(0.01f, backHeight * cellSizeFactor);

            Vector2 areaCenter;
            Vector2 areaSize;

            TableInteraction source = table != null
                ? table
                : FindAnyObjectByType<TableInteraction>();

            if (source != null)
            {
                areaCenter = source.PlayAreaCenter;
                areaSize = source.PlayAreaSize;
            }
            else
            {
                // TableInteraction 还没初始化时 PlayArea 是一个巨大的默认值，
                // 这个兜底尺寸只用于编辑期预览。
                Bounds area = CardInteract.PlayArea;
                if (area.size.x < 20f && area.size.z < 20f)
                {
                    areaCenter = new Vector2(area.center.x, area.center.z);
                    areaSize = new Vector2(area.size.x, area.size.z);
                }
                else
                {
                    areaCenter = Vector2.zero;
                    areaSize = new Vector2(2f, 1.6f);
                }
            }

            _columns = Mathf.Max(1, Mathf.FloorToInt(areaSize.x / _cellWidth));
            _rows = Mathf.Max(1, Mathf.FloorToInt(areaSize.y / _cellHeight));

            // 网格左上角 = 桌面区域左上角；列往 +X，行往 -Z。
            _origin = new Vector3(
                areaCenter.x - areaSize.x * 0.5f,
                0f,
                areaCenter.y + areaSize.y * 0.5f);

            ClearOccupancy();
            _built = true;
        }

        /// <summary>
        /// 卡背按宽度等比换算后的世界高度；卡背贴图缺失时退回卡牌模型高度。
        /// </summary>
        private float ResolveBackHeight()
        {
            Texture2D tex = null;
            if (cardProfile != null)
            {
                tex = cardProfile.BackTexture != null ? cardProfile.BackTexture : cardProfile.FrameTexture;
            }

            if (tex == null || tex.width <= 0)
            {
                return _cardHeight;
            }

            return _cardWidth * tex.height / tex.width;
        }

        private void EnsureGrid()
        {
            if (!_built)
            {
                RebuildGrid();
            }
        }

        /// <summary>给场上还没挂过滤器的牌挂上吸附钩子。</summary>
        private void AttachCards()
        {
            CardInteract[] cards = FindObjectsByType<CardInteract>(FindObjectsInactive.Exclude);

            for (int i = 0; i < cards.Length; i++)
            {
                CardInteract card = cards[i];
                if (card == null || _attached.Contains(card))
                {
                    continue;
                }

                _attached.Add(card);
                card.DropPositionFilter = _snapDelegate;

                // 开局手牌是直接摆出来的，没有松手事件；标记为待吸，停稳后补上。
                _pendingSnap.Add(card);
                _lastPositions[card] = card.transform.position;
            }

            for (int i = _attached.Count - 1; i >= 0; i--)
            {
                if (_attached[i] == null)
                {
                    _attached.RemoveAt(i);
                }
            }
        }

        /// <summary>发牌时把停稳的新牌吸到网格。</summary>
        private void UpdatePendingSnaps()
        {
            if (_pendingSnap.Count == 0)
            {
                return;
            }

            _settledCards.Clear();

            foreach (CardInteract card in _pendingSnap)
            {
                if (card == null)
                {
                    _settledCards.Add(card);
                    continue;
                }

                if (card == CardInteract.Dragged)
                {
                    continue;
                }

                Vector3 position = card.transform.position;

                // 发牌飞行动画/翻牌期间是 kinematic，等它结束。
                Rigidbody body = card.GetComponent<Rigidbody>();
                if (body != null && body.isKinematic)
                {
                    _lastPositions[card] = position;
                    continue;
                }

                // 还在牌堆上或桌面区域外：先不动，等它飞进来。
                if (!IsCenterInsideGrid(position))
                {
                    _lastPositions[card] = position;
                    continue;
                }

                // 还没停稳：发牌落桌、物理沉降都会继续改变位置。
                if (_lastPositions.TryGetValue(card, out Vector3 last) &&
                    (position - last).sqrMagnitude > 0.000001f)
                {
                    _lastPositions[card] = position;
                    continue;
                }

                if (TryResolveTarget(card, position, out Vector3 target))
                {
                    // 发牌已经落桌，Y 先保持当前高度，只平滑移动 XZ。
                    target.y = position.y;
                    BeginSnapMove(card, position, target, true);
                }

                _settledCards.Add(card);
            }

            for (int i = 0; i < _settledCards.Count; i++)
            {
                CardInteract card = _settledCards[i];
                _pendingSnap.Remove(card);

                if (card != null)
                {
                    _lastPositions.Remove(card);
                }
            }
        }

        private void BeginSnapMove(
            CardInteract card, Vector3 from, Vector3 to, bool restorePhysics)
        {
            if (card == null)
            {
                return;
            }

            CancelSnapMove(card, true);

            if (snapDuration <= 0.0001f || (to - from).sqrMagnitude <= 0.00000001f)
            {
                card.transform.position = to;
                Physics.SyncTransforms();
                return;
            }

            var move = new SnapMove
            {
                Card = card,
                From = from,
                To = to,
                Elapsed = 0f,
                RestorePhysics = restorePhysics,
            };

            Rigidbody body = card.GetComponent<Rigidbody>();
            if (restorePhysics && body != null)
            {
                move.WasKinematic = body.isKinematic;
                move.UsedGravity = body.useGravity;

                // 移动过程锁住物理，否则刚体会和 transform 抢位置。
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.isKinematic = true;
                body.useGravity = false;
            }

            // 滑行时先收起碰撞体，避免把旁边叠着的牌推走；结束时恢复。
            Collider collider = card.GetComponent<Collider>();
            if (collider != null)
            {
                move.Collider = collider;
                move.ColliderWasEnabled = collider.enabled;
                collider.enabled = false;
            }

            _moves.Add(move);
        }

        private void UpdateSnapMoves(float deltaTime)
        {
            for (int i = _moves.Count - 1; i >= 0; i--)
            {
                SnapMove move = _moves[i];
                CardInteract card = move.Card;

                if (card == null)
                {
                    _moves.RemoveAt(i);
                    continue;
                }

                // 玩家中途把牌抓起来：立刻让出控制权，物理状态交给 CardInteract。
                if (card == CardInteract.Dragged)
                {
                    ReleaseCard(card);
                    RemoveMoveAt(i, false);
                    continue;
                }

                move.Elapsed += deltaTime;
                float t = snapDuration <= 0.0001f
                    ? 1f
                    : Mathf.Clamp01(move.Elapsed / snapDuration);

                // ease-out：起步快、收尾软，比线性更像"被吸过去"。
                float eased = 1f - Mathf.Pow(1f - t, 3f);
                card.transform.position = Vector3.LerpUnclamped(move.From, move.To, eased);

                if (t >= 1f)
                {
                    card.transform.position = move.To;
                    RemoveMoveAt(i, true);
                    Physics.SyncTransforms();
                }
            }
        }

        private void BeginQueuedMoves()
        {
            if (_queuedSnaps.Count == 0)
            {
                return;
            }

            _queuedKeys.Clear();
            foreach (CardInteract card in _queuedSnaps.Keys)
            {
                _queuedKeys.Add(card);
            }

            for (int i = 0; i < _queuedKeys.Count; i++)
            {
                CardInteract card = _queuedKeys[i];
                Vector3 target = _queuedSnaps[card];
                _queuedSnaps.Remove(card);

                if (card == null)
                {
                    continue;
                }

                if (card == CardInteract.Dragged)
                {
                    ReleaseCard(card);
                    continue;
                }

                Vector3 from = card.transform.position;
                target.y = ComputeDropY(target, card, from.y);
                BeginSnapMove(card, from, target, true);
            }
        }

        /// <summary>
        /// 和 CardInteract 落桌时一样的叠放判断：目标格上如果压着别的牌，就落到它上面。
        /// </summary>
        private float ComputeDropY(Vector3 target, CardInteract self, float fallback)
        {
            float y = fallback;
            Collider[] hits = Physics.OverlapBox(
                new Vector3(target.x, 0.08f, target.z),
                new Vector3(0.12f, 0.07f, 0.14f),
                Quaternion.identity,
                ~0,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hits.Length; i++)
            {
                Collider hit = hits[i];
                if (hit == null)
                {
                    continue;
                }

                CardInteract other = hit.GetComponentInParent<CardInteract>();
                if (other == null || other == self)
                {
                    continue;
                }

                y = Mathf.Max(y, hit.bounds.max.y + 0.002f);
            }

            return y;
        }

        private void RemoveMoveAt(int index, bool restorePhysics)
        {
            SnapMove move = _moves[index];
            _moves.RemoveAt(index);

            if (!restorePhysics)
            {
                return;
            }

            if (move.Collider != null)
            {
                move.Collider.enabled = move.ColliderWasEnabled;
            }

            if (!move.RestorePhysics || move.Card == null)
            {
                return;
            }

            Rigidbody body = move.Card.GetComponent<Rigidbody>();
            if (body == null)
            {
                return;
            }

            body.isKinematic = move.WasKinematic;
            body.useGravity = move.UsedGravity;

            if (!move.WasKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        private void CancelSnapMove(CardInteract card, bool restorePhysics)
        {
            for (int i = _moves.Count - 1; i >= 0; i--)
            {
                if (_moves[i].Card == card)
                {
                    RemoveMoveAt(i, restorePhysics);
                    return;
                }
            }
        }

        private void ClearSnapMoves(bool restorePhysics)
        {
            for (int i = _moves.Count - 1; i >= 0; i--)
            {
                RemoveMoveAt(i, restorePhysics);
            }
        }

        private bool IsSnapping(CardInteract card)
        {
            if (card == null)
            {
                return false;
            }

            if (_queuedSnaps.ContainsKey(card))
            {
                return true;
            }

            for (int i = 0; i < _moves.Count; i++)
            {
                if (_moves[i].Card == card)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsCenterInsideGrid(Vector3 center)
        {
            if (_columns <= 0 || _rows <= 0)
            {
                return false;
            }

            float minX = _origin.x - _cardWidth * 0.5f;
            float maxX = _origin.x + _columns * _cellWidth + _cardWidth * 0.5f;
            float minZ = _origin.z - _rows * _cellHeight - _cardHeight * 0.5f;
            float maxZ = _origin.z + _cardHeight * 0.5f;

            return center.x >= minX && center.x <= maxX &&
                   center.z >= minZ && center.z <= maxZ;
        }

        /// <summary>
        /// 松手钩子：只提前占住目标格，落点仍返回松手位置。
        /// CardInteract 完成落桌后，下一帧由 BeginQueuedMoves 平滑移过去。
        /// </summary>
        private Vector3 SnapFromDrop(CardInteract card, Vector3 center)
        {
            if (card == null)
            {
                return center;
            }

            _pendingSnap.Remove(card);
            _lastPositions.Remove(card);

            if (!snapEnabled)
            {
                return center;
            }

            if (TryResolveTarget(card, center, out Vector3 target))
            {
                target.y = 0f;
                _queuedSnaps[card] = target;
            }

            return center;
        }

        /// <summary>
        /// 把落点解析到某个格子的卡牌中心，并占住该格。
        /// 目标格被占时找最近的空格；找不到返回 false，且不占任何格子。
        /// </summary>
        private bool TryResolveTarget(CardInteract card, Vector3 center, out Vector3 target)
        {
            target = center;

            if (!snapEnabled || card == null)
            {
                return false;
            }

            EnsureGrid();
            if (_columns <= 0 || _rows <= 0)
            {
                return false;
            }

            // 先把这张牌原来的格子清掉，这样它可以重新落回同一格。
            ReleaseCard(card);
            PurgeDestroyed();

            float left = center.x - _cardWidth * 0.5f;
            float top = center.z + _cardHeight * 0.5f;

            int column = Mathf.Clamp(
                Mathf.RoundToInt((left - _origin.x) / _cellWidth), 0, _columns - 1);
            int row = Mathf.Clamp(
                Mathf.RoundToInt((_origin.z - top) / _cellHeight), 0, _rows - 1);

            var desired = new Vector2Int(column, row);
            Vector2Int cell = desired;

            if (IsOccupied(desired))
            {
                cell = FindNearestFree(desired);
                if (cell.x < 0)
                {
                    // 网格全满：不做吸附，也不占用任何格子，保持“一格最多一张牌”。
                    Debug.LogWarning("[网格吸附] 网格已满，无法吸附：" + desired, this);
                    return false;
                }
            }

            _cells[cell] = card;
            _cardCells[card] = cell;

            target = new Vector3(
                _origin.x + cell.x * _cellWidth + _cardWidth * 0.5f,
                center.y,
                _origin.z - cell.y * _cellHeight - _cardHeight * 0.5f);
            return true;
        }

        private bool IsOccupied(Vector2Int cell)
        {
            if (!_cells.TryGetValue(cell, out CardInteract owner))
            {
                return false;
            }

            if (owner == null)
            {
                _cells.Remove(cell);
                return false;
            }

            return true;
        }

        private Vector2Int FindNearestFree(Vector2Int desired)
        {
            Vector2Int best = new Vector2Int(-1, -1);
            float bestDistance = float.MaxValue;

            // 格子数量很少（默认约 10 × 7），直接全表找最近空格即可。
            for (int row = 0; row < _rows; row++)
            {
                for (int column = 0; column < _columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    if (IsOccupied(cell))
                    {
                        continue;
                    }

                    float dx = (column - desired.x) * _cellWidth;
                    float dz = (row - desired.y) * _cellHeight;
                    float distance = dx * dx + dz * dz;

                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = cell;
                    }
                }
            }

            return best;
        }

        /// <summary>把这张牌占的格子全部释放（正常只会有一格）。</summary>
        private void ReleaseCard(CardInteract card)
        {
            _cardCells.Remove(card);

            _deadCells.Clear();
            foreach (KeyValuePair<Vector2Int, CardInteract> pair in _cells)
            {
                if (pair.Value == card)
                {
                    _deadCells.Add(pair.Key);
                }
            }

            for (int i = 0; i < _deadCells.Count; i++)
            {
                _cells.Remove(_deadCells[i]);
            }
        }

        /// <summary>格子左上角对应的卡牌中心（世界 XZ）。</summary>
        private Vector2 CellCenterXZ(Vector2Int cell)
        {
            return new Vector2(
                _origin.x + cell.x * _cellWidth + _cardWidth * 0.5f,
                _origin.z - cell.y * _cellHeight - _cardHeight * 0.5f);
        }

        /// <summary>清掉已被销毁、或已经被移到别处（例如打进操作区）的卡牌占位。</summary>
        private void PurgeDestroyed()
        {
            _deadCells.Clear();
            _deadCards.Clear();
            foreach (KeyValuePair<Vector2Int, CardInteract> pair in _cells)
            {
                CardInteract card = pair.Value;
                if (card == null)
                {
                    _deadCells.Add(pair.Key);
                    continue;
                }

                // 正在拖拽的牌暂时保留原格，松手后再决定落在哪。
                if (card == CardInteract.Dragged)
                {
                    continue;
                }

                // 正在播放吸附移动的牌还没到格子中心，不能当成"已移走"。
                if (IsSnapping(card))
                {
                    continue;
                }

                Vector2 expected = CellCenterXZ(pair.Key);
                Vector3 position = card.transform.position;
                if (Mathf.Abs(position.x - expected.x) > 0.02f ||
                    Mathf.Abs(position.z - expected.y) > 0.02f)
                {
                    _deadCells.Add(pair.Key);
                    _deadCards.Add(card);
                }
            }

            for (int i = 0; i < _deadCells.Count; i++)
            {
                _cells.Remove(_deadCells[i]);
            }

            foreach (KeyValuePair<CardInteract, Vector2Int> pair in _cardCells)
            {
                if (pair.Key == null)
                {
                    _deadCards.Add(pair.Key);
                }
            }

            for (int i = 0; i < _deadCards.Count; i++)
            {
                _cardCells.Remove(_deadCards[i]);
            }
        }

        public void ClearOccupancy()
        {
            _cells.Clear();
            _cardCells.Clear();
        }

        /// <summary>
        /// 把场上所有卡牌就地吸到网格（测试按钮用）。会重新排布，Y 保持不动。
        /// </summary>
        public void SnapAllCards()
        {
            if (CardInteract.Dragged != null)
            {
                return;
            }

            ClearSnapMoves(true);
            RebuildGrid();

            CardInteract[] cards = FindObjectsByType<CardInteract>(FindObjectsInactive.Exclude);

            for (int i = 0; i < cards.Length; i++)
            {
                CardInteract card = cards[i];
                if (card == null)
                {
                    continue;
                }

                Vector3 position = card.transform.position;
                if (TryResolveTarget(card, position, out Vector3 target))
                {
                    target.y = position.y;
                    BeginSnapMove(card, position, target, true);
                }
            }

            _queuedSnaps.Clear();
            _queuedKeys.Clear();
            _pendingSnap.Clear();
            _lastPositions.Clear();
            Physics.SyncTransforms();
        }

        private void OnDrawGizmos()
        {
            if (!drawGrid)
            {
                return;
            }

            EnsureGrid();
            if (_columns <= 0 || _rows <= 0)
            {
                return;
            }

            Gizmos.color = gridColor;

            const float y = 0.021f;
            float right = _origin.x + _columns * _cellWidth;
            float bottom = _origin.z - _rows * _cellHeight;

            for (int column = 0; column <= _columns; column++)
            {
                float x = _origin.x + column * _cellWidth;
                Gizmos.DrawLine(new Vector3(x, y, _origin.z), new Vector3(x, y, bottom));
            }

            for (int row = 0; row <= _rows; row++)
            {
                float z = _origin.z - row * _cellHeight;
                Gizmos.DrawLine(new Vector3(_origin.x, y, z), new Vector3(right, y, z));
            }

            // 左上角原点
            Gizmos.color = new Color(gridColor.r, gridColor.g, gridColor.b, 1f);
            Gizmos.DrawSphere(new Vector3(_origin.x, y, _origin.z), 0.015f);
        }

        private void OnValidate()
        {
            if (!Application.isPlaying)
            {
                RebuildGrid();
            }
        }
    }
}
