using UnityEngine;
using UnityEngine.UI;

namespace Spiro.Home
{
    /// <summary>
    /// Draws a polyline as a quad strip inside its own rect. Points are normalized (0..1 of the rect),
    /// so the line follows any layout resize. Joins/caps are left to the dots the caller puts on top.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public class UILineGraphic : MaskableGraphic
    {
        [SerializeField] private float thickness = 8f;

        private Vector2[] _points = System.Array.Empty<Vector2>();

        public float Thickness
        {
            get => thickness;
            set { thickness = value; SetVerticesDirty(); }
        }

        public void SetPoints(Vector2[] normalizedPoints)
        {
            _points = normalizedPoints ?? System.Array.Empty<Vector2>();
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (_points.Length < 2) return;

            var rect = GetPixelAdjustedRect();
            var half = thickness * 0.5f;
            for (var i = 0; i < _points.Length - 1; i++)
            {
                var a = ToLocal(rect, _points[i]);
                var b = ToLocal(rect, _points[i + 1]);
                var dir = b - a;
                if (dir.sqrMagnitude < 0.0001f) continue;

                var normal = new Vector2(-dir.y, dir.x).normalized * half;
                var start = vh.currentVertCount;
                AddVert(vh, a - normal);
                AddVert(vh, a + normal);
                AddVert(vh, b + normal);
                AddVert(vh, b - normal);
                vh.AddTriangle(start, start + 1, start + 2);
                vh.AddTriangle(start + 2, start + 3, start);
            }
        }

        private void AddVert(VertexHelper vh, Vector2 pos) => vh.AddVert(pos, color, Vector2.zero);

        private static Vector2 ToLocal(Rect rect, Vector2 normalized)
            => new Vector2(rect.x + rect.width * normalized.x, rect.y + rect.height * normalized.y);
    }
}
