using System.Threading.Tasks;
using Spiro.Home;
using Spiro.Localization;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

/// <summary>
/// One row of the find_friend search results. Rows may be pooled/recycled, so Init must fully
/// overwrite every visual — it is called again with a different user when the row is reused.
///
/// Follow / unfriend are not optimistic: both buttons are disabled while ServerApiCall.FollowUser
/// runs and the add/unfriend buttons only flip once the server confirms. Because the row may be
/// re-bound to another user while the request is in flight, the response is only applied if the row
/// still shows the user it was sent for.
///
/// btnAddFriend is shown when the user is NOT followed; btnUnfriend is shown when followed. Tapping
/// Unfriend (remove_friend) flips straight back to Add Friend; tapping Add Friend flips to Unfriend.
/// </summary>
public class FriendSearchItem : MonoBehaviour
{
    private const string MutualFriendsKey = "mutual_friends_count";
    // Offline notice shown when any row action is tapped without a connection.
    private const string NoConnectionTitleKey   = "no_connection_title";
    private const string NoConnectionMessageKey = "no_connection_message";

    [SerializeField] private Button btnAddFriend;
    [SerializeField] private Button btnUnfriend;
    [SerializeField] private Button btnProfile;

    [SerializeField] private TMP_Text nameTmp;
    [SerializeField] private TMP_Text mutualTmp;

    [SerializeField] private AvatarRenderer avatarRenderer;

    /// <summary>User currently shown; updated only once the server confirms a follow change.</summary>
    private FindFriendUser _userProfile;

    /// <summary>True while a follow / unfollow request for the bound user is awaiting the server.</summary>
    private bool _isFollowInFlight;

    private void Awake()
    {
        // Shows another user's avatar — ignore AvatarManager.OnAvatarChanged (own avatar).
        if (avatarRenderer != null) avatarRenderer.AutoRefreshOnAvatarChanged = false;
    }

    private void OnEnable()
    {
        btnAddFriend.onClick.AddListener(OnAddFriendClicked);
        btnUnfriend.onClick.AddListener(OnUnfriendClicked);
        btnProfile.onClick.AddListener(OnProfileClicked);
    }

    private void OnDisable()
    {
        btnAddFriend.onClick.RemoveAllListeners();
        btnUnfriend.onClick.RemoveAllListeners();
        btnProfile.onClick.RemoveAllListeners();
    }

    private void OnAddFriendClicked()
    {
        if (BlockedByNoConnection()) return;
        if (!CanToggleFollow("OnAddFriendClicked")) return;
        VibrationHelper.Vibrate();
        _ = ToggleFollowAsync(FollowAction.Follow);
    }

    /// <summary>Unfriend = remove_friend. Flips the row back to the Add Friend state on success.</summary>
    private void OnUnfriendClicked()
    {
        if (BlockedByNoConnection()) return;
        if (!CanToggleFollow("OnUnfriendClicked")) return;
        VibrationHelper.Vibrate();
        _ = ToggleFollowAsync(FollowAction.Unfollow);
    }

    private static bool HasInternetConnection()
        => !CheatManager.IsForceNoConnection()
           && Application.internetReachability != NetworkReachability.NotReachable;

    /// <summary>
    /// When offline, show the no-connection notice and report that the action is blocked. Every row
    /// action (add / unfriend / profile) hits the server or another scene, so each one calls this first.
    /// </summary>
    private static bool BlockedByNoConnection()
    {
        if (HasInternetConnection()) return false;
        PopupManager.Instance?.ShowNotification(NoConnectionTitleKey, NoConnectionMessageKey, "find_friend");
        return true;
    }

    private bool CanToggleFollow(string caller)
    {
        if (_userProfile == null)
        {
            LogManager.LogWarning($"[FriendSearchItem] {caller} – no user bound, ignoring.");
            return false;
        }
        return !_isFollowInFlight;
    }

    /// <summary>
    /// Send add_friend / remove_friend for the bound user and flip the buttons once the server
    /// confirms. The row stays in the list either way — a followed user keeps showing the Unfriend
    /// state until the player unfollows (which flips it back) or the search is re-run.
    /// </summary>
    private async Task ToggleFollowAsync(FollowAction action)
    {
        if (ServerApiCall.Instance == null)
        {
            LogManager.LogWarning("[FriendSearchItem] ToggleFollowAsync – ServerApiCall.Instance is null.");
            return;
        }

        var guestName = _userProfile.GuestName;
        SetFollowInFlight(true);

        var resp = await ServerApiCall.Instance.FollowUser(guestName, action);

        // Always re-enable, even when re-bound meanwhile, so a recycled row is never left dead.
        SetFollowInFlight(false);
        if (!isActiveAndEnabled || _userProfile == null || _userProfile.GuestName != guestName) return;

        if (resp.Success)
        {
            var isFollowing = action == FollowAction.Follow;
            _userProfile = FindFriendCache.CloneWithFollowing(_userProfile, isFollowing);
            RefreshFollowState(isFollowing);
            return;
        }

        // Target doesn't exist / is ourselves — not transient. TODO(follow-error): surface to
        // the user once the error style for this screen is decided.
        LogManager.LogWarning(resp.Error?.Code == ErrorCodes.InvalidRequestData
            ? $"[FriendSearchItem] {action} {guestName} rejected: {resp.Error.Message}"
            : $"[FriendSearchItem] {action} {guestName} failed: {resp.Error?.Code} – {resp.Error?.Message}");
    }

    private void SetFollowInFlight(bool isInFlight)
    {
        _isFollowInFlight = isInFlight;
        if (btnAddFriend != null) btnAddFriend.interactable = !isInFlight;
        if (btnUnfriend  != null) btnUnfriend.interactable  = !isInFlight;
    }

    /// <summary>btnAddFriend shows when not following; btnUnfriend shows when following.</summary>
    private void RefreshFollowState(bool isFollowing)
    {
        if (btnAddFriend != null) btnAddFriend.gameObject.SetActive(!isFollowing);
        if (btnUnfriend  != null) btnUnfriend.gameObject.SetActive(isFollowing);
    }

    /// <summary>
    /// Open ProfileScene on this row's user; PopupProfile fetches the profile itself. Rows are
    /// recycled, so always read the user bound at tap time, never a captured one.
    /// </summary>
    private void OnProfileClicked()
    {
        if (BlockedByNoConnection()) return;
        if (_userProfile == null)
        {
            LogManager.LogWarning("[FriendSearchItem] OnProfileClicked – no user bound, ignoring.");
            return;
        }
        VibrationHelper.Vibrate();
        if (GameNavigationService.Instance != null) GameNavigationService.Instance.GoToUserProfile(_userProfile.GuestName);
        else LogManager.LogWarning("[FriendSearchItem] OnProfileClicked – GameNavigationService.Instance is null.");
    }

    public void Init(FindFriendUser userProfile)
    {
        _userProfile = userProfile;
        SetFollowInFlight(false);
        if (userProfile == null)
        {
            LogManager.LogWarning("[FriendSearchItem] Init – userProfile is null.");
            return;
        }

        if (nameTmp != null) nameTmp.text = Helpers.TruncateName(userProfile.UserName ?? "");
        // Through LocalizedText (not .text) so the label gets the active language's font.
        var mutualLocalized = LocalizedText.GetOrAdd(mutualTmp);
        if (mutualLocalized != null) mutualLocalized.SetTextPlural(MutualFriendsKey, userProfile.MutualFriends);

        RefreshFollowState(userProfile.IsFollowing);
        SetAvatarFromServer(userProfile.Avatar);
    }

    /// <summary>
    /// Recycled rows must reset to the default avatar when the new user has none, otherwise the
    /// previous user's avatar would linger.
    /// </summary>
    private void SetAvatarFromServer(string serverAvatar)
    {
        if (avatarRenderer == null) return;
        avatarRenderer.SetAvatarData(string.IsNullOrEmpty(serverAvatar)
            ? UserAvatarData.Default()
            : UserAvatarData.ParseFromServer(serverAvatar));
    }
}