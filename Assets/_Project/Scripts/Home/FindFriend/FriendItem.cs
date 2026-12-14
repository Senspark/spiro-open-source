using System.Threading.Tasks;
using Spiro.Home;
using Spiro.Localization;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

public class FriendItem : MonoBehaviour
{
    private const string MutualFriendsKey = "mutual_friends_count";
    // Offline notice shown when any row action is tapped without a connection.
    private const string NoConnectionTitleKey   = "no_connection_title";
    private const string NoConnectionMessageKey = "no_connection_message";

    [SerializeField] private Button btnDelete;
    [SerializeField] private Button btnAvatar;
    [SerializeField] private Button btnFollow;
    [SerializeField] private Button btnFollowing;
    [SerializeField] private AvatarRenderer  avatarRenderer;
    [SerializeField] private TMP_Text nameText;
    [SerializeField] private TMP_Text mutualFriendText;
    
    private FindFriendUser User { get; set; }
    
    public string GuestName => User?.GuestName;
    
    private PopupFindFriend _popupFindFriend;
    private System.Action<FriendItem> _onDeletedCallback;
    private bool _isFollowInFlight;
    private bool _isDismissInFlight;
    private bool IsRequestInFlight => _isFollowInFlight || _isDismissInFlight;

    private void Awake()
    {
        // Shows another user's avatar — ignore AvatarManager.OnAvatarChanged (own avatar).
        if (avatarRenderer != null) avatarRenderer.AutoRefreshOnAvatarChanged = false;
    }

    private void Start()
    {
        btnDelete.onClick.AddListener(OnDeleteClicked);
        btnAvatar.onClick.AddListener(OnAvatarClicked);
        btnFollow.onClick.AddListener(OnFollowClicked);
        if (btnFollowing != null) btnFollowing.onClick.AddListener(OnUnfollowClicked);
    }

    /// <summary>
    /// Send dismiss_suggestion for the bound user. Ignored while another request is in flight,
    /// so the row can't be re-bound to another user before that result lands.
    /// </summary>
    private void OnDeleteClicked()
    {
        if (BlockedByNoConnection()) return;
        if (User == null)
        {
            LogManager.LogWarning("[FriendItem] OnDeleteClicked – no user bound, ignoring.");
            return;
        }
        if (IsRequestInFlight) return;
        VibrationHelper.Vibrate();
        _ = DismissAsync();
    }

    /// <summary>
    /// Only drop the row once the server confirms is_dismissed; on failure it stays where it is.
    /// Same re-bind guard as ToggleFollowAsync.
    /// </summary>
    private async Task DismissAsync()
    {
        if (ServerApiCall.Instance == null)
        {
            LogManager.LogWarning("[FriendItem] DismissAsync – ServerApiCall.Instance is null.");
            return;
        }

        var guestName = User.GuestName;
        SetDismissInFlight(true);

        var resp = await ServerApiCall.Instance.DismissSuggestion(guestName);

        SetDismissInFlight(false);
        if (!isActiveAndEnabled || User == null || User.GuestName != guestName) return;

        if (resp.Success && resp.Data?.IsDismissed == true)
        {
            _popupFindFriend?.OnFriendDeleted(this);
            _onDeletedCallback?.Invoke(this);
            return;
        }

        // TODO(dismiss-error): surface to the user once the error style for this screen is decided
        // (see TODO(profile-error)).
        LogManager.LogWarning(resp.Success
            ? $"[FriendItem] Dismiss {guestName} not applied: is_dismissed=false"
            : $"[FriendItem] Dismiss {guestName} failed: {resp.Error?.Code} – {resp.Error?.Message}");
    }

    private void SetDismissInFlight(bool isInFlight)
    {
        _isDismissInFlight = isInFlight;
        if (btnDelete != null) btnDelete.interactable = !isInFlight;
    }

    private void OnFollowClicked()
    {
        if (BlockedByNoConnection()) return;
        if (!CanToggleFollow("OnFollowClicked")) return;
        VibrationHelper.Vibrate();
        _ = ToggleFollowAsync(FollowAction.Follow);
    }

    private void OnUnfollowClicked()
    {
        if (BlockedByNoConnection()) return;
        if (!CanToggleFollow("OnUnfollowClicked")) return;
        VibrationHelper.Vibrate();
        _ = ToggleFollowAsync(FollowAction.Unfollow);
    }

    private static bool HasInternetConnection()
        => !CheatManager.IsForceNoConnection()
           && Application.internetReachability != NetworkReachability.NotReachable;

    /// <summary>
    /// When offline, show the no-connection notice and report that the action is blocked. Every row
    /// action (delete / avatar / follow / unfollow) hits the server or another scene, so each one
    /// calls this first.
    /// </summary>
    private static bool BlockedByNoConnection()
    {
        if (HasInternetConnection()) return false;
        PopupManager.Instance?.ShowNotification(NoConnectionTitleKey, NoConnectionMessageKey, "find_friend");
        return true;
    }

    private bool CanToggleFollow(string caller)
    {
        if (User == null)
        {
            LogManager.LogWarning($"[FriendItem] {caller} – no user bound, ignoring.");
            return false;
        }
        return !IsRequestInFlight;
    }

    /// <summary>
    /// Send add_friend / remove_friend for the bound user and, once the server confirms, flip the
    /// row's button between Follow and Following in place — the row keeps showing the same user, it
    /// is not dropped or refilled. The row may be hidden (delete) or re-bound to another user while
    /// awaiting, so the result is only applied if it still shows the user it was sent for; the
    /// buttons are always re-enabled though, so a re-bound row is never left dead.
    /// </summary>
    private async Task ToggleFollowAsync(FollowAction action)
    {
        if (ServerApiCall.Instance == null)
        {
            LogManager.LogWarning("[FriendItem] ToggleFollowAsync – ServerApiCall.Instance is null.");
            return;
        }

        var guestName = User.GuestName;
        SetFollowInFlight(true);

        var resp = await ServerApiCall.Instance.FollowUser(guestName, action);

        SetFollowInFlight(false);
        if (!isActiveAndEnabled || User == null || User.GuestName != guestName) return;

        if (resp.Success)
        {
            var isFollowing = action == FollowAction.Follow;
            // Keep the bound user and the shared cache in sync so the see-all list (and a later
            // re-render here) reflect the new state; the row stays put, just swaps its button.
            User = FindFriendCache.CloneWithFollowing(User, isFollowing);
            FindFriendCache.SetFollowing(guestName, isFollowing);
            RefreshFollowState(isFollowing);
            return;
        }

        // Target doesn't exist / is ourselves — not transient. TODO(follow-error): surface to
        // the user once the error style for this screen is decided (see TODO(profile-error)).
        LogManager.LogWarning(resp.Error?.Code == ErrorCodes.InvalidRequestData
            ? $"[FriendItem] {action} {guestName} rejected: {resp.Error.Message}"
            : $"[FriendItem] {action} {guestName} failed: {resp.Error?.Code} – {resp.Error?.Message}");
    }

    private void SetFollowInFlight(bool isInFlight)
    {
        _isFollowInFlight = isInFlight;
        if (btnFollow    != null) btnFollow.interactable    = !isInFlight;
        if (btnFollowing != null) btnFollowing.interactable = !isInFlight;
    }

    /// <summary>Show exactly one of the two buttons: Following when followed, Follow otherwise.</summary>
    private void RefreshFollowState(bool isFollowing)
    {
        if (btnFollow    != null) btnFollow.gameObject.SetActive(!isFollowing);
        if (btnFollowing != null) btnFollowing.gameObject.SetActive(isFollowing);
    }

    /// <summary>Open ProfileScene on the suggested user; PopupProfile fetches the profile itself.</summary>
    private void OnAvatarClicked()
    {
        if (BlockedByNoConnection()) return;
        if (User == null)
        {
            LogManager.LogWarning("[FriendItem] OnAvatarClicked – no user bound, ignoring.");
            return;
        }
        VibrationHelper.Vibrate();
        if (GameNavigationService.Instance != null) GameNavigationService.Instance.GoToUserProfile(User.GuestName);
        else LogManager.LogWarning("[FriendItem] OnAvatarClicked – GameNavigationService.Instance is null.");
    }

    /// <summary>Fill the row and activate it (PopupFindFriend hides every slot on enable first).</summary>
    public void Bind(FindFriendUser user, PopupFindFriend popupFindFriend)
    {
        BindInternal(user, popupFindFriend, null);
    }

    /// <summary>Fill the row and activate it with a custom delete callback (used by QuestScene Friend Suggestions).</summary>
    public void Bind(FindFriendUser user, System.Action<FriendItem> onDeleted)
    {
        BindInternal(user, null, onDeleted);
    }

    private void BindInternal(FindFriendUser user, PopupFindFriend popupFindFriend, System.Action<FriendItem> onDeleted)
    {
        User = user;
        _popupFindFriend = popupFindFriend;
        _onDeletedCallback = onDeleted;
        gameObject.SetActive(true);
        SetFollowInFlight(false);
        SetDismissInFlight(false);
        RefreshFollowState(user.IsFollowing);

        // guest_name is the fallback when the user never set a display name (open question in
        // docs/community.md whether it is always present).
        var displayName = user.UserName;
        if (nameText != null) nameText.text = Helpers.TruncateName(displayName);

        // Through LocalizedText (not .text) so the label gets the active language's font.
        var mutualFriendLocalized = LocalizedText.GetOrAdd(mutualFriendText);
        if (mutualFriendLocalized != null)
            mutualFriendLocalized.SetTextPlural(MutualFriendsKey, user.MutualFriends);

        SetAvatarFromServer(user.Avatar);
    }

    /// <summary>
    /// Server returns null avatar for users who never set one — ParseFromServer maps that to the
    /// default avatar, so a reused row never keeps the previous user's avatar.
    /// </summary>
    private void SetAvatarFromServer(string serverAvatar)
    {
        if (avatarRenderer == null) return;
        avatarRenderer.SetAvatarData(UserAvatarData.ParseFromServer(serverAvatar));
    }
}
