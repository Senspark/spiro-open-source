using System;
using System.Threading.Tasks;
using Spiro.Home;
using Spiro.Localization;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

/// <summary>
/// One row of FollowerScene. Rows are reused across tab switches, so Init must overwrite every
/// visual (including resetting the avatar when the new user has none).
///
/// Follow / unfollow is optimistic: the buttons flip immediately, ServerApiCall.FollowUser
/// settles it (rapid taps are collapsed per target by FollowRequestCoordinator), and a failure
/// rolls the row back to the last server-confirmed state. Because the row may be re-bound to a
/// different user while the request is in flight, the response is only applied if the row still
/// shows the user it was sent for.
/// </summary>
public class FollowerItem : MonoBehaviour
{
    private const string MutualFriendsKey = "mutual_friends_count";
    // Offline notice shown when any row action is tapped without a connection.
    private const string NoConnectionTitleKey   = "no_connection_title";
    private const string NoConnectionMessageKey = "no_connection_message";

    [SerializeField] private TMP_Text nameText;
    [SerializeField] private TMP_Text mutualText;

    [SerializeField] private Button btnFollow;
    [SerializeField] private Button btnUnfollow;
    [SerializeField] private Button btnAvatar;

    [SerializeField] private GameObject followingObj;
    [SerializeField] private GameObject followerObj;
    
    [SerializeField] private AvatarRenderer avatarRenderer;
    
    /// <summary>User currently shown; may be ahead of the server while a follow/unfollow is in flight.</summary>
    private UserProfileResult _userProfile;

    /// <summary>Last server-confirmed state of _userProfile — what the row rolls back to on failure.</summary>
    private UserProfileResult _confirmedProfile;

    /// <summary>Owner list, set by Init; told when a follow/unfollow is confirmed so its data stays in sync.</summary>
    private FollowerScene _owner;

    private void Awake()
    {
        // This row shows another user's avatar from UserProfileResult — never let AvatarManager's
        // OnAvatarChanged (own avatar saved / restored / reset) overwrite it.
        if (avatarRenderer != null) avatarRenderer.AutoRefreshOnAvatarChanged = false;
    }

    private void OnEnable()
    {
        if (btnAvatar   != null) btnAvatar.onClick.AddListener(OnAvatarClicked);
        if (btnFollow   != null) btnFollow.onClick.AddListener(() => OnFollowToggleClicked(FollowAction.Follow));
        if (btnUnfollow != null) btnUnfollow.onClick.AddListener(() => OnFollowToggleClicked(FollowAction.Unfollow));
    }

    private void OnDisable()
    {
        btnAvatar.onClick.RemoveAllListeners();
        btnFollow.onClick.RemoveAllListeners();
        btnUnfollow.onClick.RemoveAllListeners();
    }

    /// <summary>
    /// Bind the row. <paramref name="tab"/> picks the right-hand side: the Following tab shows
    /// followingObj (Follow / Unfollow buttons), the Follower tab shows followerObj (the arrow
    /// into the profile). Rows are reused across tab switches, so both are set every time.
    /// </summary>
    public void Init(UserProfileResult userProfile, FollowListTab tab, FollowerScene owner = null)
    {
        _userProfile      = userProfile;
        _confirmedProfile = userProfile;
        _owner            = owner;
        RefreshTabObjects(tab);
        if (userProfile == null)
        {
            LogManager.LogWarning("[FollowerItem] Init – userProfile is null.");
            return;
        }

        if (nameText != null) nameText.text = Helpers.TruncateName(userProfile.UserName ?? "");
        // Through LocalizedText (not .text) so the label gets the active language's font.
        var mutualLocalized = LocalizedText.GetOrAdd(mutualText);
        if (mutualLocalized != null) mutualLocalized.SetTextPlural(MutualFriendsKey, userProfile.MutualFriends);

        RefreshFollowButtons(userProfile);
        SetAvatarFromServer(userProfile.Avatar);
    }

    private void RefreshTabObjects(FollowListTab tab)
    {
        if (followingObj != null) followingObj.SetActive(tab == FollowListTab.Following);
        // Hide the arrow-into-profile on your own row — you shouldn't navigate into your own profile
        // from here, so followerObj only shows on the Follower tab for other users.
        if (followerObj  != null) followerObj.SetActive(tab == FollowListTab.Follower && !IsCurrentUser(_userProfile));
    }

    /// <summary>True when the row shows the signed-in user's own account (matched by guest_name).</summary>
    private static bool IsCurrentUser(UserProfileResult profile)
    {
        if (profile == null) return false;
        var ownGuestName = UserService.Instance?.GetGuestName();
        return !string.IsNullOrEmpty(ownGuestName) && profile.GuestName == ownGuestName;
    }

    private void RefreshFollowButtons(UserProfileResult profile)
    {
        if (btnFollow != null) btnFollow.gameObject.SetActive(!profile.IsFollowing);
        if (btnUnfollow != null) btnUnfollow.gameObject.SetActive(profile.IsFollowing);
    }

    // ── Follow / unfollow ───────────────────────────────────────────────────

    private void OnFollowToggleClicked(FollowAction action)
    {
        if (BlockedByNoConnection()) return;
        if (_userProfile == null)
        {
            LogManager.LogWarning("[FollowerItem] follow toggle – no user bound, ignoring.");
            return;
        }
        VibrationHelper.Vibrate();
        _ = ToggleFollowAsync(action);
    }

    private static bool HasInternetConnection()
        => !CheatManager.IsForceNoConnection()
           && Application.internetReachability != NetworkReachability.NotReachable;

    /// <summary>
    /// When offline, show the no-connection notice and report that the action is blocked. Every row
    /// action (avatar / follow / unfollow) hits the server or another scene, so each one calls this first.
    /// </summary>
    private static bool BlockedByNoConnection()
    {
        if (HasInternetConnection()) return false;
        PopupManager.Instance?.ShowNotification(NoConnectionTitleKey, NoConnectionMessageKey, "follow_scene");
        return true;
    }

    private async Task ToggleFollowAsync(FollowAction action)
    {
        if (ServerApiCall.Instance == null)
        {
            LogManager.LogWarning("[FollowerItem] ServerApiCall.Instance is null – cannot follow/unfollow.");
            return;
        }

        var guestName  = _userProfile.GuestName;
        var optimistic = CloneWithFollowing(_userProfile, action == FollowAction.Follow);
        _userProfile = optimistic;
        RefreshFollowButtons(optimistic);

        var resp = await ServerApiCall.Instance.FollowUser(guestName, action);

        // The row may have been hidden or re-bound to another user while awaiting.
        if (!isActiveAndEnabled || _userProfile == null || _userProfile.GuestName != guestName) return;

        if (resp.Success)
        {
            _confirmedProfile = _userProfile;
            // FindFriendScene renders its cached list without refetching, so a user followed here
            // must be marked followed there too or it keeps showing as a suggestion.
            FindFriendCache.SetFollowing(guestName, _confirmedProfile.IsFollowing);
            if (_owner != null) _owner.OnRowFollowConfirmed(_confirmedProfile);
            return;
        }

        if (resp.Error?.Code == ErrorCodes.InvalidRequestData)
        {
            // Target doesn't exist / is ourselves — not transient. TODO(follow-error): surface to
            // the user once the error style for this screen is decided (see TODO(profile-error)).
            LogManager.LogWarning($"[FollowerItem] {action} {guestName} rejected: {resp.Error.Message}");
        }
        else
        {
            LogManager.LogWarning($"[FollowerItem] {action} {guestName} failed: {resp.Error?.Code} – {resp.Error?.Message}");
        }

        // Roll back to the last server-confirmed state.
        _userProfile = _confirmedProfile;
        if (_userProfile != null) RefreshFollowButtons(_userProfile);
    }

    /// <summary>New profile object with the follow relationship flipped; the source is left untouched.</summary>
    private static UserProfileResult CloneWithFollowing(UserProfileResult src, bool isFollowing)
    {
        var delta = isFollowing == src.IsFollowing ? 0 : (isFollowing ? 1 : -1);
        return new UserProfileResult
        {
            UserName      = src.UserName,
            GuestName     = src.GuestName,
            Avatar        = src.Avatar,
            Following     = src.Following,
            Follower      = Mathf.Max(0, src.Follower + delta),
            Session       = src.Session,
            MutualFriends = src.MutualFriends,
            IsFollowing   = isFollowing,
            IsFollowMe    = src.IsFollowMe,
            HaveBenefit   = src.HaveBenefit,
            Overview      = src.Overview,
        };
    }

    /// <summary>Open ProfileScene on this row's user; PopupProfile fetches the profile itself.</summary>
    private void OnAvatarClicked()
    {
        if (BlockedByNoConnection()) return;
        if (_userProfile == null)
        {
            LogManager.LogWarning("[FollowerItem] OnAvatarClicked – no user bound, ignoring.");
            return;
        }
        VibrationHelper.Vibrate();
        if (GameNavigationService.Instance != null) GameNavigationService.Instance.GoToUserProfile(_userProfile.GuestName);
        else LogManager.LogWarning("[FollowerItem] OnAvatarClicked – GameNavigationService.Instance is null.");
    }

    private void SetAvatarFromServer(string serverAvatar)
    {
        if (avatarRenderer == null) return;
        avatarRenderer.SetAvatarData(string.IsNullOrEmpty(serverAvatar)
            ? UserAvatarData.Default()
            : UserAvatarData.ParseFromServer(serverAvatar));
    }
}
