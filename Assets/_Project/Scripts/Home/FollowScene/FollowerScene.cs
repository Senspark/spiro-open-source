using System.Collections.Generic;
using System.Threading.Tasks;
using Spiro.Localization;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

/// <summary>Which list FollowScene shows. Public so GameNavigationService can pick the opening tab.</summary>
public enum FollowListTab { Following, Follower }

/// <summary>
/// Following / follower lists of one user. Opened via GameNavigationService.GoToFollowList
/// (PopupProfile's following / follower buttons); OnEnable reads the profile + tab from there.
/// Init(profile, tab) says whose lists to show; the first
/// page of both lists is fetched via FollowDataLoader (which handles the own-profile /
/// my_profile detection) and kept in _followData.
///
/// Two tabs (btnFollowing / btnFollower) pick which list of _followData is shown; the active
/// tab's button gets blueBtnSprite, the other grayBtnSprite. Rows are spawned directly (one
/// FollowerItem per user, reused across tab switches) — no virtualisation, since only the first
/// page is shown for now.
/// </summary>
public class FollowerScene : MonoBehaviour
{
    private const FollowListTab DefaultTab = FollowListTab.Following;
    private const string OwnTitleKey   = "my_friends";
    private const string OtherTitleKey = "user_friends";
    /// <summary>Follower-count title key ("Follower(s)") — the "(…)" marker is resolved per count (see SetFollowerTitle).</summary>
    private const string FollowerTitleKey = "follower";
    // Offline notice shown when a tab is tapped without a connection.
    private const string NoConnectionTitleKey   = "no_connection_title";
    private const string NoConnectionMessageKey = "no_connection_message";

    [SerializeField] private Sprite blueBtnSprite;
    [SerializeField] private Sprite grayBtnSprite;
    
    [SerializeField] private ScrollRect scrollRect;
    [SerializeField] private Transform content;
    [SerializeField] private GameObject followerItemPrefab;

    // Shown while the follow_data request is in flight; hidden once it answers (success or not).
    [SerializeField] private GameObject loadingOverlay;

    [SerializeField] private Button btnFollowing;
    [SerializeField] private Button btnFollower;
    
    [SerializeField] private TMP_Text followerTitle;

    // "My Friends" on the own lists, "<user_name>'s friends" on someone else's (see ApplyTitle).
    [SerializeField] private TMP_Text titleText;
    
    [SerializeField] private GameObject contentArea;
    [SerializeField] private GameObject noConnectionArea;

    private LocalizedText _titleLocalized;
    private LocalizedText _followerTitleLocalized;

    /// <summary>Whose lists are shown; null until Init.</summary>
    private UserProfileResult _userProfile;

    /// <summary>Last successful follow_data page for _userProfile; null while loading or after a failure.</summary>
    private FollowDataResult _followData;

    /// <summary>Bumped on every load so a late response for a previous user/visit is dropped.</summary>
    private int _loadVersion;

    private FollowListTab _currentTab = DefaultTab;

    /// <summary>Rows instantiated so far; surplus rows are deactivated, never destroyed.</summary>
    private readonly List<FollowerItem> _rows = new List<FollowerItem>();

    // List block (the ScrollRect's parent) and the layout group it lives in (ContentArea). The
    // ContentArea VerticalLayoutGroup doesn't control child height, so the prefab's fixed list
    // height would overflow below the scene — under the banner ad — once the banner shrinks the
    // safe zone. FitListToContentArea resizes it to the space actually left. See docs/community.md.
    private RectTransform _listArea;
    private RectTransform _contentArea;
    private VerticalLayoutGroup _contentAreaLayout;

    private void Awake()
    {
        // Added at runtime when the prefab has none, so the title gets the active language's font.
        _titleLocalized = LocalizedText.GetOrAdd(titleText);
        _followerTitleLocalized = LocalizedText.GetOrAdd(followerTitle);

        ResolveListLayout();

        // Any row left under content in the prefab is a design-time template; this scene owns every live row.
        if (content == null) return;
        for (var i = 0; i < content.childCount; i++) content.GetChild(i).gameObject.SetActive(false);
    }

    private void Start()
    {
        btnFollowing.onClick.AddListener(() => OnTabClicked(FollowListTab.Following));
        btnFollower.onClick.AddListener(() => OnTabClicked(FollowListTab.Follower));
        ApplyTabSprites();
    }

    private void OnEnable()
    {
        var nav = GameNavigationService.Instance;
        if (nav == null || nav.FollowSceneProfile == null)
        {
            LogManager.LogWarning("[FollowerScene] OnEnable – no FollowSceneProfile set, nothing to show.");
            return;
        }
        FitListToContentArea();
        // Reset now, not only after the fetch answers, so the previous visit's offset never shows.
        ScrollToTop();
        Init(nav.FollowSceneProfile, nav.FollowSceneTab);
    }

    private static bool HasInternetConnection()
        => !CheatManager.IsForceNoConnection()
           && Application.internetReachability != NetworkReachability.NotReachable;

    /// <summary>Show the follow lists when online, the offline notice when not.</summary>
    private void ApplyConnectionState(bool hasConnection)
    {
        if (contentArea != null) contentArea.SetActive(hasConnection);
        if (noConnectionArea != null) noConnectionArea.SetActive(!hasConnection);
    }

    // Fires when the scene root is resized — including the banner ad showing/hiding, which moves
    // the safe zone's bottom edge that this scene is stretched inside.
    private void OnRectTransformDimensionsChange()
    {
        if (isActiveAndEnabled) FitListToContentArea();
    }

    private void ResolveListLayout()
    {
        _listArea = scrollRect != null ? scrollRect.transform.parent as RectTransform : null;
        _contentArea = _listArea != null ? _listArea.parent as RectTransform : null;
        _contentAreaLayout = _contentArea != null ? _contentArea.GetComponent<VerticalLayoutGroup>() : null;
        if (_contentAreaLayout == null)
            LogManager.LogWarning("[FollowerScene] ResolveListLayout – list area / ContentArea layout not found; list height won't follow the banner.");
    }

    /// <summary>
    /// Give the list block exactly the height ContentArea has left after its padding, its other
    /// laid-out children (the tab buttons) and spacing, so the last rows stay above the banner ad.
    /// </summary>
    private void FitListToContentArea()
    {
        if (_contentAreaLayout == null || _listArea == null) return;

        float used = _contentAreaLayout.padding.vertical;
        var laidOutCount = 0;
        foreach (RectTransform child in _contentArea)
        {
            if (!child.gameObject.activeSelf) continue;
            var element = child.GetComponent<LayoutElement>();
            if (element != null && element.ignoreLayout) continue;
            laidOutCount++;
            if (child != _listArea) used += child.rect.height;
        }
        used += _contentAreaLayout.spacing * Mathf.Max(0, laidOutCount - 1);

        var height = Mathf.Max(0f, _contentArea.rect.height - used);
        if (Mathf.Approximately(_listArea.rect.height, height)) return;

        _listArea.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        LayoutRebuilder.MarkLayoutForRebuild(_contentArea);
    }

    private void OnDisable()
    {
        // A fetch still in flight drops its response once we're disabled, so it would never
        // hide the overlay itself.
        SetLoadingOverlay(false);
    }

    /// <summary>
    /// Set the user whose lists to show, open on <paramref name="tab"/> and fetch the first page.
    /// Always fires the request — this only runs from OnEnable, and _loadVersion drops any response
    /// from an earlier call, so there is nothing to gate on.
    /// </summary>
    private void Init(UserProfileResult userProfile, FollowListTab tab = DefaultTab)
    {
        if (userProfile == null)
        {
            LogManager.LogWarning("[FollowerScene] Init – userProfile is null, ignoring.");
            return;
        }

        _userProfile = userProfile;
        _followData = null;
        _currentTab = tab;
        ApplyTitle(userProfile);
        ApplyTabSprites();
        ClearRows();

        // No connection → show the offline notice instead of the (empty, just-cleared) list, and
        // skip the fetch that would only fail anyway. The title and tabs above still render so the
        // header reflects whose lists these are.
        var hasConnection = HasInternetConnection();
        ApplyConnectionState(hasConnection);
        if (!hasConnection) return;

        _ = LoadFollowDataAsync();
    }

    private async Task LoadFollowDataAsync()
    {
        var version = ++_loadVersion;
        SetLoadingOverlay(true);
        var resp = await FollowDataLoader.LoadAsync(_userProfile.GuestName);

        // The player may have left the screen, or Init ran again for another user, while awaiting.
        // The overlay is left alone then: OnDisable already hid it, or the newer load owns it.
        if (!isActiveAndEnabled || version != _loadVersion) return;

        // Server answered — hide the overlay whether the call succeeded or failed.
        SetLoadingOverlay(false);

        if (!resp.Success || resp.Data == null)
        {
            // TODO(follow-error): error UI pending the same decision as TODO(profile-error).
            LogManager.LogWarning($"[FollowerScene] follow_data failed: {resp.Error?.Code} – {resp.Error?.Message}");
            return;
        }

        _followData = resp.Data;
        SpawnFollowerItem(CurrentTabUsers());
    }

    /// <summary>
    /// Own lists → "my_friends"; another user's → "user_friends" with their name (user_name,
    /// falling back to guest_name, truncated like the rest of the community UI). Goes through
    /// LocalizedText so it gets the active language's font and a language switch re-formats it in place.
    /// </summary>
    private void ApplyTitle(UserProfileResult profile)
    {
        SetFollowerTitle(profile.Follower);

        if (_titleLocalized == null) return;

        var isOwn = profile.GuestName == UserService.Instance?.GetGuestName();
        if (isOwn)
        {
            _titleLocalized.SetText(OwnTitleKey);
            return;
        }

        var name = Helpers.TruncateName(profile.UserName ?? profile.GuestName ?? "");
        _titleLocalized.SetText(OtherTitleKey, name);
    }

    /// <summary>
    /// Keep the follower-count title's singular/plural form in sync with the count: singular when
    /// <paramref name="followerCount"/> &lt;= 1, plural when &gt; 1. The title key ("follower" =
    /// "Follower(s)") carries a parenthesized plural marker, so the plural suffix is whatever the
    /// active language's JSON spells inside the "(…)" — en "(s)", de "(e)", etc. — never a hardcoded
    /// "s". Any language without a marker (zh/ja/ko/vi/…) just passes through unchanged.
    /// </summary>
    private void SetFollowerTitle(int followerCount)
    {
        if (_followerTitleLocalized != null) _followerTitleLocalized.SetTextPlural(FollowerTitleKey, followerCount);
    }

    private void SetLoadingOverlay(bool isActive)
    {
        if (loadingOverlay != null) loadingOverlay.SetActive(isActive);
    }

    // ── Tabs ────────────────────────────────────────────────────────────────

    private void OnTabClicked(FollowListTab tab)
    {
        if (tab == _currentTab) return;

        // Switching tabs needs the connection (the other tab's list was never loaded offline, or a
        // reconnect is needed to fetch it) — tell the player instead of flipping to an empty list.
        if (!HasInternetConnection())
        {
            PopupManager.Instance?.ShowNotification(NoConnectionTitleKey, NoConnectionMessageKey, "follow_scene");
            return;
        }

        VibrationHelper.Vibrate();
        _currentTab = tab;
        // Keep the nav state in step so back-navigation returns to this tab (see docs/community.md).
        GameNavigationService.Instance?.SetFollowSceneTab(tab);
        ApplyTabSprites();
        SpawnFollowerItem(CurrentTabUsers());
    }

    /// <summary>Empty while follow_data has not arrived yet, so switching tabs early just clears the list.</summary>
    private IReadOnlyList<UserProfileResult> CurrentTabUsers()
    {
        if (_followData == null) return new List<UserProfileResult>();
        return _currentTab == FollowListTab.Following ? _followData.Following : _followData.Follower;
    }

    private void ApplyTabSprites()
    {
        SetButtonSprite(btnFollowing, _currentTab == FollowListTab.Following);
        SetButtonSprite(btnFollower,  _currentTab == FollowListTab.Follower);
    }

    private void SetButtonSprite(Button button, bool isActive)
    {
        if (button == null || button.image == null) return;
        button.image.sprite = isActive ? blueBtnSprite : grayBtnSprite;
    }

    // ── Rows ────────────────────────────────────────────────────────────────

    /// <summary>Hide every row while a fetch is in flight, so the previous user's list never lingers.</summary>
    private void ClearRows()
    {
        foreach (var row in _rows) row.gameObject.SetActive(false);
    }

    /// <summary>Show exactly these users, in order. Existing rows are reused; extra ones hidden.</summary>
    private void SpawnFollowerItem(IReadOnlyList<UserProfileResult> users)
    {
        if (content == null || followerItemPrefab == null)
        {
            LogManager.LogWarning("[FollowerScene] content or followerItemPrefab is not assigned.");
            return;
        }

        var count = users?.Count ?? 0;

        for (var i = 0; i < count; i++)
        {
            var row = i < _rows.Count ? _rows[i] : CreateRow();
            if (row == null) return;
            row.gameObject.SetActive(true);
            row.Init(users[i], _currentTab, this);
        }

        for (var i = count; i < _rows.Count; i++) _rows[i].gameObject.SetActive(false);

        // Layout runs this frame; force it so the new content height is known, then pin to the top
        // so a fresh list (data arrived / tab switched) never keeps the previous scroll offset.
        Canvas.ForceUpdateCanvases();
        ScrollToTop();
    }

    /// <summary>
    /// Reset the list to the top. Mirrors FindFriendSeeAll.ScrollToTop — called on every (re)open
    /// (OnEnable) and whenever the list is repopulated (data arrived / tab switched), so the previous
    /// visit's or tab's scroll offset never lingers. verticalNormalizedPosition = 1 is the top.
    /// </summary>
    private void ScrollToTop()
    {
        if (scrollRect == null) return;
        scrollRect.velocity = Vector2.zero;
        scrollRect.verticalNormalizedPosition = 1f;
    }

    /// <summary>
    /// A row's follow/unfollow was confirmed by the server: swap that user into _followData (both
    /// lists — the same user can be in following and follower), so switching tabs re-binds rows
    /// with the new state instead of the stale first-page snapshot. Builds new lists; the previous
    /// result object is left untouched.
    /// </summary>
    public void OnRowFollowConfirmed(UserProfileResult updated)
    {
        if (_followData == null || updated == null) return;

        _followData = new FollowDataResult
        {
            Following           = ReplaceByGuestName(_followData.Following, updated),
            Follower            = ReplaceByGuestName(_followData.Follower, updated),
            FollowingTotal      = _followData.FollowingTotal,
            FollowerTotal       = _followData.FollowerTotal,
            HasMoreFollowing    = _followData.HasMoreFollowing,
            HasMoreFollower     = _followData.HasMoreFollower,
            NextFollowingCursor = _followData.NextFollowingCursor,
            NextFollowerCursor  = _followData.NextFollowerCursor,
        };
    }

    private static List<UserProfileResult> ReplaceByGuestName(List<UserProfileResult> source, UserProfileResult updated)
    {
        var result = new List<UserProfileResult>(source.Count);
        foreach (var user in source)
            result.Add(user.GuestName == updated.GuestName ? updated : user);
        return result;
    }

    private FollowerItem CreateRow()
    {
        var go = Instantiate(followerItemPrefab, content);
        var row = go.GetComponent<FollowerItem>();
        if (row == null)
        {
            LogManager.LogError("[FollowerScene] followerItemPrefab has no FollowerItem component.");
            Destroy(go);
            return null;
        }
        _rows.Add(row);
        return row;
    }
}
