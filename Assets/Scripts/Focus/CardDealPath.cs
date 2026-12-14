using System.Collections.Generic;
using CoolingGame.Runtime.Presentation;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 发牌路线：新卡从 **屏幕左上角** 的牌堆飞进来（由 TableInteraction 负责起点），
    /// 再飞到规划好的格子上。方向只走正左或正右，并且是 **远离桌面中心**：
    /// 来源卡在中心左边就往左发，在右边就往右发；来源卡在开批时已经被消耗/销毁的话，
    /// 来源格本身也会被拿来发牌，不留空。
    /// 目标格已经有牌时，沿同一个方向往后延一格，直到找到空格（桌边为止）。
    /// 格宽只有半张卡，所以相邻两张会部分重叠。
    ///
    /// 由 TableInteraction 按 <see cref="ICardDealPath"/> 查找并调用；
    /// 场景里没有这个组件时，发牌退回原来「牌堆 → 中心堆叠」的行为。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CardDealPath : MonoBehaviour, ICardDealPath
    {
        [Header("引用（为空时按场景自动找）")]
        [Tooltip("桌面网格：路线按它的格子走。为空时找场景里任意一个 CardGridSnap。")]
        [SerializeField] private CardGridSnap grid;

        [Tooltip("桌面主控：来源卡位置和桌面中心都从它来。为空时找场景里任意一个 TableInteraction。")]
        [SerializeField] private TableInteraction table;

        [Header("路线")]
        [Tooltip("来源卡还在桌上时，第一张新卡离它隔几格（1 = 紧挨着来源卡）。来源卡已被消耗/销毁时忽略这个值，直接从来源格开始发；目标格被占时会沿方向继续往后延")]
        [SerializeField, Min(0)] private int startOffsetCells = 1;

        [Tooltip("来源正好和中心同一列（没有左右之分）时的方向：X 为负 = 正左，X 为正 = 正右；Y 分量不使用")]
        [SerializeField] private Vector2 fallbackDirection = new Vector2(-1f, 1f);

        /// <summary>这条路线已经占住的格子（牌可能还在飞）。跨批保留，避免不同批次的落点打架。</summary>
        private readonly HashSet<Vector2Int> _claimed = new HashSet<Vector2Int>();

        private bool _batchOpen;
        private bool _hasSource;
        private bool _warnedMissingGrid;

        private Vector2Int _startCell;
        private Vector2Int _step;

        /// <summary>这批第一张卡离起点格几格（来源还在桌上时避开它，不在时从起点格开始）。</summary>
        private int _startDistance = 1;

        /// <summary>来源卡位置对应的格子（世界 XZ，Y 不用）。</summary>
        public Vector2Int StartCell => _startCell;

        /// <summary>这批的走向（格子坐标：X 往 +X 列，Y 往 -Z 行）。</summary>
        public Vector2Int Step => _step;

        public void BeginBatch(
            string sourceCardId,
            Vector3 sourcePosition,
            Vector3 areaCenter,
            bool sourceStillOnTable)
        {
            _batchOpen = true;
            _hasSource = !string.IsNullOrEmpty(sourceCardId);
            _startDistance = sourceStillOnTable ? Mathf.Max(1, startOffsetCells) : 0;

            CardGridSnap targetGrid = ResolveGrid();
            if (targetGrid == null)
            {
                _step = FallbackStep();
                _startCell = Vector2Int.zero;
                return;
            }

            // 没有来源时，起点就是桌面中心的格子。
            Vector3 anchor = _hasSource ? sourcePosition : areaCenter;
            _startCell = targetGrid.WorldToCell(anchor);
            _step = ResolveStep(anchor, areaCenter);
        }

        public bool TryGetTarget(int index, out Vector3 target)
        {
            target = Vector3.zero;

            CardGridSnap targetGrid = ResolveGrid();
            if (!_batchOpen || targetGrid == null)
            {
                return false;
            }

            // 沿方向一格一格往外排；序号只在本批内递增，所以换批会从头数。
            int distance = _startDistance + Mathf.Max(0, index);

            // 目标格已经有牌（或已经被这批前面的牌占住）时，就沿同一个方向往后延一格，
            // 一直延到空格为止；延到桌子外面还没找到，就返回 false 让调用方兜底。
            int maxScan = targetGrid.Columns + targetGrid.Rows;
            for (int i = 0; i < maxScan; i++)
            {
                int step = distance + i;
                var candidate = new Vector2Int(
                    _startCell.x + _step.x * step,
                    _startCell.y + _step.y * step);

                if (candidate.x < 0 || candidate.y < 0
                    || candidate.x >= targetGrid.Columns || candidate.y >= targetGrid.Rows)
                {
                    return false;
                }

                if (_claimed.Contains(candidate) || !targetGrid.IsCellFree(candidate))
                {
                    continue;
                }

                _claimed.Add(candidate);
                target = targetGrid.CellCenterWorld(candidate);
                return true;
            }

            return false;
        }

        public void EndBatch()
        {
            _batchOpen = false;
        }

        public void ClearClaims()
        {
            _claimed.Clear();
        }

        /// <summary>
        /// 从来源卡 **背离桌面中心** 的方向，只取正左 / 正右：
        /// 来源在中心左边就往左发，在右边就往右发。
        /// </summary>
        private Vector2Int ResolveStep(Vector3 from, Vector3 to)
        {
            float dx = from.x - to.x;

            // 网格列号往 +X 长，所以世界 +X 对应列号 +1。
            if (dx > 0.0001f)
            {
                return new Vector2Int(1, 0);
            }

            if (dx < -0.0001f)
            {
                return new Vector2Int(-1, 0);
            }

            // 来源正好在中心列：没有左右之分，用备用方向。
            return FallbackStep();
        }

        /// <summary>来源正好在中心列时的走向：只取正左 / 正右。</summary>
        private Vector2Int FallbackStep()
        {
            float x = fallbackDirection.x;
            if (Mathf.Abs(x) < 0.0001f)
            {
                x = -1f;
            }

            return new Vector2Int(x > 0f ? 1 : -1, 0);
        }

        private CardGridSnap ResolveGrid()
        {
            if (grid == null)
            {
                grid = FindAnyObjectByType<CardGridSnap>(FindObjectsInactive.Include);
            }

            if (grid == null && !_warnedMissingGrid)
            {
                _warnedMissingGrid = true;
                Debug.LogWarning("[发牌路线] 场景里没有 CardGridSnap，发牌会用旧行为。", this);
            }

            return grid;
        }

        /// <summary>桌面主控（编辑器里画路线预览时用）。</summary>
        public TableInteraction Table
        {
            get
            {
                if (table == null)
                {
                    table = FindAnyObjectByType<TableInteraction>(FindObjectsInactive.Include);
                }

                return table;
            }
        }

        private void OnDrawGizmosSelected()
        {
            CardGridSnap targetGrid = grid;
            if (targetGrid == null)
            {
                targetGrid = FindAnyObjectByType<CardGridSnap>(FindObjectsInactive.Include);
            }

            if (targetGrid == null)
            {
                return;
            }

            // 没跑起来时用备用方向画一条示例路线，方便在 Scene 视图里对格子。
            Vector2Int step = _step == Vector2Int.zero ? FallbackStep() : _step;

            Vector3 center = Table != null
                ? new Vector3(Table.PlayAreaCenter.x, 0f, Table.PlayAreaCenter.y)
                : Vector3.zero;

            // 顺带把网格建出来（编辑模式没有 Awake）
            Vector2Int start = targetGrid.WorldToCell(center);
            if (targetGrid.Columns <= 0 || targetGrid.Rows <= 0)
            {
                return;
            }

            Gizmos.color = new Color(1f, 0.5f, 0.15f, 0.9f);
            Vector3 previous = targetGrid.CellCenterWorld(start);
            for (int i = 0; i < 6; i++)
            {
                int distance = startOffsetCells + i;
                Vector2Int cell = new Vector2Int(
                    start.x + step.x * distance,
                    start.y + step.y * distance);
                cell.x = Mathf.Clamp(cell.x, 0, targetGrid.Columns - 1);
                cell.y = Mathf.Clamp(cell.y, 0, targetGrid.Rows - 1);

                Vector3 point = targetGrid.CellCenterWorld(cell) + Vector3.up * 0.03f;
                Gizmos.DrawLine(previous + Vector3.up * 0.03f, point);
                Gizmos.DrawWireSphere(point, 0.03f);
                previous = point;
            }
        }
    }
}
