using System.Collections.Generic;

namespace Spiro.Shared
{
    /// <summary>
    /// Collects the rewards earned during the meditation reward flow
    /// (<c>StreakRewardController</c> → <c>RewardPopupController</c>) so the fly-out
    /// <c>ItemAnimationPopup</c> can be played once the user returns to the Home scene,
    /// instead of on each popup. <c>HomeSceneManager.OnEnable</c> drains the queue.
    ///
    /// Static (not a MonoBehaviour) so the queued rewards survive the prefab swap from
    /// the meditation scene back to Home. Amounts of the same <see cref="IconTab"/>
    /// accumulate; insertion order is preserved so bursts fire in the order earned.
    /// </summary>
    public static class RewardAnimationQueue
    {
        // Ordered list; each tab appears at most once (amounts are merged on enqueue).
        private static readonly List<KeyValuePair<IconTab, int>> _pending = new();

        public static bool HasPending => _pending.Count > 0;

        /// <summary>Queue <paramref name="amount"/> of <paramref name="tab"/> to animate on the next Home return.</summary>
        public static void Enqueue(IconTab tab, int amount)
        {
            if (amount <= 0) return;

            for (int i = 0; i < _pending.Count; i++)
            {
                if (_pending[i].Key == tab)
                {
                    _pending[i] = new KeyValuePair<IconTab, int>(tab, _pending[i].Value + amount);
                    return;
                }
            }
            _pending.Add(new KeyValuePair<IconTab, int>(tab, amount));
        }

        /// <summary>Return a snapshot of the queued rewards and clear the queue.</summary>
        public static List<KeyValuePair<IconTab, int>> Consume()
        {
            var snapshot = new List<KeyValuePair<IconTab, int>>(_pending);
            _pending.Clear();
            return snapshot;
        }
    }
}