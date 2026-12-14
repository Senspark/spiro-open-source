using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Spiro.Shared
{
    /// <summary>
    /// Collapse-and-wait gate for add_friend / remove_friend, keyed by target guest name.
    ///
    /// Problem: the server may process parallel requests for the same target out of order, so
    /// "follow, then unfollow" tapped quickly could end up as "following" server-side.
    ///
    /// Rule: at most ONE request in flight per target. While one is running, later requests for
    /// that target only overwrite the desired end state; when the in-flight request completes,
    /// exactly one more request is sent if the desired state differs from what was last sent.
    /// Different targets never wait on each other.
    ///
    /// Every caller's task completes when the chain for that target settles, with the result of
    /// the last request sent — a failure means the target's real state is the last successful
    /// (or original) one, so the UI should roll back.
    ///
    /// Single-threaded by design: it is only ever called from Unity's main thread and every
    /// await resumes there via the Unity SynchronizationContext, so no locks are needed (same
    /// assumption as ServerApiCall._registerTask).
    /// </summary>
    public sealed class FollowRequestCoordinator
    {
        public delegate Task<ApiResponse<FollowResult>> SendRequest(string targetGuestName, FollowAction action);

        private sealed class TargetState
        {
            public FollowAction Desired;
            public FollowAction Sent;
            public readonly List<TaskCompletionSource<ApiResponse<FollowResult>>> Waiters =
                new List<TaskCompletionSource<ApiResponse<FollowResult>>>();
        }

        private readonly SendRequest _send;
        private readonly Dictionary<string, TargetState> _inFlight = new Dictionary<string, TargetState>();

        public FollowRequestCoordinator(SendRequest send)
        {
            _send = send ?? throw new ArgumentNullException(nameof(send));
        }

        /// <summary>True while a request chain for <paramref name="targetGuestName"/> is running.</summary>
        public bool IsInFlight(string targetGuestName) => _inFlight.ContainsKey(targetGuestName);

        public Task<ApiResponse<FollowResult>> Request(string targetGuestName, FollowAction action)
        {
            var tcs = new TaskCompletionSource<ApiResponse<FollowResult>>();

            if (_inFlight.TryGetValue(targetGuestName, out var state))
            {
                // Collapse: just record the latest desired state and wait for the running chain.
                state.Desired = action;
                state.Waiters.Add(tcs);
                return tcs.Task;
            }

            state = new TargetState { Desired = action };
            state.Waiters.Add(tcs);
            _inFlight[targetGuestName] = state;
            _ = RunChainAsync(targetGuestName, state);
            return tcs.Task;
        }

        private async Task RunChainAsync(string targetGuestName, TargetState state)
        {
            ApiResponse<FollowResult> last;
            try
            {
                do
                {
                    state.Sent = state.Desired;
                    last = await _send(targetGuestName, state.Sent);
                    // Stop on failure: callers roll back, and a follow-up send would only mask it.
                    if (!last.Success) break;
                }
                while (state.Desired != state.Sent);
            }
            catch (Exception ex)
            {
                LogManager.LogWarning($"[FollowRequestCoordinator] {targetGuestName}: {ex}");
                last = ApiResponse<FollowResult>.Fail(ErrorCodes.UnknownError, ex.Message);
            }

            _inFlight.Remove(targetGuestName);
            foreach (var waiter in state.Waiters)
                waiter.TrySetResult(last);
        }
    }
}
