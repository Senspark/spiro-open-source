using UnityEngine;
using UnityEngine.UI;

namespace Spiro.Shared
{
    /// <summary>
    /// Attach alongside a <see cref="GridLayoutGroup"/>. On enable, computes the layout group's
    /// cellSize so the grid's fixed axis (columns or rows, per GridLayoutGroup.constraint) exactly
    /// fills this RectTransform's current width/height, instead of relying on a hand-tuned constant
    /// cell size that breaks when the container is resized for different screens.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    [RequireComponent(typeof(GridLayoutGroup))]
    public class GridAutoScale : MonoBehaviour
    {
        [Tooltip("Width:Height ratio of each cell, e.g. (1,1) for square, (3,4) for a 3x4 cell. Used for the axis that isn't driven by the fixed column/row count, unless fitCrossAxisToChildren is enabled.")]
        public Vector2Int cellRatio = new Vector2Int(1, 1);

        [Tooltip("If true, also fit the cross axis (rows for FixedColumnCount, columns for FixedRowCount) to the container using the active child count, instead of using cellRatio.")]
        public bool fitCrossAxisToChildren = false;

        private RectTransform _rectTransform;
        private GridLayoutGroup _grid;

        private void OnValidate()
        {
            cellRatio.x = Mathf.Max(1, cellRatio.x);
            cellRatio.y = Mathf.Max(1, cellRatio.y);
        }

        private void OnEnable()
        {
            _rectTransform = transform as RectTransform;
            _grid = GetComponent<GridLayoutGroup>();
            Recalculate();
        }

        public void Recalculate()
        {
            if (_grid == null || _rectTransform == null)
                return;

            var rect = _rectTransform.rect;
            float availableWidth = rect.width - _grid.padding.left - _grid.padding.right;
            float availableHeight = rect.height - _grid.padding.top - _grid.padding.bottom;

            if (availableWidth <= 0f || availableHeight <= 0f)
            {
                LogManager.LogWarning($"[GridAutoScale] '{name}': container size is zero, skipping recalculation.");
                return;
            }

            switch (_grid.constraint)
            {
                case GridLayoutGroup.Constraint.FixedColumnCount:
                    ApplyFixedColumns(availableWidth, availableHeight);
                    break;
                case GridLayoutGroup.Constraint.FixedRowCount:
                    ApplyFixedRows(availableWidth, availableHeight);
                    break;
                default:
                    LogManager.LogWarning($"[GridAutoScale] '{name}': constraint must be FixedColumnCount or FixedRowCount to auto-scale.");
                    break;
            }
        }

        private void ApplyFixedColumns(float availableWidth, float availableHeight)
        {
            int columns = Mathf.Max(1, _grid.constraintCount);
            int rows = Mathf.Max(1, Mathf.CeilToInt(GetActiveChildCount() / (float)columns));

            float cellWidth;
            float cellHeight;

            if (fitCrossAxisToChildren)
            {
                cellWidth = (availableWidth - _grid.spacing.x * (columns - 1)) / columns;
                cellHeight = (availableHeight - _grid.spacing.y * (rows - 1)) / rows;
            }
            else
            {
                // Fit cellRatio into both axes (like a "contain" fit) so rows never overflow availableHeight.
                float widthBasedCellWidth = (availableWidth - _grid.spacing.x * (columns - 1)) / columns;
                float widthBasedCellHeight = widthBasedCellWidth * cellRatio.y / cellRatio.x;
                float widthBasedTotalHeight = rows * widthBasedCellHeight + _grid.spacing.y * (rows - 1);

                if (widthBasedTotalHeight <= availableHeight)
                {
                    cellWidth = widthBasedCellWidth;
                    cellHeight = widthBasedCellHeight;
                }
                else
                {
                    cellHeight = (availableHeight - _grid.spacing.y * (rows - 1)) / rows;
                    cellWidth = cellHeight * cellRatio.x / cellRatio.y;
                }
            }

            _grid.cellSize = new Vector2(Mathf.Max(0f, cellWidth), Mathf.Max(0f, cellHeight));
        }

        private void ApplyFixedRows(float availableWidth, float availableHeight)
        {
            int rows = Mathf.Max(1, _grid.constraintCount);
            int columns = Mathf.Max(1, Mathf.CeilToInt(GetActiveChildCount() / (float)rows));

            float cellWidth;
            float cellHeight;

            if (fitCrossAxisToChildren)
            {
                cellHeight = (availableHeight - _grid.spacing.y * (rows - 1)) / rows;
                cellWidth = (availableWidth - _grid.spacing.x * (columns - 1)) / columns;
            }
            else
            {
                // Fit cellRatio into both axes (like a "contain" fit) so columns never overflow availableWidth.
                float heightBasedCellHeight = (availableHeight - _grid.spacing.y * (rows - 1)) / rows;
                float heightBasedCellWidth = heightBasedCellHeight * cellRatio.x / cellRatio.y;
                float heightBasedTotalWidth = columns * heightBasedCellWidth + _grid.spacing.x * (columns - 1);

                if (heightBasedTotalWidth <= availableWidth)
                {
                    cellHeight = heightBasedCellHeight;
                    cellWidth = heightBasedCellWidth;
                }
                else
                {
                    cellWidth = (availableWidth - _grid.spacing.x * (columns - 1)) / columns;
                    cellHeight = cellWidth * cellRatio.y / cellRatio.x;
                }
            }

            _grid.cellSize = new Vector2(Mathf.Max(0f, cellWidth), Mathf.Max(0f, cellHeight));
        }

        private int GetActiveChildCount()
        {
            int count = 0;
            for (int i = 0; i < transform.childCount; i++)
            {
                if (transform.GetChild(i).gameObject.activeSelf)
                    count++;
            }
            return count;
        }
    }
}
