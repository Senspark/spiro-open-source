using System.Threading.Tasks;

namespace Spiro.Shared
{
    /// <summary>
    /// Thin wrapper around <see cref="ServerApiCall"/> for the Tester Mode endpoints only
    /// (see Cheat/TesterHelper.cs for the caller). Not a subclass — ServerApiCall isn't designed to
    /// be subclassed (single concrete singleton) — instead this rides its methods, which already
    /// sign the request and authenticate exactly like every other call (device/timestamp/signature
    /// headers, auto-register if needed). StartTesting/UpdateTestingData route through the generic
    /// <see cref="ServerApiCall.Push{T}"/> (fixed POST /api/push, "type" field picks the handler) —
    /// that pair is reserved for game-data sync. IsReadyTest is its own dedicated endpoint instead
    /// (POST /api/is_ready_test, same shape as <see cref="ServerApiCall.ChangeName"/>) — see
    /// docs/tester_mode.md for the server-side contract.
    /// </summary>
    public static class ServerTesterApi
    {
        private const string StartTestingType      = "start_testing";
        private const string UpdateTestingDataType = "update_data_testing";

        /// <summary>
        /// Boot-time gate for resuming a Tester Mode session left on from a previous run — asks the
        /// server whether it still has this device's (guest_name-keyed) testing session cached.
        /// True → resume the push loop as normal; false (including "server unreachable") → caller
        /// turns Tester Mode off locally instead of resuming it.
        /// </summary>
        public static async Task<ApiResponse<IsReadyTestResult>> IsReadyTest()
        {
            var api = ServerApiCall.Instance;
            if (api == null)
                return ApiResponse<IsReadyTestResult>.Fail(ErrorCodes.UnknownError, "ServerApiCall not initialized.");

            var resp = await api.IsReadyTest();
            if (!resp.Success)
                LogManager.LogWarning($"[ServerTesterApi] is_ready_test failed: {resp.Error?.Message}");
            return resp;
        }

        /// <summary>Announces a new Tester Mode session, identified by the 6-digit code shown to the user.</summary>
        public static async Task<ApiResponse<object>> StartTesting(int[] numbers)
        {
            var api = ServerApiCall.Instance;
            if (api == null)
                return ApiResponse<object>.Fail(ErrorCodes.UnknownError, "ServerApiCall not initialized.");

            var resp = await api.Push<object>(StartTestingType, new { numbers });
            if (!resp.Success)
                LogManager.LogWarning($"[ServerTesterApi] start_testing failed: {resp.Error?.Message}");
            return resp;
        }

        /// <summary>
        /// Pushes one changed category's data. <paramref name="source"/> is "saved" (came from a
        /// SaveManager category file) or "temporary" (came from a service's in-memory,
        /// not-yet-saved state) — see TesterHelper for both paths.
        /// </summary>
        public static async Task<ApiResponse<object>> UpdateTestingData(string category, string source, object data)
        {
            var api = ServerApiCall.Instance;
            if (api == null)
                return ApiResponse<object>.Fail(ErrorCodes.UnknownError, "ServerApiCall not initialized.");

            var payload = new { category, source, data };
            var resp = await api.Push<object>(UpdateTestingDataType, payload);
            if (!resp.Success)
                LogManager.LogWarning($"[ServerTesterApi] update_data_testing ({category}) failed: {resp.Error?.Message}");
            return resp;
        }
    }
}
