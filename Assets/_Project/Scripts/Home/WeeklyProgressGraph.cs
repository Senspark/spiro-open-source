using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Spiro.Localization;
using Spiro.Shared;
using Utilities;

namespace Spiro.Home
{
    /// <summary>
    /// "Weekly Progress Zenpoint" line graph shown on ProfileScene under the follow button, only while
    /// another user's profile is open. Fully self-contained: put an empty object with this component
    /// under the layout parent (it adds its own LayoutElement) and it
    ///   • reads the viewed user from GameNavigationService.ProfileSceneTargetGuestName on every enable
    ///     (null = own profile → stays hidden),
    ///   • fetches that user's friend_profile.weekly_progress and the player's my_daily_zenpoint,
    ///   • builds its whole UI from code and hides itself when neither the viewed user nor the player
    ///     earned anything in the last 7 days, the profile request failed, or the own profile is open.
    /// Nothing in PopupProfile references it, so the object can be removed from / re-added to the prefab.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform), typeof(LayoutElement))]
    public class WeeklyProgressGraph : MonoBehaviour
    {
        private const string TitleKey = "weekly_progress_zenpoint";
        private const string YouKey   = "you";
        // Indexed by (int)DayOfWeek.
        private static readonly string[] WeekdayKeys = { "sun", "mon", "tue", "wed", "thu", "fri", "sat" };

        // Plot-area margins inside the panel (px at the 1080 reference width).
        private const float PlotLeft = 150f, PlotRight = 50f, PlotTop = 150f, PlotBottom = 240f;
        // Horizontal inset of the first/last point inside the plot (fraction of its width).
        private const float PointInset = 0.03f;
        private const float LegendRowHeight = 64f;
        // Width of the legend total's number slot; the coin sits just right of it.
        private const float LegendTotalWidth = 120f;

        [Header("Layout")]
        [SerializeField] private float preferredHeight = 640f;

        [Header("Colors")]
        [SerializeField] private Color panelColor  = new Color32(0x2B, 0x49, 0x93, 0xFF);
        [SerializeField] private Color textColor   = new Color32(0xC4, 0xC6, 0xD0, 0xFF);
        [SerializeField] private Color gridColor   = new Color32(0xC4, 0xC6, 0xD0, 0xFF);
        [SerializeField] private Color viewedColor = new Color32(0x00, 0xFA, 0x7D, 0xFF);
        [SerializeField] private Color ownColor    = new Color32(0xD9, 0xD9, 0xD9, 0xFF);

        [Header("Optional assets (falls back to generated shapes / sibling font)")]
        [SerializeField] private Sprite panelSprite;
        [SerializeField] private Sprite coinSprite;
        [SerializeField] private TMP_FontAsset font;

        private class Series
        {
            public UILineGraphic Line;
            public Image[] Dots;
            public Image LegendDot;
            public TMP_Text Name;
            public TMP_Text Total;
            public GameObject Row;
        }

        private GameObject _container;
        private RectTransform _plot;
        private TMP_Text[] _axisLabels;
        private RectTransform[] _gridLines;
        private TMP_Text[] _dayLabels;
        private Series _viewed;
        private Series _own;
        private int _version;
        private bool _built;

        private static Sprite _circleSprite;
        private static Sprite _roundedSprite;

        // ── Lifecycle ───────────────────────────────────────────────────────────

        private void Awake() => BuildUi();

        private void OnEnable()
        {
            SetVisible(false);
            _ = LoadAsync();
        }

        private void OnDisable()
        {
            _version++;          // drops any response still in flight
            SetVisible(false);
        }

        private async Task LoadAsync()
        {
            var version = ++_version;
            var target = GameNavigationService.Instance?.ProfileSceneTargetGuestName;
            if (string.IsNullOrEmpty(target) || ServerApiCall.Instance == null) return;

            var viewedTask = ServerApiCall.Instance.GetUserProfile(target);
            var ownTask    = ServerApiCall.Instance.GetMyDailyZenpoint();
            await Task.WhenAll(viewedTask, ownTask);

            if (version != _version || !isActiveAndEnabled) return;

            var viewedResp = viewedTask.Result;
            if (!viewedResp.Success || viewedResp.Data == null)
            {
                LogManager.LogWarning($"[WeeklyProgressGraph] GetUserProfile({target}) failed: {viewedResp.Error?.Code} – {viewedResp.Error?.Message}");
                return;
            }

            var ownResp = ownTask.Result;
            if (!ownResp.Success)
                LogManager.LogWarning($"[WeeklyProgressGraph] GetMyDailyZenpoint failed: {ownResp.Error?.Code} – {ownResp.Error?.Message}");

            Render(viewedResp.Data, ownResp.Success ? ownResp.Data?.WeeklyProgress : null);
        }

        // ── Render ──────────────────────────────────────────────────────────────

        private void Render(UserProfileResult profile, List<DailyZenPoint> ownWeekRaw)
        {
            var viewedWeek = WeeklyProgressMath.LastWeek(profile.WeeklyProgress);
            var ownWeek = WeeklyProgressMath.LastWeek(ownWeekRaw);
            // Nothing to draw: neither the viewed user nor the player earned anything in the last 7 days.
            if (WeeklyProgressMath.Total(viewedWeek) <= 0 && WeeklyProgressMath.Total(ownWeek) <= 0)
            {
                LogManager.Log($"[WeeklyProgressGraph] Hidden: neither {profile.GuestName} nor the player earned Zen Point in the last 7 days.");
                return;
            }

            // Day columns follow the viewed user's dates; the player's when the profile has none.
            var week = viewedWeek ?? ownWeek;
            var days = week.Count;
            var viewedValues = WeeklyProgressMath.AlignTo(week, viewedWeek);
            var ownValues = ownWeek != null ? WeeklyProgressMath.AlignTo(week, ownWeek) : null;

            var max = 1;
            for (var i = 0; i < days; i++)
            {
                max = Mathf.Max(max, viewedValues[i]);
                if (ownValues != null) max = Mathf.Max(max, ownValues[i]);
            }

            ApplyAxis(max);
            ApplyDayLabels(week);
            ApplySeries(_viewed, viewedValues, max, days);
            ApplySeries(_own, ownValues, max, days);

            _viewed.Name.text = Helpers.TruncateName(profile.UserName ?? profile.GuestName ?? "");
            // Legend totals = sum of the points plotted above, not the users' all-time Zen Point.
            _viewed.Total.text = WeeklyProgressMath.Sum(viewedValues).ToString();
            if (ownValues != null) _own.Total.text = WeeklyProgressMath.Sum(ownValues).ToString();

            SetVisible(true);
        }

        private void ApplyAxis(int max)
        {
            var labels = WeeklyProgressMath.AxisLabels(max);
            for (var i = 0; i < _axisLabels.Length; i++)
            {
                _axisLabels[i].text = labels[i].ToString();
                // Middle labels are rounded, so place each row at its label's value (same scale as
                // the dots) rather than evenly — otherwise a point equal to a label misses its line.
                var y = WeeklyProgressMath.AxisRowY(labels, i);
                var line = _gridLines[i];
                line.anchorMin = new Vector2(0f, y);
                line.anchorMax = new Vector2(1f, y);
                var labelRt = _axisLabels[i].rectTransform;
                labelRt.anchorMin = labelRt.anchorMax = new Vector2(0f, y);
            }
        }

        private void ApplyDayLabels(List<DailyZenPoint> week)
        {
            var today = DateTime.UtcNow.Date;
            for (var i = 0; i < _dayLabels.Length; i++)
            {
                var visible = i < week.Count;
                _dayLabels[i].gameObject.SetActive(visible);
                if (!visible) continue;

                // Malformed date → fall back to counting back from today (last entry = today).
                var date = WeeklyProgressMath.TryParseDate(week[i].Date, out var parsed)
                    ? parsed
                    : today.AddDays(i - (week.Count - 1));
                LocalizedText.GetOrAdd(_dayLabels[i]).SetText(WeekdayKeys[(int)date.DayOfWeek]);
            }
        }

        private void ApplySeries(Series s, int[] values, int max, int days)
        {
            var hasData = values != null;
            s.Row.SetActive(hasData);
            s.Line.gameObject.SetActive(hasData);
            for (var i = 0; i < s.Dots.Length; i++)
                s.Dots[i].gameObject.SetActive(hasData && i < days);
            if (!hasData) return;

            var points = new Vector2[days];
            for (var i = 0; i < days; i++)
            {
                points[i] = new Vector2(PointX(i, days), values[i] / (float)max);
                var rt = s.Dots[i].rectTransform;
                rt.anchorMin = rt.anchorMax = points[i];
                rt.anchoredPosition = Vector2.zero;
            }
            s.Line.SetPoints(points);
        }

        private static float PointX(int index, int count)
            => count <= 1 ? 0.5f : PointInset + (1f - 2f * PointInset) * index / (count - 1);

        private void SetVisible(bool visible)
        {
            if (!_built) return;
            _container.SetActive(visible);
            // A hidden graph must not leave a gap in the parent's vertical layout.
            GetComponent<LayoutElement>().ignoreLayout = !visible;
        }

        // ── UI construction ─────────────────────────────────────────────────────

        private void BuildUi()
        {
            if (_built) return;

            var layout = GetComponent<LayoutElement>();
            layout.preferredHeight = preferredHeight;
            layout.flexibleHeight = 0;

            if (font == null) font = FindSiblingFont();

            _container = NewRect("Container", transform).gameObject;
            var containerRt = (RectTransform)_container.transform;
            Stretch(containerRt);

            var bg = _container.AddComponent<Image>();
            bg.sprite = panelSprite != null ? panelSprite : RoundedSprite();
            bg.type = Image.Type.Sliced;
            bg.color = panelColor;
            bg.raycastTarget = false;

            var title = NewText("Title", containerRt, 44f, textColor, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            var titleRt = title.rectTransform;
            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.anchoredPosition = new Vector2(0f, -32f);
            titleRt.sizeDelta = new Vector2(-80f, 80f);
            LocalizedText.GetOrAdd(title).SetText(TitleKey);

            _plot = NewRect("Plot", containerRt);
            _plot.anchorMin = Vector2.zero;
            _plot.anchorMax = Vector2.one;
            _plot.offsetMin = new Vector2(PlotLeft, PlotBottom);
            _plot.offsetMax = new Vector2(-PlotRight, -PlotTop);

            BuildGrid();
            BuildDayLabels();

            _own    = BuildSeries("Own", ownColor, 16f);
            _viewed = BuildSeries("Viewed", viewedColor, 18f);
            BuildLegendRow(_viewed, containerRt, viewedColor, row: 0);
            BuildLegendRow(_own, containerRt, ownColor, row: 1);
            LocalizedText.GetOrAdd(_own.Name).SetText(YouKey);

            _built = true;
        }

        private void BuildGrid()
        {
            _axisLabels = new TMP_Text[WeeklyProgressMath.RowCount];
            _gridLines = new RectTransform[WeeklyProgressMath.RowCount];
            for (var i = 0; i < WeeklyProgressMath.RowCount; i++)
            {
                // Evenly spaced until ApplyAxis moves each row to its label's value.
                var y = i / (float)(WeeklyProgressMath.RowCount - 1);

                var line = NewRect("Grid" + i, _plot);
                _gridLines[i] = line;
                line.anchorMin = new Vector2(0f, y);
                line.anchorMax = new Vector2(1f, y);
                line.sizeDelta = new Vector2(0f, 4f);
                var img = line.gameObject.AddComponent<Image>();
                img.color = gridColor;
                img.raycastTarget = false;

                var label = NewText("AxisLabel" + i, _plot, 40f, textColor, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                var rt = label.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0f, y);
                rt.pivot = new Vector2(1f, 0.5f);
                rt.anchoredPosition = new Vector2(-20f, 0f);
                rt.sizeDelta = new Vector2(PlotLeft - 40f, 56f);
                _axisLabels[i] = label;
            }
        }

        private void BuildDayLabels()
        {
            _dayLabels = new TMP_Text[WeeklyProgressMath.DayCount];
            for (var i = 0; i < _dayLabels.Length; i++)
            {
                var label = NewText("Day" + i, _plot, 38f, textColor, TextAlignmentOptions.Top, FontStyles.Bold);
                var rt = label.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(PointX(i, _dayLabels.Length), 0f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -22f);
                rt.sizeDelta = new Vector2(120f, 56f);
                _dayLabels[i] = label;
            }
        }

        private Series BuildSeries(string name, Color color, float dotSize)
        {
            var s = new Series { Dots = new Image[WeeklyProgressMath.DayCount] };

            var lineRt = NewRect(name + "Line", _plot);
            Stretch(lineRt);
            s.Line = lineRt.gameObject.AddComponent<UILineGraphic>();
            s.Line.color = color;
            s.Line.Thickness = 8f;
            s.Line.raycastTarget = false;

            for (var i = 0; i < s.Dots.Length; i++)
            {
                var dot = NewRect(name + "Dot" + i, _plot);
                dot.sizeDelta = new Vector2(dotSize * 2f, dotSize * 2f);
                var img = dot.gameObject.AddComponent<Image>();
                img.sprite = CircleSprite();
                img.color = color;
                img.raycastTarget = false;
                s.Dots[i] = img;
            }
            return s;
        }

        /// <summary>Legend row: color dot, name, then "total [coin]". Row 0 sits above row 1.</summary>
        private void BuildLegendRow(Series s, RectTransform parent, Color color, int row)
        {
            var rowRt = NewRect("Legend" + row, parent);
            rowRt.anchorMin = new Vector2(0f, 0f);
            rowRt.anchorMax = new Vector2(1f, 0f);
            rowRt.pivot = new Vector2(0.5f, 0f);
            rowRt.anchoredPosition = new Vector2(0f, 24f + (1 - row) * (LegendRowHeight + 6f));
            rowRt.sizeDelta = new Vector2(0f, LegendRowHeight);
            s.Row = rowRt.gameObject;

            var dot = NewRect("Dot", rowRt);
            dot.anchorMin = dot.anchorMax = new Vector2(0f, 0.5f);
            dot.anchoredPosition = new Vector2(62f, 0f);
            dot.sizeDelta = new Vector2(40f, 40f);
            s.LegendDot = dot.gameObject.AddComponent<Image>();
            s.LegendDot.sprite = CircleSprite();
            s.LegendDot.color = color;
            s.LegendDot.raycastTarget = false;

            s.Name = NewText("Name", rowRt, 40f, Color.white, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            var nameRt = s.Name.rectTransform;
            nameRt.anchorMin = nameRt.anchorMax = new Vector2(0f, 0.5f);
            nameRt.pivot = new Vector2(0f, 0.5f);
            nameRt.anchoredPosition = new Vector2(104f, 0f);
            nameRt.sizeDelta = new Vector2(400f, LegendRowHeight);

            var group = NewRect("TotalGroup", rowRt);
            group.anchorMin = group.anchorMax = new Vector2(0.5f, 0.5f);
            group.pivot = new Vector2(0f, 0.5f);
            group.anchoredPosition = new Vector2(-20f, 0f);
            group.sizeDelta = new Vector2(300f, LegendRowHeight);

            // Fixed positions (no layout group) so the coin sits at the same x in both rows
            // regardless of digit count; the number is right-aligned against it and grows leftward.
            s.Total = NewText("Total", group, 40f, textColor, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            s.Total.overflowMode = TextOverflowModes.Overflow;
            var totalRt = s.Total.rectTransform;
            totalRt.anchorMin = totalRt.anchorMax = new Vector2(0f, 0.5f);
            totalRt.pivot = new Vector2(1f, 0.5f);
            totalRt.anchoredPosition = new Vector2(LegendTotalWidth, 0f);
            totalRt.sizeDelta = new Vector2(LegendTotalWidth, LegendRowHeight);

            var coin = NewRect("Coin", group);
            coin.anchorMin = coin.anchorMax = new Vector2(0f, 0.5f);
            coin.pivot = new Vector2(0f, 0.5f);
            coin.anchoredPosition = new Vector2(LegendTotalWidth + 14f, 0f);
            coin.sizeDelta = new Vector2(52f, 52f);
            var coinImg = coin.gameObject.AddComponent<Image>();
            coinImg.sprite = coinSprite;
            coinImg.preserveAspect = true;
            coinImg.raycastTarget = false;
            coin.gameObject.SetActive(coinSprite != null);
        }

        // ── Small factories ─────────────────────────────────────────────────────

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        private TMP_Text NewText(string name, Transform parent, float size, Color color,
                                 TextAlignmentOptions alignment, FontStyles style)
        {
            var rt = NewRect(name, parent);
            var text = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.fontSize = size;
            text.fontStyle = style;
            text.color = color;
            text.alignment = alignment;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>Reuse the profile's own font so the graph matches the rest of the scene.</summary>
        private TMP_FontAsset FindSiblingFont()
        {
            var owner = GetComponentInParent<PopupProfile>(true);
            var root = owner != null ? owner.transform : transform.parent;
            var sample = root != null ? root.GetComponentInChildren<TMP_Text>(true) : null;
            return sample != null ? sample.font : null;
        }

        private static Sprite CircleSprite()
        {
            if (_circleSprite != null) return _circleSprite;
            const int size = 64;
            _circleSprite = MakeSprite(size, (x, y) => Coverage(Distance(x, y, size) - (size * 0.5f - 1f)), Vector4.zero, 100f);
            return _circleSprite;
        }

        private static Sprite RoundedSprite()
        {
            if (_roundedSprite != null) return _roundedSprite;
            const int size = 64;
            const float radius = 20f;
            _roundedSprite = MakeSprite(size, (x, y) =>
            {
                // Signed distance to a rounded square: inside corners it is the distance to the corner circle.
                var half = size * 0.5f;
                var qx = Mathf.Abs(x + 0.5f - half) - (half - radius);
                var qy = Mathf.Abs(y + 0.5f - half) - (half - radius);
                var outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
                return Coverage(outside + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius);
            }, new Vector4(22f, 22f, 22f, 22f), 50f);
            return _roundedSprite;
        }

        private static float Distance(int x, int y, int size)
            => new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f).magnitude;

        /// <summary>1 inside the shape, 0 outside, with a 1px antialiased edge (signed distance in px).</summary>
        private static float Coverage(float signedDistance) => Mathf.Clamp01(0.5f - signedDistance);

        private static Sprite MakeSprite(int size, Func<int, int, float> alphaAt, Vector4 border, float pixelsPerUnit)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alphaAt(x, y) * 255f));
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), pixelsPerUnit, 0, SpriteMeshType.FullRect, border);
        }
    }
}
