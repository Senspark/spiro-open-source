using System.Threading.Tasks;

namespace Spiro.Shared
{
    /// <summary>
    /// The one way to fetch a user's follow lists: works out my_profile from the guest_name (own
    /// guest_name → my_profile = true, no target) and calls ServerApiCall.GetFollowData. Shared by
    /// PopupProfile (3-follower preview) and FollowerScene (full lists) so neither re-implements
    /// the own-profile detection. Deliberately stateless — both screens fetch on every open so a
    /// change made elsewhere is always picked up (see docs/community.md).
    /// </summary>
    public static class FollowDataLoader
    {
        /// <summary>First page of <paramref name="guestName"/>'s following + follower lists.</summary>
        public static Task<ApiResponse<FollowDataResult>> LoadAsync(string guestName)
        {
            if (string.IsNullOrEmpty(guestName))
                return Task.FromResult(ApiResponse<FollowDataResult>.Fail(ErrorCodes.InvalidRequestData, "guest_name is required."));

            if (ServerApiCall.Instance == null)
                return Task.FromResult(ApiResponse<FollowDataResult>.Fail(ErrorCodes.UnknownError, "ServerApiCall.Instance is null."));

            var isMyProfile = guestName == UserService.Instance?.GetGuestName();
            return ServerApiCall.Instance.GetFollowData(isMyProfile, guestName);
        }
    }
}
