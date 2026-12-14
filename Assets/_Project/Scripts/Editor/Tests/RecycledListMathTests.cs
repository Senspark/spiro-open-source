using NUnit.Framework;

namespace Spiro.Editor.Tests
{
    /// <summary>EditMode tests for the recycled-list index maths behind FindFriendSeeAll.</summary>
    public class RecycledListMathTests
    {
        private const float RowStep = 200f; // 180 height + 20 spacing
        private const float Spacing = 20f;

        [Test]
        public void ContentHeight_is_rows_times_step_without_trailing_spacing()
        {
            Assert.AreEqual(50 * RowStep - Spacing, RecycledListMath.ContentHeight(50, RowStep, Spacing));
        }

        [Test]
        public void ContentHeight_is_zero_for_empty_list()
        {
            Assert.AreEqual(0f, RecycledListMath.ContentHeight(0, RowStep, Spacing));
        }

        [Test]
        public void RowOffset_moves_down_by_step_per_index()
        {
            Assert.AreEqual(0f, RecycledListMath.RowOffset(0, RowStep));
            Assert.AreEqual(-3 * RowStep, RecycledListMath.RowOffset(3, RowStep));
        }

        [Test]
        public void PoolSize_covers_viewport_plus_buffer()
        {
            // 1700 / 200 = 8.5 -> 9 visible + 2 buffer
            Assert.AreEqual(11, RecycledListMath.PoolSize(50, 1700f, RowStep, 2, 15));
        }

        [Test]
        public void PoolSize_is_capped_by_max_pool_size()
        {
            Assert.AreEqual(15, RecycledListMath.PoolSize(50, 10000f, RowStep, 2, 15));
        }

        [Test]
        public void PoolSize_never_exceeds_data_count()
        {
            Assert.AreEqual(4, RecycledListMath.PoolSize(4, 1700f, RowStep, 2, 15));
        }

        [Test]
        public void PoolSize_falls_back_to_max_when_viewport_not_laid_out_yet()
        {
            Assert.AreEqual(15, RecycledListMath.PoolSize(50, 0f, RowStep, 2, 15));
        }

        [Test]
        public void PoolSize_is_zero_for_empty_list()
        {
            Assert.AreEqual(0, RecycledListMath.PoolSize(0, 1700f, RowStep, 2, 15));
        }

        [Test]
        public void FirstIndex_is_zero_at_top()
        {
            Assert.AreEqual(0, RecycledListMath.FirstIndex(0f, RowStep, 50, 11));
        }

        [Test]
        public void FirstIndex_keeps_one_row_of_slack_above_viewport()
        {
            // scrolled 5 rows down -> window starts at row 4
            Assert.AreEqual(4, RecycledListMath.FirstIndex(5 * RowStep, RowStep, 50, 11));
        }

        [Test]
        public void FirstIndex_ignores_elastic_overscroll_above_top()
        {
            Assert.AreEqual(0, RecycledListMath.FirstIndex(-80f, RowStep, 50, 11));
        }

        [Test]
        public void FirstIndex_clamps_so_pool_window_stays_inside_data()
        {
            Assert.AreEqual(39, RecycledListMath.FirstIndex(49 * RowStep, RowStep, 50, 11));
        }

        [Test]
        public void SlotOf_wraps_index_around_pool_size()
        {
            Assert.AreEqual(0, RecycledListMath.SlotOf(11, 11));
            Assert.AreEqual(3, RecycledListMath.SlotOf(14, 11));
        }

        [Test]
        public void Scrolling_one_row_rebinds_exactly_one_slot()
        {
            // Arrange: window [4, 15) then [5, 16)
            const int pool = 11;
            var before = RecycledListMath.FirstIndex(5 * RowStep, RowStep, 50, pool);
            var after = RecycledListMath.FirstIndex(6 * RowStep, RowStep, 50, pool);

            // Act: the row that dropped out (index `before`) and the one that entered (after + pool - 1)
            var leftSlot = RecycledListMath.SlotOf(before, pool);
            var enteredSlot = RecycledListMath.SlotOf(after + pool - 1, pool);

            // Assert: they share a slot, so one Init call covers the move
            Assert.AreEqual(before + 1, after);
            Assert.AreEqual(leftSlot, enteredSlot);
        }
    }
}
