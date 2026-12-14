using System.Collections.Generic;
using NUnit.Framework;
using Spiro.Home;
using Spiro.Shared;

namespace Spiro.Editor.Tests
{
    /// <summary>EditMode tests for WeeklyProgressMath (Window > General > Test Runner).</summary>
    public class WeeklyProgressMathTests
    {
        [Test]
        public void AxisLabels_StartAtZero_EndAtMax_AndStrictlyIncrease()
        {
            foreach (var max in new[] { 3, 7, 14, 15, 100, 325, 9999 })
            {
                var labels = WeeklyProgressMath.AxisLabels(max);

                Assert.AreEqual(WeeklyProgressMath.RowCount, labels.Length);
                Assert.AreEqual(0, labels[0]);
                Assert.AreEqual(max, labels[labels.Length - 1]);
                for (var i = 1; i < labels.Length; i++)
                    Assert.Greater(labels[i], labels[i - 1], $"max={max}");
            }
        }

        [Test]
        public void AxisLabels_RoundMiddleValuesToFive_ForLargeMax()
        {
            var labels = WeeklyProgressMath.AxisLabels(325);

            Assert.AreEqual(new[] { 0, 110, 215, 325 }, labels);
        }

        [Test]
        public void AxisLabels_TreatsZeroAsOne()
        {
            Assert.AreEqual(1, WeeklyProgressMath.AxisLabels(0)[3]);
        }

        [Test]
        public void AxisRowY_MatchesPointScale_SoPointOnLabelValueSitsOnItsLine()
        {
            foreach (var max in new[] { 3, 4, 7, 14, 15, 100, 325 })
            {
                var labels = WeeklyProgressMath.AxisLabels(max);
                for (var i = 0; i < labels.Length; i++)
                    Assert.AreEqual(labels[i] / (float)max, WeeklyProgressMath.AxisRowY(labels, i), 1e-6f, $"max={max} row={i}");
                Assert.AreEqual(0f, WeeklyProgressMath.AxisRowY(labels, 0));
                Assert.AreEqual(1f, WeeklyProgressMath.AxisRowY(labels, labels.Length - 1));
            }
        }

        [Test]
        public void LastWeek_KeepsNewestSevenEntries()
        {
            var list = new List<DailyZenPoint>();
            for (var i = 0; i < 9; i++) list.Add(new DailyZenPoint { Date = $"2026-10-0{i + 1}", ZenPoint = i });

            var week = WeeklyProgressMath.LastWeek(list);

            Assert.AreEqual(7, week.Count);
            Assert.AreEqual(2, week[0].ZenPoint);
            Assert.AreEqual(8, week[6].ZenPoint);
        }

        [Test]
        public void LastWeek_ReturnsNull_WhenMissingOrEmpty()
        {
            Assert.IsNull(WeeklyProgressMath.LastWeek(null));
            Assert.IsNull(WeeklyProgressMath.LastWeek(new List<DailyZenPoint>()));
        }

        [Test]
        public void Total_SumsZenPoints_IgnoringNegativesAndNulls()
        {
            var week = new List<DailyZenPoint>
            {
                new DailyZenPoint { ZenPoint = 10 }, null, new DailyZenPoint { ZenPoint = -5 }, new DailyZenPoint { ZenPoint = 5 },
            };

            Assert.AreEqual(15, WeeklyProgressMath.Total(week));
        }

        [Test]
        public void AlignTo_MapsSeriesByDate_ZeroForMissingDays()
        {
            var week = new List<DailyZenPoint>
            {
                new DailyZenPoint { Date = "2026-10-01", ZenPoint = 3 },
                new DailyZenPoint { Date = "2026-10-02", ZenPoint = -1 },
                new DailyZenPoint { Date = "2026-10-03", ZenPoint = 0 },
            };
            var series = new List<DailyZenPoint>
            {
                new DailyZenPoint { Date = "2026-10-03", ZenPoint = 7 },
                new DailyZenPoint { Date = "2026-10-01", ZenPoint = -4 },
            };

            Assert.AreEqual(new[] { 3, 0, 0 }, WeeklyProgressMath.AlignTo(week, week));
            Assert.AreEqual(new[] { 0, 0, 7 }, WeeklyProgressMath.AlignTo(week, series));
            Assert.AreEqual(new[] { 0, 0, 0 }, WeeklyProgressMath.AlignTo(week, null));
        }

        [Test]
        public void TryParseDate_ParsesServerFormat_AndRejectsGarbage()
        {
            Assert.IsTrue(WeeklyProgressMath.TryParseDate("2026-10-09", out var d));
            Assert.AreEqual(System.DayOfWeek.Friday, d.DayOfWeek);
            Assert.IsFalse(WeeklyProgressMath.TryParseDate("09/10/2026", out _));
            Assert.IsFalse(WeeklyProgressMath.TryParseDate(null, out _));
        }
    }
}
