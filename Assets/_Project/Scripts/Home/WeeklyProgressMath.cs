using System;
using System.Collections.Generic;
using System.Globalization;
using Spiro.Shared;

namespace Spiro.Home
{
    /// <summary>Pure helpers for <see cref="WeeklyProgressGraph"/> (axis labels, series alignment).</summary>
    public static class WeeklyProgressMath
    {
        public const int DayCount = 7;
        public const int RowCount = 4;

        /// <summary>
        /// Y-axis labels bottom → top: 0, two evenly spaced values rounded to a "nice" step, and the
        /// highest value of both series on top. Rounding keeps the labels strictly increasing.
        /// </summary>
        public static int[] AxisLabels(int max)
        {
            max = Math.Max(1, max);
            var labels = new int[RowCount];
            var step = max >= 15 ? 5 : 1;
            for (var i = 1; i < RowCount - 1; i++)
            {
                var v = (int)Math.Round(max * (double)i / (RowCount - 1) / step) * step;
                labels[i] = Math.Min(Math.Max(v, labels[i - 1] + 1), max);
            }
            labels[RowCount - 1] = max;
            return labels;
        }

        /// <summary>
        /// Normalized height (0..1) of axis row <paramref name="row"/> — its label's value over the top
        /// label, i.e. the same scale the points use (value / max), so a point equal to a label sits on its line.
        /// </summary>
        public static float AxisRowY(int[] labels, int row)
            => labels[row] / (float)labels[labels.Length - 1];

        /// <summary>Server "YYYY-MM-DD" (UTC) → date; false when malformed.</summary>
        public static bool TryParseDate(string date, out DateTime result)
            => DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out result);

        /// <summary>The last <see cref="DayCount"/> entries (oldest first); null when the list is missing or empty.</summary>
        public static List<DailyZenPoint> LastWeek(List<DailyZenPoint> source)
        {
            if (source == null || source.Count == 0) return null;
            var skip = Math.Max(0, source.Count - DayCount);
            return source.GetRange(skip, source.Count - skip);
        }

        /// <summary>
        /// <paramref name="series"/>'s zen points laid on <paramref name="week"/>'s dates (0 for a day the
        /// series lacks, or for every day when it is null; negatives clamped). The week itself maps index by
        /// index, so its entries count even without a date.
        /// </summary>
        public static int[] AlignTo(List<DailyZenPoint> week, List<DailyZenPoint> series)
        {
            var values = new int[week.Count];
            if (series == null) return values;
            if (ReferenceEquals(series, week))
            {
                for (var i = 0; i < week.Count; i++) values[i] = Math.Max(0, week[i]?.ZenPoint ?? 0);
                return values;
            }

            var byDate = new Dictionary<string, int>();
            foreach (var d in series) if (d?.Date != null) byDate[d.Date] = d.ZenPoint;
            for (var i = 0; i < week.Count; i++)
                values[i] = week[i]?.Date != null && byDate.TryGetValue(week[i].Date, out var v) ? Math.Max(0, v) : 0;
            return values;
        }

        public static int Sum(int[] values)
        {
            var total = 0;
            if (values != null)
                foreach (var v in values) total += v;
            return total;
        }

        public static int Total(List<DailyZenPoint> week)
        {
            var total = 0;
            if (week != null)
                foreach (var d in week) if (d != null) total += Math.Max(0, d.ZenPoint);
            return total;
        }
    }
}
