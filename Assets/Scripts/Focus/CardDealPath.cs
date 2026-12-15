using System.Collections.Generic;
using CoolingGame.Runtime.Presentation;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 发牌路线：新卡从 **屏幕左上角** 的牌堆飞进来（由 TableInteraction 负责起点），
    /// 再飞到网格 **右半侧** 的格子上，并且始终向右（+X）排列。
    /// 从右半侧最左一列开始向右找空格，本行排满后再换到相邻行。
    /// 目标格已经有牌时，沿同一行往后延一格，直到找到空格（桌边为止）。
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

            // 只从网格右半侧 [firstColumn, Columns) 找位置：
            // 先扫锚定行，再交替扫相邻行（下、上、下、上……）；每行从左向右找空格。
            // 这样同一批发出的新卡会向右排列，本行满了才换行。
            for (int rowOffset = 0; rowOffset < targetGrid.Rows; rowOffset++)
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

                    _claimed.Add(candidate);
                    target = targetGrid.CellCenterWorld(candidate);
                    return true;
                }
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
