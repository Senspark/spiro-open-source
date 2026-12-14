using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Spiro.Shared.UI
{
    /// <summary>
    /// Orders a currency counter's count-up against the reward icons flying at it.
    ///
    /// The two halves of a reward are fired by events that can be seconds — or a whole scene
    /// swap — apart: the balance moves the instant the reward is granted, while the
    /// <c>ItemAnimationPopup</c> burst only starts once a notification popup is dismissed, or once
    /// the user is back on Home. A counter that reacts to the balance alone therefore ticks up long
    /// before the reward visibly arrives.
    ///
    /// So the granting side <see cref="Hold"/>s the tab *before* it mutates the balance, recording
    /// the number currently on screen as the baseline. Counters park the new value while the tab is
    /// held and apply it on <see cref="OnReleased"/>, which fires when the last icon of the burst
    /// lands. Every hold is bounded by a timeout: a burst that never starts (missing prefab, screen
    /// closed, quantity of zero) must not leave a counter showing a stale balance forever.
    ///
    /// See <c>docs/currency_text_animation.md</c>.
    /// </summary>
    public static class RewardFlowSequencer
    {
        /// <summary>Safety net for a grant whose burst plays on the same screen, after a popup tap.</summary>
        public const float DefaultHoldSeconds = 30f;

        /// <summary>
        /// Safety net for a grant whose burst is queued for another scene (the meditation reward
        /// plays on the way back to Home, behind a scene swap and possibly an interstitial ad).
        /// </summary>
        public const float QueuedHoldSeconds = 120f;

        /// <summary>
        /// Fired when a tab's hold ends — counters apply their parked value here. <c>landed</c> is
        /// true only when the last icon of the burst actually reached its target; a hold that was
        /// abandoned (released explicitly, timed out, popup torn down) reports false so a counter
        /// corrects its number without celebrating a reward nothing flew to.
        /// </summary>
        public static event Action<IconTab, bool> OnReleased;

        private readonly struct HoldState
        {
            /// <summary>Balance before the grant — what a counter shows while the hold lasts.</summary>
            public readonly long Baseline;

            /// <summary>False for a burst nobody reserved a counter for (fish, tanks, landscapes).</summary>
            public readonly bool HasBaseline;

            /// <summary>Icons of this tab currently in the air.</summary>
            public readonly int InFlight;

            /// <summary>Bumped on every (re)arm so a superseded timeout can't release a live hold.</summary>
            public readonly int Generation;

            public HoldState(long baseline, bool hasBaseline, int inFlight, int generation)
            {
                Baseline = baseline;
                HasBaseline = hasBaseline;
                InFlight = inFlight;
                Generation = generation;
            }
        }

        private static readonly Dictionary<IconTab, HoldState> Holds = new();
        private static int _lastGeneration;

        // Static state outlives a play session when the editor's domain reload is disabled, which
        // would carry a stale hold into the next run and freeze a counter from the first frame.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Holds.Clear();
            _lastGeneration = 0;
            OnReleased = null;
        }

        /// <summary>True while <paramref name="tab"/> is waiting for its reward burst to land.</summary>
        public static bool IsHeld(IconTab tab) => Holds.ContainsKey(tab);

        /// <summary>True while at least one icon of <paramref name="tab"/> is still travelling.</summary>
        public static bool IsFlying(IconTab tab) => Holds.TryGetValue(tab, out var state) && state.InFlight > 0;

        /// <summary>
        /// The balance a counter should keep showing until <paramref name="tab"/> is released.
        /// False when nothing reserved this tab, or when only a burst (no balance) is tracked.
        /// </summary>
        public static bool TryGetBaseline(IconTab tab, out long baseline)
        {
            baseline = 0;
            if (!Holds.TryGetValue(tab, out var state) || !state.HasBaseline) return false;

            baseline = state.Baseline;
            return true;
        }

        /// <summary>
        /// Reserve <paramref name="tab"/>'s counter before granting the reward.
        /// <paramref name="baseline"/> is the balance as it stands *now* — call this before the
        /// balance is mutated, so a counter appearing mid-hold still shows the pre-reward number.
        /// </summary>
        public static void Hold(IconTab tab, long baseline, float timeoutSeconds = DefaultHoldSeconds)
        {
            Holds.TryGetValue(tab, out var existing);

            // A second grant arriving while the first is still held keeps the original baseline:
            // that is the number actually on screen, so the eventual "+N" covers both grants.
            var generation = ++_lastGeneration;
            Holds[tab] = new HoldState(
                existing.HasBaseline ? existing.Baseline : baseline,
                hasBaseline: true,
                existing.InFlight,
                generation);

            ExpireAsync(tab, generation, timeoutSeconds).Forget();
        }

        /// <summary>One icon of <paramref name="tab"/> has set off.</summary>
        public static void BurstSpawned(IconTab tab)
        {
            Holds.TryGetValue(tab, out var existing);

            // Re-arm from take-off: the grant-time timeout was sized for the wait *before* the
            // burst, not for the flight, and a slow burst must not expire mid-air.
            var generation = ++_lastGeneration;
            Holds[tab] = new HoldState(existing.Baseline, existing.HasBaseline, existing.InFlight + 1, generation);

            ExpireAsync(tab, generation, DefaultHoldSeconds).Forget();
        }

        /// <summary>
        /// One icon of <paramref name="tab"/> has reached its target. The last one releases the
        /// hold, which is what makes a counter tick up exactly as the reward lands on it.
        /// </summary>
        public static void BurstLanded(IconTab tab)
        {
            if (!Holds.TryGetValue(tab, out var existing)) return;

            var inFlight = existing.InFlight - 1;
            if (inFlight > 0)
            {
                Holds[tab] = new HoldState(existing.Baseline, existing.HasBaseline, inFlight, existing.Generation);
                return;
            }

            Release(tab, landed: true);
        }

        /// <summary>
        /// End <paramref name="tab"/>'s hold now and let every waiting counter apply its parked
        /// value. Call this whenever a reserved burst turns out not to be coming.
        /// </summary>
        public static void Release(IconTab tab) => Release(tab, landed: false);

        /// <summary>Release every held tab — for a teardown that invalidates all pending bursts.</summary>
        public static void ReleaseAll()
        {
            if (Holds.Count == 0) return;

            var held = new List<IconTab>(Holds.Keys);
            Holds.Clear();
            foreach (var tab in held) OnReleased?.Invoke(tab, false);
        }

        private static void Release(IconTab tab, bool landed)
        {
            if (!Holds.Remove(tab)) return;

            OnReleased?.Invoke(tab, landed);
        }

        /// <summary>The reward-icon burst that feeds a balance. Token is the diamond currency.</summary>
        public static IconTab TabFor(TokenType type) => type switch
        {
            TokenType.StarCore => IconTab.StarCore,
            TokenType.ZenPoint => IconTab.ZenPoint,
            _                  => IconTab.Diamond,
        };

        // Releases a hold whose burst never arrived. A counter stuck on a stale balance is a worse
        // failure than an unsynced animation, so every hold is bounded.
        private static async UniTaskVoid ExpireAsync(IconTab tab, int generation, float seconds)
        {
            try
            {
                await UniTask.Delay(TimeSpan.FromSeconds(seconds), ignoreTimeScale: true);
            }
            catch (OperationCanceledException)
            {
                // Play mode exiting / app quitting — deliberately swallowed: there is no counter
                // left to release, and nothing to report.
                return;
            }

            // Superseded by a later Hold()/BurstSpawned() on the same tab, or already released.
            if (!Holds.TryGetValue(tab, out var state) || state.Generation != generation) return;

            LogManager.LogWarning($"[RewardFlowSequencer] Hold on {tab} expired after {seconds:0.#}s without a " +
                "landed reward burst – releasing so the counter can't stay stale.");
            Release(tab);
        }
    }
}
