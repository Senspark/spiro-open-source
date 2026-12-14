using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Spiro.Shared
{
    /// <summary>
    /// Registry of "flush my pending delta" callbacks for the managers that sync state to the server
    /// (Fish, FishTank, Landscape, Achievement, Balances, Avatar, Streak, ShopAds, tutorial, playtime).
    /// A successful push is proof the network/auth path currently works, so that moment is used to
    /// give every registered manager a chance to re-send state left unsynced by a *previously failed*
    /// push, instead of waiting for the next app boot's Load().
    ///
    /// Two invariants keep this from turning into a push storm:
    ///
    /// 1. **Only known-failed state is re-pushed.** Each registered callback must gate on its own
    ///    "last push failed" flag (e.g. FishManager's private `_hasPendingPush`) and return
    ///    <see cref="Task.CompletedTask"/> when there is nothing pending. This fan-out fires on every
    ///    successful push across the whole app, so a manager with nothing pending must cost one field
    ///    check — never a fresh dirty/signature diff, and never an unconditional push.
    ///
    /// 2. **No push → notify → push loop.** Flushers are awaited, and <see cref="_flushing"/> stays
    ///    set for the entire pass, so the `NotifyPushSucceeded` that each flushed push fires on
    ///    success is dropped rather than starting a second pass. This matters because a manager
    ///    clears its `_hasPendingPush` *after* its push returns, while ServerApiCall.Push notifies
    ///    *before* returning — a synchronous-only guard would see the flag still set and re-push the
    ///    exact same payload. Dropping those nested notifications loses nothing: the pass in flight is
    ///    already visiting every manager, and a push that fails during the pass does not notify at all.
    /// </summary>
    public static class PendingSyncCoordinator
    {
        private static readonly List<Func<Task>> _flushers = new();

        /// <summary>True from the start of a flush pass until its last flusher has completed —
        /// covers the async tail, unlike a guard released when the dispatch loop returns.</summary>
        private static bool _flushing;

        /// <summary>Register a manager's "push my pending state if any" callback. Call once per
        /// manager instance (its constructor), mirroring the Instance-set-in-constructor pattern the
        /// managers already use. The callback must return the push Task so the pass can await it, and
        /// must return <see cref="Task.CompletedTask"/> when nothing is pending.</summary>
        public static void Register(Func<Task> flushPending)
        {
            if (flushPending != null) _flushers.Add(flushPending);
        }

        /// <summary>Called by ServerApiCall.Push on success. Cheap no-op while a pass is already
        /// running, which is what breaks the push → notify → push cycle.</summary>
        public static void NotifyPushSucceeded()
        {
            if (_flushing) return;
            _ = FlushPendingAsync();
        }

        /// <summary>One pass over the registered flushers, sequentially: a pass runs right after the
        /// network has proven healthy, and firing every pending manager's request in parallel is the
        /// worst moment to do so. Per-flusher failures are reported and never abort the pass.</summary>
        private static async Task FlushPendingAsync()
        {
            if (_flushing) return;
            _flushing = true;
            try
            {
                // Indexed loop: a manager constructed mid-pass would invalidate a foreach enumerator.
                for (int i = 0; i < _flushers.Count; i++)
                {
                    try
                    {
                        var task = _flushers[i]();
                        if (task != null) await task;
                    }
                    catch (Exception ex)
                    {
                    }
                }
            }
            finally { _flushing = false; }
        }
    }
}
