# GridAutoScale

`Assets/Unity/Script/Shared/GridAutoScale.cs`

## What it does

Sizes a `GridLayoutGroup`'s `cellSize` to fit the container it lives on, instead of relying on a fixed cell size set in the Inspector that only looks right for one screen/resolution.

On `OnEnable()`, it reads the `RectTransform` of the GameObject it's attached to and computes a cell size so the grid's fixed axis (columns or rows — whichever `GridLayoutGroup.constraint` is set to) exactly fills the available width/height, accounting for `padding` and `spacing`.

## How it works

- Requires `RectTransform` and `GridLayoutGroup` on the same GameObject.
- Reads `_grid.constraint`:
  - `FixedColumnCount` → computes `cellWidth` from the container width, column count, and horizontal spacing.
  - `FixedRowCount` → computes `cellHeight` from the container height, row count, and vertical spacing.
- The cross axis (the one not driven by the fixed count) is determined by:
  - `cellRatio` — a `Vector2Int` (W:H) set in the Inspector, e.g. `(1,1)` for square cells or `(3,4)` for a 3x4 cell.
    To avoid overflowing the container, it first tries sizing the cell from the fixed axis (columns/rows) and checks whether the resulting grid (using the active child count to compute the needed row/column count) still fits the cross axis. If it doesn't, it instead sizes the cell from the cross axis and derives the fixed axis from the ratio — a "contain" fit, same idea as scaling an image to fit a box while preserving aspect ratio. The cell size never exceeds either `availableWidth` or `availableHeight`.
  - `fitCrossAxisToChildren = true`, which instead counts active children, derives the row/column count needed, and fits that axis to the container too (cells may become non-square but fully fill both dimensions, ignoring `cellRatio`).
- If the container's measured width/height is `0` (e.g. not yet laid out), it logs a warning via `LogManager` and skips recalculation rather than producing a degenerate cell size.

## Usage

1. Add a `GridLayoutGroup` to a UI GameObject and set its `Constraint` to either `Fixed Column Count` or `Fixed Row Count` with the desired count.
2. Add `GridAutoScale` to the same GameObject.
3. Set `cellRatio` (e.g. `1,1` for square or `3,4` for a 3x4 ratio) — or enable `fitCrossAxisToChildren` — in the Inspector.
4. The cell size recalculates automatically every time the GameObject is enabled. Call `Recalculate()` manually if the container is resized at runtime while already active (e.g. after an orientation change or a `ContentSizeFitter` update).

## Notes

- Only `FixedColumnCount` and `FixedRowCount` constraints are supported — `Flexible` is not, since there's no fixed axis to scale against.
- This script does not edit any prefab; it must be added to a GameObject in the Unity Editor (Inspector → Add Component) alongside the existing `GridLayoutGroup`.
