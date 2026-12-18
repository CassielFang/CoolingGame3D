using System.Collections.Generic;
using CoolingGame.Runtime.Presentation;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 发牌路线：新卡从 **屏幕左上角** 的牌堆飞进来（由 TableInteraction 负责起点），
    /// 再飞到网格 **右半侧** 的格子上，并且始终向右（+X）排列。
    /// 同等条件下从右半侧最左一列开始向右排，快要盖住旧牌时优先换行。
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

        /// <summary>这条路线已经占住的格子（牌可能还在飞）。跨批保留，避免不同批次的落点打架。</summary>
        private readonly HashSet<Vector2Int> _claimed = new HashSet<Vector2Int>();
        private readonly List<Vector2> _grips = new List<Vector2>();
        private readonly List<int> _ends = new List<int>();
        private readonly List<Vector2> _centers = new List<Vector2>();

        private bool _batchOpen;
        private bool _warnedMissingGrid;

        private Vector2Int _startCell;
        private Vector2Int _step;
        private int _firstColumn;
        private int _anchorRow;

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
            bool hasSource = !string.IsNullOrEmpty(sourceCardId);

            CardGridSnap targetGrid = ResolveGrid();
            if (targetGrid == null)
            {
                _step = new Vector2Int(1, 0);
                _startCell = Vector2Int.zero;
                _firstColumn = 0;
                _anchorRow = 0;
                return;
            }

            // 新卡统一从网格右半侧发：起点取右半侧最左一列，
            // 行优先沿用来源卡所在行，没有来源时用桌面中心行。
            Vector3 anchor = hasSource ? sourcePosition : areaCenter;
            Vector2Int anchorCell = targetGrid.WorldToCell(anchor);
            _firstColumn = Mathf.Clamp((targetGrid.Columns + 1) / 2, 0, targetGrid.Columns - 1);
            _anchorRow = Mathf.Clamp(anchorCell.y, 0, targetGrid.Rows - 1);
            _startCell = new Vector2Int(_firstColumn, _anchorRow);
            _step = new Vector2Int(1, 0);
        }

        public bool TryGetTarget(int index, out Vector3 target)
        {
            target = Vector3.zero;

            CardGridSnap targetGrid = ResolveGrid();
            if (!_batchOpen || targetGrid == null)
            {
                return false;
            }

            CollectGrips(targetGrid);
            int bestCost = int.MaxValue;
            Vector2Int best = default;
            // 锚点靠近桌边时也要遍历到另一边，不能提前退回中心堆叠。
            for (int rowOffset = 0; rowOffset < 2 * targetGrid.Rows - 1; rowOffset++)
            {
                int row = _anchorRow + ((rowOffset & 1) == 0 ? rowOffset / 2 : -(rowOffset + 1) / 2);
                if (row < 0 || row >= targetGrid.Rows)
                {
                    continue;
                }

                for (int column = _firstColumn; column < targetGrid.Columns; column++)
                {
                    var candidate = new Vector2Int(column, row);
                    if (_claimed.Contains(candidate) || !targetGrid.IsCellFree(candidate))
                    {
                        continue;
                    }

                    Vector3 center = targetGrid.CellCenterWorld(candidate);
                    int cost = CoverCost(targetGrid, center);
                    if (cost >= bestCost) continue;
                    best = candidate;
                    bestCost = cost;
                    target = center;
                    if (cost == 0) break;
                }
                if (bestCost == 0) break;
            }

            if (bestCost == int.MaxValue) return false;
            _claimed.Add(best);
            return true;
        }

        // 只在发牌时检查旧牌的四个象限。半格错开时，通常还能抓住整条左边或右边。
        // 只保护当前能点到的部分，不重排玩家手动叠好的牌。
        private void CollectGrips(CardGridSnap g)
        {
            _grips.Clear();
            _ends.Clear();
            _centers.Clear();
            if (Table == null) return;
            foreach (CardView card in table.CardViews)
            {
                if (card == null || !card.gameObject.activeInHierarchy ||
                    !card.TryGetComponent(out Collider collider) || !collider.enabled) continue;

                Vector3 center = card.transform.position;
                _centers.Add(new Vector2(center.x, center.z));
                int start = _grips.Count;
                for (int x = -1; x <= 1; x += 2)
                for (int z = -1; z <= 1; z += 2)
                {
                    var point = new Vector3(center.x + x * g.CardWidth * 0.25f, center.y,
                                            center.z + z * g.CardHeight * 0.25f);
                    if (CardView.Pick(new Ray(point + Vector3.up, Vector3.down), 2f) == card)
                        _grips.Add(new Vector2(point.x, point.z));
                }
                if (_grips.Count > start) _ends.Add(_grips.Count);
            }
        }

        private int CoverCost(CardGridSnap g, Vector3 center)
        {
            float halfW = g.CardWidth * 0.5f, halfH = g.CardHeight * 0.5f;
            // 同行可像手里的牌一样错开铺放。相邻两排尽量留足一张牌的高度，
            // 否则中间的牌在上下两排翻面后可能只剩一条缝。
            int cost = 0;
            bool nearLeft = false, nearRight = false, farLeft = false, farRight = false;
            foreach (Vector2 p in _centers)
            {
                float dz = Mathf.Abs(p.y - center.z);
                float dx = p.x - center.x;
                if (dz < g.CellHeight * 0.5f)
                {
                    // 连续三个半格会让中间牌在两侧翻起后被夹住，优先隔一格再发。
                    int offset = Mathf.RoundToInt(dx / g.CellWidth);
                    nearLeft |= offset == -1;
                    nearRight |= offset == 1;
                    farLeft |= offset == -2;
                    farRight |= offset == 2;
                }
                else if (dz < g.CardHeight - 0.001f && Mathf.Abs(dx) < g.CardWidth - 0.001f)
                    cost = 1;
            }
            if (g.CellWidth * 2 <= g.CardWidth + 0.001f &&
                ((nearLeft && nearRight) || (nearLeft && farLeft) || (nearRight && farRight)))
                cost += 3;
            if (table != null)
            {
                Vector2 distance = new Vector2(center.x, center.z) - table.PlayAreaCenter;
                Vector2 limit = table.PlayAreaSize * 0.5f;
                if (Mathf.Abs(distance.x) + halfW > limit.x + 0.001f ||
                    Mathf.Abs(distance.y) + halfH > limit.y + 0.001f) cost += 2;
            }

            int start = 0;
            foreach (int end in _ends)
            {
                int left = 0;
                for (int i = start; i < end; i++)
                {
                    Vector2 p = _grips[i];
                    if (Mathf.Abs(p.x - center.x) > halfW || Mathf.Abs(p.y - center.z) > halfH)
                        left++;
                }
                // 整张盖住最差；其次是把原来的一条边压到只剩一个角。
                if (left == 0) cost += 8 * (_ends.Count + 1);
                else if (left == 1 && end - start > 1) cost += 8;
                start = end;
            }
            return cost;
        }

        public void EndBatch()
        {
            _batchOpen = false;
        }

        public void ClearClaims()
        {
            _claimed.Clear();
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

            // 没跑起来时画一条右半侧示例路线，方便在 Scene 视图里对格子。
            if (targetGrid.Columns <= 0 || targetGrid.Rows <= 0)
            {
                return;
            }

            int firstColumn = Mathf.Clamp((targetGrid.Columns + 1) / 2, 0, targetGrid.Columns - 1);
            Vector3 center = Table != null
                ? new Vector3(Table.PlayAreaCenter.x, 0f, Table.PlayAreaCenter.y)
                : Vector3.zero;
            int row = targetGrid.WorldToCell(center).y;
            Vector3 previous = targetGrid.CellCenterWorld(new Vector2Int(firstColumn, row));

            Gizmos.color = new Color(1f, 0.5f, 0.15f, 0.9f);
            for (int column = firstColumn; column < targetGrid.Columns; column++)
            {
                Vector2Int cell = new Vector2Int(column, row);
                Vector3 point = targetGrid.CellCenterWorld(cell) + Vector3.up * 0.03f;
                Gizmos.DrawLine(previous + Vector3.up * 0.03f, point);
                Gizmos.DrawWireSphere(point, 0.03f);
                previous = point;
            }
        }
    }
}
