using System.Threading.Tasks;
using Spiro.Home;
using Spiro.Localization;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

/// <summary>
/// One row of the find_friend "See all" list. Rows are pooled by FindFriendSeeAll, so Init must
/// fully overwrite every visual — it is called again with a different user when the row is recycled.
///
/// Follow / unfriend are not optimistic: both buttons are disabled while ServerApiCall.FollowUser
/// runs and the followState / unfollowState objects only flip once the server confirms. Because
/// the row may be re-bound to another user while the request is in flight, the response is only
/// applied if the row still shows the user it was sent for; on success the owner list is told so
/// a recycled row re-binds with the new state.
///
/// A followed user stays in the list showing the Unfriend state — the row is not removed on
/// follow. Tapping Unfriend flips it straight back to Add Friend. Users already followed drop out
/// only when the list is refetched (the server stops returning them as suggestions).
///
/// Remove calls ServerApiCall.DismissSuggestion with the button disabled; the owner drops the
/// user only once the server answers is_dismissed = true. Follow and remove never run at the
/// same time for one row.
/// </summary>
public class FriendSeeAllItem : MonoBehaviour
{
    private const string MutualFriendsKey = "mutual_friends_count";
    // Offline notice shown when any row action is tapped without a connection.
    private const string NoConnectionTitleKey   = "no_connection_title";
    private const string NoConnectionMessageKey = "no_connection_message";

    [SerializeField] private Button btnAddFriend;
    [SerializeField] private Button btnRemoveFriend;
    [SerializeField] private Button btnProfile;
    [SerializeField] private Button btnUnfriend;
    
    [SerializeField] private GameObject unfollowState;
    [SerializeField] private GameObject followState;

    [SerializeField] private TMP_Text nameTmp;
    [SerializeField] private TMP_Text mutualTmp;
    
    [SerializeField] private AvatarRenderer avatarRenderer;

    /// <summary>User currently shown; updated only once the server confirms a follow change.</summary>
    private FindFriendUser _userProfile;

    /// <summary>Owner list, set by Init; told when a follow is confirmed so its data stays in sync.</summary>
    private FindFriendSeeAll _owner;

    /// <summary>True while a follow / unfollow request for the bound user is awaiting the server.</summary>
    private bool _isFollowInFlight;

    /// <summary>True while a dismiss_suggestion request for the bound user is awaiting the server.</summary>
    private bool _isDismissInFlight;

    private bool IsRequestInFlight => _isFollowInFlight || _isDismissInFlight;

    private void Awake()
    {
        // Shows another user's avatar — ignore AvatarManager.OnAvatarChanged (own avatar).
        if (avatarRenderer != null) avatarRenderer.AutoRefreshOnAvatarChanged = false;
    }

    private void OnEnable()
    {
        btnAddFriend.onClick.AddListener(OnAddFriendClicked);
        btnRemoveFriend.onClick.AddListener(OnRemoveFriendClicked);
        btnProfile.onClick.AddListener(OnProfileClicked);
        btnUnfriend.onClick.AddListener(OnUnfriendClicked);
    }

    private void OnDisable()
    {
        btnAddFriend.onClick.RemoveAllListeners();
        btnRemoveFriend.onClick.RemoveAllListeners();
        btnProfile.onClick.RemoveAllListeners();
        btnUnfriend.onClick.RemoveAllListeners();
    }

    /// <summary>Unfriend = remove_friend. Flips the row back to the Add Friend state on success.</summary>
    private void OnUnfriendClicked()
    {
        if (BlockedByNoConnection()) return;
        if (!CanToggleFollow("OnUnfriendClicked")) return;
        VibrationHelper.Vibrate();
        _ = ToggleFollowAsync(FollowAction.Unfollow);
    }

    private void OnAddFriendClicked()
    {
        if (BlockedByNoConnection()) return;
        if (!CanToggleFollow("OnAddFriendClicked")) return;
        VibrationHelper.Vibrate();
        _ = ToggleFollowAsync(FollowAction.Follow);
    }

    private static bool HasInternetConnection()
        => !CheatManager.IsForceNoConnection()
           && Application.internetReachability != NetworkReachability.NotReachable;

    /// <summary>
    /// When offline, show the no-connection notice and report that the action is blocked. Every row
    /// action (add / remove / profile / unfriend) hits the server or another scene, so each one calls
    /// this first.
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
            LogManager.LogWarning($"[FriendSeeAllItem] {caller} – no user bound, ignoring.");
            return false;
        }
        return !IsRequestInFlight;
    }

    /// <summary>
    /// Send add_friend / remove_friend for the bound user and flip the state objects once the
    /// server confirms. The row stays in the list either way — a followed user keeps showing the
    /// Unfriend state until the player unfollows (which flips it back) or the list is refetched.
    /// </summary>
    private async Task ToggleFollowAsync(FollowAction action)
    {
        if (ServerApiCall.Instance == null)
        {
            LogManager.LogWarning("[FriendSeeAllItem] ToggleFollowAsync – ServerApiCall.Instance is null.");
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
            _owner?.OnRowFollowConfirmed(_userProfile);
            return;
        }

        // Target doesn't exist / is ourselves — not transient. TODO(follow-error): surface to
        // the user once the error style for this screen is decided (see TODO(profile-error)).
        LogManager.LogWarning(resp.Error?.Code == ErrorCodes.InvalidRequestData
            ? $"[FriendSeeAllItem] {action} {guestName} rejected: {resp.Error.Message}"
            : $"[FriendSeeAllItem] {action} {guestName} failed: {resp.Error?.Code} – {resp.Error?.Message}");
    }

    private void SetFollowInFlight(bool isInFlight)
    {
        _isFollowInFlight = isInFlight;
        if (btnAddFriend != null) btnAddFriend.interactable = !isInFlight;
        if (btnUnfriend  != null) btnUnfriend.interactable  = !isInFlight;
    }

    private void RefreshFollowState(bool isFollowing)
    {
        if (followState != null) followState.SetActive(isFollowing);
        if (unfollowState != null) unfollowState.SetActive(!isFollowing);
    }

    /// <summary>
    /// Send dismiss_suggestion for the bound user. Ignored while another request is in flight,
    /// so the row can't be recycled before that result lands.
    /// </summary>
    private void OnRemoveFriendClicked()
    {
        if (BlockedByNoConnection()) return;
        if (_userProfile == null)
        {
            LogManager.LogWarning("[FriendSeeAllItem] OnRemoveFriendClicked – no user bound, ignoring.");
            return;
        }
        if (IsRequestInFlight) return;
        VibrationHelper.Vibrate();
        _ = DismissAsync();
    }

    /// <summary>
    /// Ask the owner to drop the user only once the server confirms is_dismissed; on failure the
    /// row stays where it is. Same re-bind guard as ToggleFollowAsync.
    /// </summary>
    private async Task DismissAsync()
    {
        if (ServerApiCall.Instance == null)
        {
            LogManager.LogWarning("[FriendSeeAllItem] DismissAsync – ServerApiCall.Instance is null.");
            return;
        }

        var guestName = _userProfile.GuestName;
        SetDismissInFlight(true);

        var resp = await ServerApiCall.Instance.DismissSuggestion(guestName);

        // Always re-enable, even when re-bound meanwhile, so a recycled row is never left dead.
        SetDismissInFlight(false);
        if (!isActiveAndEnabled || _userProfile == null || _userProfile.GuestName != guestName) return;

        if (resp.Success && resp.Data?.IsDismissed == true)
        {
            if (_owner != null) _owner.DismissUser(guestName);
            else LogManager.LogWarning("[FriendSeeAllItem] DismissAsync – no owner list.");
            return;
        }

        // TODO(dismiss-error): surface to the user once the error style for this screen is decided
        // (see TODO(profile-error)).
        LogManager.LogWarning(resp.Success
            ? $"[FriendSeeAllItem] Dismiss {guestName} not applied: is_dismissed=false"
            : $"[FriendSeeAllItem] Dismiss {guestName} failed: {resp.Error?.Code} – {resp.Error?.Message}");
    }

    private void SetDismissInFlight(bool isInFlight)
    {
        _isDismissInFlight = isInFlight;
        if (btnRemoveFriend != null) btnRemoveFriend.interactable = !isInFlight;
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
            LogManager.LogWarning("[FriendSeeAllItem] OnProfileClicked – no user bound, ignoring.");
            return;
        }
        VibrationHelper.Vibrate();
        if (GameNavigationService.Instance != null) GameNavigationService.Instance.GoToUserProfile(_userProfile.GuestName);
        else LogManager.LogWarning("[FriendSeeAllItem] OnProfileClicked – GameNavigationService.Instance is null.");
    }

    public void Init(FindFriendUser userProfile, FindFriendSeeAll owner = null)
    {
        _userProfile = userProfile;
        _owner       = owner;
        SetFollowInFlight(false);
        SetDismissInFlight(false);
        if (userProfile == null)
        {
            LogManager.LogWarning("[FriendSeeAllItem] Init – userProfile is null.");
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
