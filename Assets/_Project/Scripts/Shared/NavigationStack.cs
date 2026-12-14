using System;
using System.Collections.Generic;

namespace Spiro.Shared
{
    /// <summary>
    /// Back stack for the community screens (Profile / FindFriend / FindFriendSeeAll / FollowScene).
    /// Each entry is the screen the player left plus a closure that puts that screen's navigation
    /// state (viewed guest_name, follow-list profile + tab, see-all result) back into
    /// GameNavigationService, so popping re-enables exactly the screen they came from.
    ///
    /// Pure C# — no Unity dependency — so it is unit-tested in NavigationStackTests. Depth is
    /// capped at <see cref="MaxDepth"/> by dropping the oldest entry, since Profile ↔ FollowScene
    /// can be chained indefinitely.
    /// </summary>
    public sealed class NavigationStack
    {
        public const int MaxDepth = 32;

        public readonly struct Entry
        {
            public readonly string SceneName;
            public readonly Action RestoreState;

            public Entry(string sceneName, Action restoreState)
            {
                SceneName    = sceneName;
                RestoreState = restoreState;
            }
        }

        private readonly List<Entry> _entries = new List<Entry>();

        public int Count => _entries.Count;

        /// <summary>Scene name on top of the stack, or null when empty.</summary>
        public string PeekSceneName() => _entries.Count == 0 ? null : _entries[_entries.Count - 1].SceneName;

        public void Push(string sceneName, Action restoreState)
        {
            if (string.IsNullOrEmpty(sceneName)) throw new ArgumentException("sceneName is required.", nameof(sceneName));

            if (_entries.Count >= MaxDepth) _entries.RemoveAt(0);
            _entries.Add(new Entry(sceneName, restoreState));
        }

        public bool TryPop(out Entry entry)
        {
            if (_entries.Count == 0)
            {
                entry = default;
                return false;
            }

            var last = _entries.Count - 1;
            entry = _entries[last];
            _entries.RemoveAt(last);
            return true;
        }

        public void Clear() => _entries.Clear();
    }
}
