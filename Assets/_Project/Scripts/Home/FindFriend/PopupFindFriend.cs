using System.Collections.Generic;
using System.Threading.Tasks;
using Spiro.Home;
using Spiro.Shared;
using UnityEngine;
using Utilities;
using UnityEngine.UI;

/// <summary>
/// FindFriendScene root. Shows the top find_friend suggestions (one FriendItem per slot in
/// listFriendItems; "See all" is for the full list).
///
/// This screen owns fetching the find_friend result: every OnEnable (opened from PopupProfile's
/// Add Friend, or returned to through the community back stack) re-fetches and writes the result
/// to FindFriendCache, the single store shared with FindFriendSeeAll. The see-all screen renders
/// that same cache. If a fetch fails the last cached list is shown so the screen is never blank
/// when a result exists. The list is rendered in server order and never re-sorted
/// (see docs/community.md).
/// </summary>
public class PopupFindFriend : MonoBehaviour
{
	// Shown when a not-yet-built entry point (phone book / search / share link) is tapped.
	private const string ComingSoonTitleKey   = "coming_soon_title";
	private const string ComingSoonMessageKey = "coming_soon_message";
	// Offline notice shown when "See all" is tapped without a connection.
	private const string NoConnectionTitleKey   = "no_connection_title";
	private const string NoConnectionMessageKey = "no_connection_message";

	[SerializeField] private AvatarRenderer avatarRenderer;
    [SerializeField] private Button btnPhoneBook;
    [SerializeField] private Button btnSearchByName;
    [SerializeField] private Button btnShareInviteLink;
    [SerializeField] private Button btnSeeAll;
    [SerializeField] private List<FriendItem> listFriendItems;
    [SerializeField] private GameObject loadingOverlay;
    [SerializeField] private ScrollRect scrollRect;

    [SerializeField] private GameObject contentArea;
    [SerializeField] private GameObject noConnectionArea;

    /// <summary>
    /// guest_names deleted or followed during this visit — never put back into a slot. Local
    /// only (FindFriendCache is untouched), so it is reset on every OnEnable.
    /// </summary>
    private readonly HashSet<string> _dismissedGuestNames = new HashSet<string>();

    private void Start()
    {
        // Phone book and share-invite-link aren't built yet — show the coming-soon notice instead
        // of doing nothing on tap.
        btnPhoneBook.onClick.AddListener(ShowComingSoon);
        btnShareInviteLink.onClick.AddListener(ShowComingSoon);

        btnSearchByName.onClick.AddListener(OnSearchByNameClicked);
        btnSeeAll.onClick.AddListener(OnSeeAllClicked);
    }

    private static void ShowComingSoon()
    {
        VibrationHelper.Vibrate();
        PopupManager.Instance?.ShowNotification(ComingSoonTitleKey, ComingSoonMessageKey, "find_friend");
    }

    /// <summary>
    /// Open FindFriendSearchScene. Unlike "See all" this does not require a cached result up front —
    /// the search screen fetches find_friend itself on enable (like FindFriendSeeAll) — so only the
    /// connection is checked here (an offline fetch would just fail).
    /// </summary>
    private void OnSearchByNameClicked()
    {
        if (!HasInternetConnection())
        {
            PopupManager.Instance?.ShowNotification(NoConnectionTitleKey, NoConnectionMessageKey, "find_friend");
            return;
        }
        VibrationHelper.Vibrate();
        if (GameNavigationService.Instance != null) GameNavigationService.Instance.GoToFindFriendSearch();
        else LogManager.LogWarning("[PopupFindFriend] OnSearchByNameClicked – GameNavigationService.Instance is null.");
    }

    /// <summary>
    /// Hand the cached list to FindFriendSeeAllScene. Ignored while the first fetch is still in
    /// flight or failed — there is nothing to show yet.
    /// </summary>
    private void OnSeeAllClicked()
    {
        // No connection → the see-all screen would only fail to (re)fetch; tell the player instead.
        if (!HasInternetConnection())
        {
            PopupManager.Instance?.ShowNotification(NoConnectionTitleKey, NoConnectionMessageKey, "find_friend");
            return;
        }

        if (!FindFriendCache.HasResult)
        {
            LogManager.LogWarning("[PopupFindFriend] See all tapped before find_friend loaded – ignoring.");
            return;
        }
        VibrationHelper.Vibrate();
        if (GameNavigationService.Instance != null) GameNavigationService.Instance.GoToFindFriendSeeAll();
        else LogManager.LogWarning("[PopupFindFriend] OnSeeAllClicked – GameNavigationService.Instance is null.");
    }

    private void OnEnable()
    {
        // Start every visit with all slots hidden; FriendItem.Bind re-activates the ones it fills.
        HideAllItems();
        _dismissedGuestNames.Clear();
        ResetScrollPosition();
        RefreshAvatar();

        // No connection → show the offline area instead of the (empty) list, and skip the fetch
        // that would only fail anyway.
        var hasConnection = HasInternetConnection();
        ApplyConnectionState(hasConnection);
        if (!hasConnection) return;

        // FindFriendScene owns fetching the suggestions: every visit — opened from PopupProfile's
        // Add Friend or returned to through the back stack — re-fetches so the list is always
        // fresh (the see-all screen just renders the same cache). On failure the last cached list
        // is shown so the screen is never blank when a result exists.
        _ = LoadSuggestionsAsync();
    }

    private static bool HasInternetConnection()
        => !CheatManager.IsForceNoConnection()
           && Application.internetReachability != NetworkReachability.NotReachable;

    /// <summary>Show the suggestion content when online, the offline notice when not.</summary>
    private void ApplyConnectionState(bool hasConnection)
    {
        if (contentArea != null) contentArea.SetActive(hasConnection);
        if (noConnectionArea != null) noConnectionArea.SetActive(!hasConnection);
    }

    /// <summary>
    /// Push the player's saved avatar into the header renderer on every visit, so a change made
    /// elsewhere (PopupAvatar) is reflected even though the renderer's Start() runs only once.
    /// Mirrors HomeSceneManager.RefreshScene.
    /// </summary>
    private void RefreshAvatar()
    {
        if (avatarRenderer != null && AvatarManager.Instance != null)
            avatarRenderer.SetAvatarData(AvatarManager.Instance.GetData());
    }

    private void OnDisable()
    {
        // A fetch still in flight drops its response once we're disabled, so it would never
        // hide the overlay itself.
        SetLoadingOverlay(false);
    }

    private async Task LoadSuggestionsAsync()
    {
        if (ServerApiCall.Instance == null)
        {
            LogManager.LogWarning("[PopupFindFriend] ServerApiCall.Instance is null – cannot fetch find_friend.");
            return;
        }

        SetLoadingOverlay(true);
        var resp = await ServerApiCall.Instance.FindFriend();

        // The player may have left the screen while awaiting; OnDisable already hid the overlay.
        if (!isActiveAndEnabled) return;

        // Server answered — hide the overlay whether the call succeeded or failed.
        SetLoadingOverlay(false);

        if (!resp.Success || resp.Data == null)
        {
            // TODO(findfriend-error): error UI pending the same decision as TODO(profile-error).
            // The error is only logged; fall back to the last cached list so the screen is never
            // blank when a result exists.
            LogManager.LogWarning($"[PopupFindFriend] find_friend failed: {resp.Error?.Code} – {resp.Error?.Message}");
            if (FindFriendCache.HasResult) RenderSuggestions(FindFriendCache.Users);
            return;
        }

        FindFriendCache.Set(resp.Data);
        RenderSuggestions(FindFriendCache.Users);
    }

    /// <summary>
    /// Called from FriendItem once dismiss_suggestion succeeded: drop the user from FindFriendCache
    /// (so the see-all screen won't show it either), then refill the slot.
    /// </summary>
    public void OnFriendDeleted(FriendItem item)
    {
        if (item == null) return;
        FindFriendCache.Remove(item.GuestName);
        DismissAndRefill(item);
    }

    /// <summary>
    /// Push the row to the bottom, then re-bind it to the next cached user not already on screen
    /// (server order). With nobody left the row just stays hidden.
    /// </summary>
    private void DismissAndRefill(FriendItem item)
    {
        if (item == null) return;

        var guestName = item.GuestName;
        if (!string.IsNullOrEmpty(guestName)) _dismissedGuestNames.Add(guestName);
        DismissItem(item);

        var next = PickNextSuggestion(FindFriendCache.Users, BuildExcludedGuestNames());
        if (next != null) item.Bind(next, this);
    }

    /// <summary>guest_names that must not fill a slot: dismissed this visit or already shown.</summary>
    private HashSet<string> BuildExcludedGuestNames()
    {
        var excluded = new HashSet<string>(_dismissedGuestNames);
        foreach (var slot in listFriendItems)
            if (slot.gameObject.activeSelf && !string.IsNullOrEmpty(slot.GuestName)) excluded.Add(slot.GuestName);
        return excluded;
    }

    /// <summary>
    /// First user in <paramref name="users"/> (server order) that is not followed and not in
    /// <paramref name="excludedGuestNames"/>; null when there is none. Pure, covered by
    /// PopupFindFriendTests.
    /// </summary>
    public static FindFriendUser PickNextSuggestion(IReadOnlyList<FindFriendUser> users, ICollection<string> excludedGuestNames)
    {
        if (users == null) return null;
        foreach (var user in users)
            if (IsSuggestable(user, excludedGuestNames)) return user;
        return null;
    }

    private static bool IsSuggestable(FindFriendUser user, ICollection<string> excludedGuestNames)
        => user != null
           && !user.IsFollowing
           && (string.IsNullOrEmpty(user.GuestName) || excludedGuestNames == null || !excludedGuestNames.Contains(user.GuestName));

    /// <summary>
    /// Hide the row and push it to the bottom of both the hierarchy and listFriendItems, so the
    /// remaining rows close the gap and the next render still fills slots in visual order.
    /// </summary>
    private void DismissItem(FriendItem item)
    {
        if (item == null) return;

        item.gameObject.SetActive(false);
        item.transform.SetAsLastSibling();

        var reordered = new List<FriendItem>(listFriendItems);
        if (reordered.Remove(item)) reordered.Add(item);
        listFriendItems = reordered;
    }

    private void HideAllItems()
    {
        foreach (var item in listFriendItems) item.gameObject.SetActive(false);
    }

    /// <summary>
    /// Fill slots in order with suggestable users (same filter as the refill, so a user followed
    /// on the see-all screen doesn't come back here).
    /// </summary>
    private void RenderSuggestions(IReadOnlyList<FindFriendUser> users)
    {
        var slot = 0;
        foreach (var user in users)
        {
            if (slot >= listFriendItems.Count) break;
            if (!IsSuggestable(user, _dismissedGuestNames)) continue;
            listFriendItems[slot++].Bind(user, this);
        }
    }

    /// <summary>Scroll back to the top-left so every visit starts at the first suggestion.</summary>
    private void ResetScrollPosition()
    {
        if (scrollRect == null) return;
        scrollRect.StopMovement();
        scrollRect.normalizedPosition = new Vector2(0f, 1f);
    }

    private void SetLoadingOverlay(bool isActive)
    {
        if (loadingOverlay != null) loadingOverlay.SetActive(isActive);
    }
}
