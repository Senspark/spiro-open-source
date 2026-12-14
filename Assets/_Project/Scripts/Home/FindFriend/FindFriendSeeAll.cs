using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Spiro.Shared;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// "See all" list for find_friend, fed a whole FindFriendResult (up to 50 users). The list is
/// virtualised: only enough FriendSeeAllItem rows to cover the viewport (+ BufferRows, capped at
/// MaxPoolSize) are spawned under content. Content is sized as if every row existed; while
/// scrolling, a row that left the viewport is re-bound to the user index that just entered it
/// and moved to that index's slot (RecycledListMath owns the index maths).
///
/// Opened via GameNavigationService.GoToFindFriendSeeAll (PopupFindFriend "See all"); OnEnable
/// always re-fetches find_friend (the server drops users the player already follows, e.g. ones
/// followed on FindFriendScene) and writes the result to FindFriendCache, the single owner of the
/// find_friend result shared with PopupFindFriend; if the fetch fails the cached list is shown. A
/// confirmed follow is written to that cache, so it survives leaving and re-entering the screen
/// and is what FindFriendScene shows too. The row's Remove button calls dismiss_suggestion; once
/// the server confirms, DismissUser drops the user from the cache too, so it doesn't come back on
/// either screen.
///
/// Following a user does not remove its row: the row stays in place showing the Unfriend state
/// (OnRowFollowConfirmed just re-reads the cache so recycled rows keep the new state). A followed
/// user only leaves the list on the next refetch, when the server stops suggesting it.
///
/// content must not have a LayoutGroup / ContentSizeFitter — rows are positioned by hand. Any
/// that are present are disabled in Awake, and design-time children are deactivated.
/// </summary>
public class FindFriendSeeAll : MonoBehaviour
{
    /// <summary>Extra rows kept alive beyond what the viewport shows, so fast flicks never show a gap.</summary>
    private const int BufferRows = 2;

    /// <summary>Hard cap on live rows regardless of viewport size.</summary>
    private const int MaxPoolSize = 12;

    private const int Unbound = -1;

    [SerializeField] private ScrollRect scrollRect;
    [SerializeField] private RectTransform content;
    [SerializeField] private FriendSeeAllItem friendItemPrefab;

    [Tooltip("Shown while find_friend is fetched (only when nothing is cached yet); hidden once it answers (success or not). Optional.")]
    [SerializeField] private GameObject loadingOverlay;

    [Tooltip("Row height in content units. 0 = read from the prefab RectTransform.")]
    [SerializeField] private float itemHeight;

    [SerializeField] private float spacing;

    private readonly List<FriendSeeAllItem> _pool = new List<FriendSeeAllItem>();

    /// <summary>User index each pool slot currently shows; Unbound when it shows nothing.</summary>
    private int[] _boundIndex = Array.Empty<int>();

    private IReadOnlyList<FindFriendUser> _users = Array.Empty<FindFriendUser>();

    /// <summary>
    /// guest_names removed with the row's Remove button during this visit. Local only
    /// (FindFriendCache is untouched, same as PopupFindFriend's delete), reset on every OnEnable.
    /// </summary>
    private readonly HashSet<string> _dismissedGuestNames = new HashSet<string>();

    private int _poolSize;
    private bool _isInitialised;

    /// <summary>Bumped on every fetch so a late response from an earlier visit is dropped.</summary>
    private int _loadVersion;

    private float RowStep => itemHeight + spacing;

    private void Awake() => EnsureInitialised();

    /// <summary>
    /// One-off setup of content. Also run from SpawnFriendItem because it may be called on an
    /// inactive object (before Awake) by whoever opens the screen.
    /// </summary>
    private void EnsureInitialised()
    {
        if (_isInitialised || content == null) return;
        _isInitialised = true;

        if (itemHeight <= 0f && friendItemPrefab != null)
            itemHeight = ((RectTransform)friendItemPrefab.transform).rect.height;

        DisableAutoLayout();
        DeactivateDesignTimeChildren();
    }

    private void OnEnable()
    {
        if (scrollRect != null) scrollRect.onValueChanged.AddListener(OnScrolled);
        _dismissedGuestNames.Clear();

        // Reset now, not only after the fetch answers, so the previous visit's offset never shows.
        ScrollToTop();

        // Always fetch: the cache can still hold users followed on FindFriendScene (or deeper in
        // the back stack), which the server no longer returns as suggestions.
        _ = LoadAndSpawnAsync();
    }

    private void OnDisable()
    {
        if (scrollRect != null) scrollRect.onValueChanged.RemoveListener(OnScrolled);

        // A fetch still in flight drops its response once we're disabled, so it would never
        // hide the overlay itself.
        SetLoadingOverlay(false);
    }

    /// <summary>
    /// Fetch find_friend on every visit, cache it, render. On failure (or no ServerApiCall) the
    /// last cached list is rendered instead, so the screen is never blank when a result exists.
    /// </summary>
    private async Task LoadAndSpawnAsync()
    {
        // Hide the list and show the overlay up front (synchronously, before the first await) so the
        // previous visit's rows never flash while find_friend is in flight. ShowContent() restores
        // both once the rows are spawned.
        SetContentActive(false);
        SetLoadingOverlay(true);

        if (ServerApiCall.Instance == null)
        {
            LogManager.LogWarning("[FindFriendSeeAll] ServerApiCall.Instance is null – cannot fetch find_friend.");
            ShowContent();
            return;
        }

        var version = ++_loadVersion;
        var resp = await ServerApiCall.Instance.FindFriend();

        // The player may have left the screen, or a newer visit started a fetch, while awaiting.
        // The overlay/content are left alone then: OnDisable already hid the overlay, or the newer
        // fetch owns both and will restore them when it finishes.
        if (!isActiveAndEnabled || version != _loadVersion) return;

        if (!resp.Success || resp.Data == null)
        {
            // TODO(findfriend-error): error UI pending the same decision as TODO(profile-error).
            LogManager.LogWarning($"[FindFriendSeeAll] find_friend failed: {resp.Error?.Code} – {resp.Error?.Message}");
        }
        else
        {
            FindFriendCache.Set(resp.Data);
        }

        ShowContent();
    }

    /// <summary>
    /// Spawn the rows for the current cache, then reveal the list and hide the overlay in that order,
    /// so the overlay only disappears once the content behind it is populated and ready to show.
    /// </summary>
    private void ShowContent()
    {
        SpawnFriendItem();
        SetLoadingOverlay(false);
        SetContentActive(true);
    }

    private void SetLoadingOverlay(bool isActive)
    {
        if (loadingOverlay != null) loadingOverlay.SetActive(isActive);
    }

    private void SetContentActive(bool isActive)
    {
        if (content != null) content.gameObject.SetActive(isActive);
    }

    /// <summary>Show FindFriendCache.Users from the top. Safe to call again after the cache changed.</summary>
    public void SpawnFriendItem()
    {
        if (content == null || friendItemPrefab == null)
        {
            LogManager.LogWarning("[FindFriendSeeAll] content or friendItemPrefab is not assigned.");
            return;
        }
        EnsureInitialised();

        if (!FindFriendCache.HasResult) LogManager.LogWarning("[FindFriendSeeAll] SpawnFriendItem – nothing cached, showing empty list.");
        _users = VisibleUsers();

        Relayout();
        ScrollToTop();
        RefreshVisibleRows();
    }

    /// <summary>Resize the pool and content for the current _users and force every slot to re-bind on the next refresh.</summary>
    private void Relayout()
    {
        // Viewport height depends on the surrounding VerticalLayoutGroup, which may not have run
        // yet when this is called from OnEnable.
        Canvas.ForceUpdateCanvases();
        var viewportHeight = scrollRect != null && scrollRect.viewport != null ? scrollRect.viewport.rect.height : 0f;

        _poolSize = RecycledListMath.PoolSize(_users.Count, viewportHeight, RowStep, BufferRows, MaxPoolSize);
        EnsurePool(_poolSize);
        _boundIndex = CreateUnboundIndices(_poolSize);

        content.sizeDelta = new Vector2(content.sizeDelta.x, RecycledListMath.ContentHeight(_users.Count, RowStep, spacing));
    }

    private void OnScrolled(Vector2 _) => RefreshVisibleRows();

    /// <summary>Re-bind only the pool slots whose target user index changed since the last pass.</summary>
    private void RefreshVisibleRows()
    {
        if (_poolSize == 0) return;

        var first = RecycledListMath.FirstIndex(content.anchoredPosition.y, RowStep, _users.Count, _poolSize);
        var last = Mathf.Min(first + _poolSize, _users.Count);

        for (var index = first; index < last; index++)
        {
            var slot = RecycledListMath.SlotOf(index, _poolSize);
            if (_boundIndex[slot] == index) continue;

            _boundIndex[slot] = index;
            BindRow(_pool[slot], index);
        }
    }

    private void BindRow(FriendSeeAllItem row, int index)
    {
        var rect = (RectTransform)row.transform;
        rect.anchoredPosition = new Vector2(0f, RecycledListMath.RowOffset(index, RowStep));
        row.Init(_users[index], this);
    }

    /// <summary>
    /// Called by a row once add_friend / remove_friend is confirmed. Writes the new follow state
    /// to FindFriendCache and re-reads _users from it, so a recycled row re-binds with the new
    /// state instead of the stale snapshot.
    /// </summary>
    public void OnRowFollowConfirmed(FindFriendUser updated)
    {
        if (updated == null) return;
        FindFriendCache.SetFollowing(updated.GuestName, updated.IsFollowing);
        _users = VisibleUsers();
    }

    // ── Dismissed suggestion (row's Remove button) ──────────────────────────

    /// <summary>
    /// Called by the row once dismiss_suggestion succeeded: drop <paramref name="guestName"/> from
    /// FindFriendCache (so FindFriendScene won't show it either) and from this screen — the rows
    /// below move up one slot and the freed bottom slot is re-bound to the next user in the list.
    /// </summary>
    public void DismissUser(string guestName)
    {
        if (string.IsNullOrEmpty(guestName)) return;
        FindFriendCache.Remove(guestName);
        _dismissedGuestNames.Add(guestName);
        _users = VisibleUsers();
        RelayoutAfterRemoval();
    }

    /// <summary>FindFriendCache.Users minus the users removed on this screen this visit.</summary>
    private IReadOnlyList<FindFriendUser> VisibleUsers() => ExcludeGuestNames(FindFriendCache.Users, _dismissedGuestNames);

    /// <summary>
    /// New list of <paramref name="users"/> without those in <paramref name="excludedGuestNames"/>,
    /// order kept; the source list is never modified. Pure, covered by FindFriendSeeAllTests.
    /// </summary>
    public static IReadOnlyList<FindFriendUser> ExcludeGuestNames(IReadOnlyList<FindFriendUser> users, ICollection<string> excludedGuestNames)
    {
        if (users == null) return Array.Empty<FindFriendUser>();

        var kept = new List<FindFriendUser>(users.Count);
        foreach (var user in users)
        {
            var isExcluded = user != null && !string.IsNullOrEmpty(user.GuestName)
                             && excludedGuestNames != null && excludedGuestNames.Contains(user.GuestName);
            if (!isExcluded) kept.Add(user);
        }
        return kept;
    }

    /// <summary>Re-lay out after _users shrank, keeping the scroll position (clamped) instead of jumping to the top.</summary>
    private void RelayoutAfterRemoval()
    {
        // Hidden screen: OnEnable re-spawns from the cache, nothing to lay out now.
        if (!isActiveAndEnabled || content == null) return;

        Relayout();
        ClampScroll();
        RefreshVisibleRows();
    }

    /// <summary>After content shrinks the current scroll offset may point past the end — pull it back.</summary>
    private void ClampScroll()
    {
        var maxOffset = Mathf.Max(0f, content.sizeDelta.y - (scrollRect != null && scrollRect.viewport != null ? scrollRect.viewport.rect.height : 0f));
        if (content.anchoredPosition.y <= maxOffset) return;

        if (scrollRect != null) scrollRect.velocity = Vector2.zero;
        content.anchoredPosition = new Vector2(content.anchoredPosition.x, maxOffset);
    }

    /// <summary>Grow the pool to size (never shrinks; surplus rows are just hidden).</summary>
    private void EnsurePool(int size)
    {
        while (_pool.Count < size) _pool.Add(CreateRow());

        for (var i = 0; i < _pool.Count; i++)
            _pool[i].gameObject.SetActive(i < size);
    }

    private FriendSeeAllItem CreateRow()
    {
        var row = Instantiate(friendItemPrefab, content);
        row.gameObject.SetActive(true);
        var rect = (RectTransform)row.transform;

        // Anchor to the top-centre of content so RowOffset can be used as-is.
        rect.anchorMin = new Vector2(0.5f, 1f);
        rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        return row;
    }

    private void ScrollToTop()
    {
        if (content == null) return;
        if (scrollRect != null) scrollRect.velocity = Vector2.zero;
        content.anchoredPosition = new Vector2(content.anchoredPosition.x, 0f);
    }

    private static int[] CreateUnboundIndices(int size)
    {
        var indices = new int[size];
        for (var i = 0; i < size; i++) indices[i] = Unbound;
        return indices;
    }

    /// <summary>A LayoutGroup / ContentSizeFitter on content would fight the manual row positions.</summary>
    private void DisableAutoLayout()
    {
        var layoutGroup = content.GetComponent<LayoutGroup>();
        if (layoutGroup != null) layoutGroup.enabled = false;

        var sizeFitter = content.GetComponent<ContentSizeFitter>();
        if (sizeFitter != null) sizeFitter.enabled = false;
    }

    /// <summary>Hide the template row left in the scene for design purposes; the pool owns every live row.</summary>
    private void DeactivateDesignTimeChildren()
    {
        for (var i = 0; i < content.childCount; i++)
            content.GetChild(i).gameObject.SetActive(false);
    }
}
