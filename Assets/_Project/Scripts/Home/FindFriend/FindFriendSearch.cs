using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Spiro.Localization;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

/// <summary>
/// Search-by-name screen for find_friend. Opened via GameNavigationService.GoToFindFriendSearch
/// (PopupFindFriend "Search by name").
///
/// On every OnEnable it re-fetches find_friend (up to 50 users) and writes the result to
/// FindFriendCache — the single owner of the find_friend result shared with PopupFindFriend /
/// FindFriendSeeAll — then renders it, exactly like FindFriendSeeAll. If the fetch fails the last
/// cached list is shown so the screen is never blank when a result exists.
///
/// Submitting the search field (Enter / keyboard search, query at least MinSearchChars long) calls
/// api/community/search and renders the matches into the same list, replacing the find_friend view
/// until the screen is re-opened. Typing alone never fires a request — the search is submit-only.
/// When a render (initial load or search) has no users, the list is hidden and noResultArea is
/// shown instead.
///
/// Search results are windowed, not shown all at once. The server pages its matches (a page of
/// users plus max_user / has_more / next_cursor); the client accumulates those pages in
/// _searchResults and shows only the first InitialSearchVisible (7). Each loadMore tap reveals
/// LoadMoreStep (5) more, fetching the next page (resending the keyword with next_cursor) only when
/// the window outruns the accumulated list and has_more is still true. loadMore hides once every
/// match (max_user) is shown. The header count is always max_user, not the rendered window size.
///
/// The list is virtualised the same way as FindFriendSeeAll: only enough FriendSearchItem rows to
/// cover the viewport (+ BufferRows, capped at MaxPoolSize) are spawned under content; content is
/// sized as if every row existed and rows are recycled as they leave the viewport (RecycledListMath
/// owns the index maths).
///
/// content must not have a LayoutGroup / ContentSizeFitter — rows are positioned by hand. Any that
/// are present are disabled in Awake, and design-time children are deactivated.
/// </summary>
public class FindFriendSearch : MonoBehaviour
{
    /// <summary>Extra rows kept alive beyond what the viewport shows, so fast flicks never show a gap.</summary>
    private const int BufferRows = 2;

    /// <summary>Hard cap on live rows regardless of viewport size.</summary>
    private const int MaxPoolSize = 12;

    private const int Unbound = -1;

    /// <summary>Searches only fire for queries at least this long (i.e. 3+ characters).</summary>
    private const int MinSearchChars = 3;

    /// <summary>How many search matches the list shows before the first loadMore tap.</summary>
    private const int InitialSearchVisible = 7;

    /// <summary>How many more matches each loadMore tap reveals.</summary>
    private const int LoadMoreStep = 5;

    // Offline notice shown when a search is submitted without a connection (mirrors FriendSearchItem's
    // row-action handling).
    private const string NoConnectionTitleKey   = "no_connection_title";
    private const string NoConnectionMessageKey = "no_connection_message";

    [SerializeField] private TMP_InputField searchInput;

    [Tooltip("Clears the search box. Hidden while the box is empty, shown once the user types. Optional.")]
    [SerializeField] private Button clearBtn;

    [Tooltip("Error label under the search box. Hidden by default; shows 'search_error_character' on a " +
             "too-short submit and 'search_error_server' on a failed search. Hidden again on any edit. Optional.")]
    [SerializeField] private TextMeshProUGUI warningTxt;

    [Tooltip("Header label above the list. Shows 'friend_suggestions' for the find_friend list, and " +
             "'user_found' (pluralised by result count: 0/1 singular, >1 plural) after a search. Optional.")]
    [SerializeField] private TextMeshProUGUI resultTxt;

    [SerializeField] private ScrollRect scrollRect;
    [SerializeField] private RectTransform content;
    [SerializeField] private FriendSearchItem friendItemPrefab;

    [Tooltip("Shown while find_friend is fetched (only when nothing is cached yet); hidden once it answers (success or not). Optional.")]
    [SerializeField] private GameObject loadingOverlay;

    [Tooltip("Shown instead of the list when the rendered result set is empty (e.g. a search with no matches). Optional.")]
    [SerializeField] private GameObject noResultArea;

    [Tooltip("Reveals LoadMoreStep (5) more search matches per tap, fetching the next server page when " +
             "the window outruns the cached list. Shown only while more matches remain; hidden for the " +
             "suggestions list and once every match is shown. Optional.")]
    [SerializeField] private Button loadMoreBtn;

    [Tooltip("Row height in content units. 0 = read from the prefab RectTransform.")]
    [SerializeField] private float itemHeight;

    [SerializeField] private float spacing;

    private readonly List<FriendSearchItem> _pool = new List<FriendSearchItem>();

    /// <summary>User index each pool slot currently shows; Unbound when it shows nothing.</summary>
    private int[] _boundIndex = Array.Empty<int>();

    private IReadOnlyList<FindFriendUser> _users = Array.Empty<FindFriendUser>();

    // --- Search pagination state (search mode only; untouched by the suggestions view) ---
    /// <summary>All search matches fetched so far for the current keyword, across pages. The visible
    /// window is the first <see cref="_searchVisibleCount"/> of these.</summary>
    private readonly List<FindFriendUser> _searchResults = new List<FindFriendUser>();
    /// <summary>How many of <see cref="_searchResults"/> are currently rendered.</summary>
    private int _searchVisibleCount;
    /// <summary>Server's total match count for the current keyword (max_user) — drives the header and the end-of-list check.</summary>
    private int _searchMaxUser;
    /// <summary>True while the server reports more pages beyond what we've fetched.</summary>
    private bool _searchHasMore;
    /// <summary>Cursor for the next page, or null/"" for none.</summary>
    private string _searchNextCursor;
    /// <summary>Current search keyword, resent (with a cursor) to fetch later pages.</summary>
    private string _searchKeyword;
    /// <summary>True while a loadMore page fetch is in flight, so taps don't stack requests.</summary>
    private bool _searchLoadingMore;

    private int _poolSize;
    private bool _isInitialised;

    /// <summary>LocalizedText on resultTxt (added at runtime if absent) so the header re-fonts and
    /// re-resolves on a language switch. Null when resultTxt isn't assigned.</summary>
    private LocalizedText _resultTxtLocalized;

    /// <summary>LocalizedText on warningTxt (added at runtime if absent) so the error re-resolves on a
    /// language switch. Null when warningTxt isn't assigned.</summary>
    private LocalizedText _warningTxtLocalized;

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

        _resultTxtLocalized = LocalizedText.GetOrAdd(resultTxt);
        _warningTxtLocalized = LocalizedText.GetOrAdd(warningTxt);

        // Force a visible, blinking caret while the search box is focused (same fix as the username
        // field — the native mobile overlay otherwise suppresses the in-field caret on device).
        InputFieldHelper.ConfigureVisibleCaret(searchInput);

        DisableAutoLayout();
        DeactivateDesignTimeChildren();
    }

    private void OnEnable()
    {
        if (scrollRect != null) scrollRect.onValueChanged.AddListener(OnScrolled);
        // onEndEdit is the reliable "finished editing" signal across input backends (Input Manager,
        // new Input System, and the on-device soft keyboard's Done/Search) — it fires on the same
        // Enter path as onSubmit for a single-line field, so we drive the search from it.
        if (searchInput != null)
        {
            // Open on a clean search box every visit (never the previous visit's query). Clear
            // without notify so it doesn't fire OnSearchChanged — LoadAndSpawnAsync below renders
            // the suggestions list anyway.
            searchInput.SetTextWithoutNotify(string.Empty);
            searchInput.onEndEdit.AddListener(OnSearchSubmit);
            // Restore the find_friend list the moment the box is cleared.
            searchInput.onValueChanged.AddListener(OnSearchChanged);
            // Hide the placeholder as soon as the field is focused, and bring it back only if the field
            // is left empty when focus is lost — TMP toggles the placeholder on text change, never on
            // focus, so an empty-but-focused field would otherwise keep showing it (same as
            // ChangeUsernamePopup).
            searchInput.onSelect.AddListener(OnInputSelected);
            searchInput.onDeselect.AddListener(OnInputDeselected);
            // Box opens empty (cleared above without notify) and unfocused, so show the placeholder.
            SetPlaceholderVisible(true);
        }
        if (loadMoreBtn != null) loadMoreBtn.onClick.AddListener(OnLoadMoreClicked);
        if (clearBtn != null) clearBtn.onClick.AddListener(OnClearClicked);

        // Box opens empty (cleared above without notify), so the clear button and error start hidden.
        SetClearButtonActive(false);
        HideWarning();

        // Reset now, not only after the fetch answers, so the previous visit's offset never shows.
        ScrollToTop();

        // Always fetch: the cache can still hold users followed elsewhere in the community flow,
        // which the server no longer returns as suggestions.
        _ = LoadAndSpawnAsync();
    }

    private void OnDisable()
    {
        if (scrollRect != null) scrollRect.onValueChanged.RemoveListener(OnScrolled);
        if (searchInput != null)
        {
            searchInput.onEndEdit.RemoveListener(OnSearchSubmit);
            searchInput.onValueChanged.RemoveListener(OnSearchChanged);
            searchInput.onSelect.RemoveListener(OnInputSelected);
            searchInput.onDeselect.RemoveListener(OnInputDeselected);
        }
        if (loadMoreBtn != null) loadMoreBtn.onClick.RemoveListener(OnLoadMoreClicked);
        if (clearBtn != null) clearBtn.onClick.RemoveListener(OnClearClicked);

        // A fetch still in flight drops its response once we're disabled, so it would never
        // hide the overlay itself.
        SetLoadingOverlay(false);
    }

    /// <summary>
    /// Fired on every keystroke. When the box is cleared (empty / whitespace only), restore the
    /// find_friend list the screen opened with — rendered straight from FindFriendCache, no
    /// re-fetch — and hide any warning (an empty box is not an error state; the box can only reach
    /// empty here by the user actively deleting/clearing it; OnEnable opens it empty without notify,
    /// so this never fires on open). Bumps _loadVersion so a search still in flight can't overwrite
    /// the restored list when it answers. Non-empty changes just dismiss a previous submit's error
    /// (the search itself runs on submit instead).
    /// </summary>
    private void OnSearchChanged(string raw)
    {
        // Show the clear button as soon as there's anything typed, hide it on an empty box.
        SetClearButtonActive(!string.IsNullOrEmpty(raw));

        if (!string.IsNullOrWhiteSpace(raw))
        {
            // Real content typed: dismiss any previous submit's error and wait for a submit.
            HideWarning();
            return;
        }

        // Box emptied by the user (X button or deleting all text): there's nothing to search, so
        // drop any previous warning rather than nag — an empty box is not an error state.
        HideWarning();
        ++_loadVersion;
        ResetSearchState();
        // Bumping _loadVersion orphans any in-flight fresh search, so it won't hide its own overlay —
        // clear it here as we drop back to the (synchronously rendered) suggestions list.
        SetLoadingOverlay(false);
        RenderSuggestions(FindFriendCache.Users);
    }

    /// <summary>
    /// Clear button tap: empty the search box. Setting the text (with notify) runs OnSearchChanged,
    /// which hides this button and restores the find_friend suggestions list.
    /// </summary>
    private void OnClearClicked()
    {
        if (searchInput == null)
        {
            VibrationHelper.Vibrate();
            return;
        }

        searchInput.text = string.Empty;
        // An empty box is not an error state, so make sure no stale warning lingers after the clear.
        HideWarning();
        // Tapping the button steals focus from the field (firing onDeselect, which would re-show the
        // placeholder on the now-empty box). Keep the user typing instead: re-focus the field — this
        // fires onSelect, which gives the tap haptic and hides the placeholder for the caret-on state.
        searchInput.ActivateInputField();
        SetPlaceholderVisible(false);
    }

    /// <summary>Focus gained: give the same tap haptic as ChangeUsernamePopup, then hide the
    /// placeholder so it doesn't sit behind the blinking caret.</summary>
    private void OnInputSelected(string _)
    {
        VibrationHelper.Vibrate();
        SetPlaceholderVisible(false);
    }

    /// <summary>Focus lost: restore the placeholder only when the box was left empty.</summary>
    private void OnInputDeselected(string value) => SetPlaceholderVisible(string.IsNullOrEmpty(value));

    // Toggle the placeholder GameObject (not just the Graphic's enabled flag, which TMP overwrites on
    // its own text-change pass) so focus-driven visibility isn't fought by the input field internals.
    private void SetPlaceholderVisible(bool visible)
    {
        if (searchInput != null && searchInput.placeholder != null)
            searchInput.placeholder.gameObject.SetActive(visible);
    }

    /// <summary>Clears the accumulated search pages so the next search starts a fresh window.</summary>
    private void ResetSearchState()
    {
        _searchResults.Clear();
        _searchVisibleCount = 0;
        _searchMaxUser = 0;
        _searchHasMore = false;
        _searchNextCursor = null;
        _searchKeyword = null;
        _searchLoadingMore = false;
    }

    /// <summary>
    /// Fired when the player finishes editing the search field. Only a genuine keyboard submit hits
    /// the server — never a cancel or a keyboard dismiss / focus loss:
    ///   - On device the soft keyboard raises onEndEdit for Done AND for Canceled / LostFocus, so we
    ///     accept only <see cref="TouchScreenKeyboard.Status.Done"/> (the Enter / Search / Go action
    ///     key). <c>touchScreenKeyboard</c> is null in the editor and on desktop, where onEndEdit
    ///     already means Enter was pressed (or the field lost focus, acceptable for testing).
    ///   - Escape / keyboard Cancel (<c>wasCanceled</c>) is always ignored.
    /// Then trims + lowercases the text and searches only when it is at least MinSearchChars long —
    /// shorter queries are ignored. Typing alone never fires a request.
    /// </summary>
    private void OnSearchSubmit(string raw)
    {
        if (searchInput != null)
        {
            if (searchInput.wasCanceled) return;

            var keyboard = searchInput.touchScreenKeyboard;
            if (keyboard != null && keyboard.status != TouchScreenKeyboard.Status.Done) return;
        }

        var query = (raw ?? string.Empty).Trim().ToLowerInvariant();
        // Empty box submitted (e.g. Enter on a cleared field): nothing to search and no error to
        // nag about — bail out and keep any warning hidden.
        if (query.Length == 0)
        {
            HideWarning();
            return;
        }
        if (query.Length < MinSearchChars)
        {
            LogManager.Log($"[FindFriendSearch] Search ignored – '{query}' must be at least {MinSearchChars} characters.");
            ShowWarning("search_error_character", MinSearchChars);
            return;
        }
        // The search hits the server, so refuse it while offline and tell the player why.
        if (BlockedByNoConnection()) return;
        LogManager.Log($"[FindFriendSearch] Submitting search '{query}'.");
        _ = SearchAsync(query, cursor: null, append: false);
    }

    /// <summary>
    /// loadMore tap: reveal LoadMoreStep more matches. If the window would run past what's cached and
    /// the server has more pages, fetch the next page first (and the reveal happens once it lands);
    /// otherwise just reveal up to the end of the cached list.
    /// </summary>
    private void OnLoadMoreClicked()
    {
        if (_searchLoadingMore) return; // a page fetch is already running

        var target = _searchVisibleCount + LoadMoreStep;
        if (target <= _searchResults.Count)
        {
            // Enough already cached — just widen the window.
            _searchVisibleCount = target;
            RenderSearchResults(scrollToTop: false);
        }
        else if (_searchHasMore)
        {
            // Need more rows than we hold; pull the next page (reveal applied on arrival).
            if (BlockedByNoConnection()) return;
            VibrationHelper.Vibrate();
            _ = SearchAsync(_searchKeyword, _searchNextCursor, append: true);
        }
        else
        {
            // No more pages — reveal whatever remains in the cached list.
            _searchVisibleCount = _searchResults.Count;
            RenderSearchResults(scrollToTop: false);
        }
    }

    private static bool HasInternetConnection()
        => !CheatManager.IsForceNoConnection()
           && Application.internetReachability != NetworkReachability.NotReachable;

    /// <summary>When offline, show the no-connection notice and report that the action is blocked.</summary>
    private static bool BlockedByNoConnection()
    {
        if (HasInternetConnection()) return false;
        PopupManager.Instance?.ShowNotification(NoConnectionTitleKey, NoConnectionMessageKey, "find_friend");
        return true;
    }

    /// <summary>
    /// Fetch one search page from api/community/search and render it.
    ///   - <paramref name="append"/> = false: a fresh search (<paramref name="cursor"/> null). Resets
    ///     the accumulated list and the visible window to InitialSearchVisible.
    ///   - <paramref name="append"/> = true: the next page for a loadMore tap. Appends to the
    ///     accumulated list and widens the window by LoadMoreStep once the page lands.
    /// A fresh search bumps _loadVersion (so a stale earlier response is dropped); an append rides the
    /// current version and verifies it after awaiting, so a search/clear started mid-fetch wins.
    /// On failure the current list is left untouched (only logged).
    /// </summary>
    private async Task SearchAsync(string keyword, string cursor, bool append)
    {
        if (ServerApiCall.Instance == null)
        {
            LogManager.LogWarning("[FindFriendSearch] SearchAsync – ServerApiCall.Instance is null.");
            return;
        }

        var version = append ? _loadVersion : ++_loadVersion;
        if (append) _searchLoadingMore = true;
        // Fresh search: show the spinner while waiting. loadMore keeps the current list on screen
        // (the _searchLoadingMore guard covers it), so it doesn't cover everything with the overlay.
        else SetLoadingOverlay(true);
        var resp = await ServerApiCall.Instance.SearchCommunity(keyword, cursor);
        if (append) _searchLoadingMore = false;

        // The player may have left the screen, or a newer load/search started, while awaiting. Leave
        // the overlay alone then — OnDisable hid it, or the newer request now owns it.
        if (!isActiveAndEnabled || version != _loadVersion) return;

        if (!resp.Success || resp.Data == null)
        {
            LogManager.LogWarning($"[FindFriendSearch] search '{keyword}' (cursor={cursor ?? "null"}) failed: {resp.Error?.Code} – {resp.Error?.Message}");
            if (!append) SetLoadingOverlay(false);
            ShowWarning("search_error_server");
            return;
        }

        var page = resp.Data.Users ?? new List<FindFriendUser>();
        if (append)
        {
            _searchResults.AddRange(page);
            // Apply the +LoadMoreStep the loadMore tap intended, now that the rows exist.
            _searchVisibleCount = Mathf.Min(_searchVisibleCount + LoadMoreStep, _searchResults.Count);
        }
        else
        {
            _searchKeyword = keyword;
            _searchResults.Clear();
            _searchResults.AddRange(page);
            _searchVisibleCount = Mathf.Min(InitialSearchVisible, _searchResults.Count);
            _searchLoadingMore = false; // drop any stale in-flight flag from a prior search's page fetch
        }
        _searchMaxUser    = resp.Data.MaxUser;
        _searchHasMore    = resp.Data.HasMore;
        _searchNextCursor = resp.Data.NextCursor;

        LogManager.Log($"[FindFriendSearch] search '{keyword}' {(append ? "page" : "first")} → +{page.Count} (cached {_searchResults.Count}/{_searchMaxUser}), visible={_searchVisibleCount}, has_more={_searchHasMore}");

        // A fresh search scrolls back to the top; a loadMore keeps the current scroll position.
        RenderSearchResults(scrollToTop: !append);
        if (!append) SetLoadingOverlay(false);
    }

    /// <summary>
    /// Fetch find_friend on every visit, cache it, render. On failure (or no ServerApiCall) the
    /// last cached list is rendered instead, so the screen is never blank when a result exists.
    /// </summary>
    private async Task LoadAndSpawnAsync()
    {
        // Hide the list and show the overlay up front (synchronously, before the first await) so the
        // previous visit's rows never flash while find_friend is in flight. ShowContent() restores
        // the right one once the rows are spawned.
        SetContentActive(false);
        SetNoResultArea(false);
        SetLoadMoreActive(false);
        SetLoadingOverlay(true);

        if (ServerApiCall.Instance == null)
        {
            LogManager.LogWarning("[FindFriendSearch] ServerApiCall.Instance is null – cannot fetch find_friend.");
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
            LogManager.LogWarning($"[FindFriendSearch] find_friend failed: {resp.Error?.Code} – {resp.Error?.Message}");
        }
        else
        {
            FindFriendCache.Set(resp.Data);
        }

        ShowContent();
    }

    /// <summary>
    /// Render the cached find_friend suggestions (the initial state before any search), then hide the
    /// overlay.
    /// </summary>
    private void ShowContent()
    {
        if (!FindFriendCache.HasResult) LogManager.LogWarning("[FindFriendSearch] ShowContent – nothing cached, showing empty state.");
        RenderSuggestions(FindFriendCache.Users);
        SetLoadingOverlay(false);
    }

    /// <summary>
    /// Render the find_friend suggestions list: header shows "friend_suggestions", loadMore is always
    /// hidden (pagination is search-only), and the view scrolls to the top.
    /// </summary>
    private void RenderSuggestions(IReadOnlyList<FindFriendUser> users)
    {
        RenderRows(users, scrollToTop: true);
        UpdateResultLabel(isSearchResult: false, resultCount: 0);
        SetLoadMoreActive(false);
    }

    /// <summary>
    /// Render the current search window — the first <see cref="_searchVisibleCount"/> of the
    /// accumulated matches. Header shows "user_found" pluralised by the server total (max_user), and
    /// loadMore stays visible while any match remains beyond the window (cached or fetchable).
    /// </summary>
    private void RenderSearchResults(bool scrollToTop)
    {
        var visible = Mathf.Clamp(_searchVisibleCount, 0, _searchResults.Count);
        RenderRows(_searchResults.GetRange(0, visible), scrollToTop);
        UpdateResultLabel(isSearchResult: true, resultCount: _searchMaxUser);
        SetLoadMoreActive(HasMoreSearchToShow());
    }

    /// <summary>True while the window hasn't reached the end of the matches — either more are already
    /// cached, or the server has more pages to fetch.</summary>
    private bool HasMoreSearchToShow() => _searchVisibleCount < _searchResults.Count || _searchHasMore;

    /// <summary>
    /// Render <paramref name="users"/>: size the pool/content, bind the visible rows, and show either
    /// the list (non-empty) or noResultArea (empty). <paramref name="scrollToTop"/> is false for a
    /// loadMore reveal so the player keeps their place as rows are added below.
    /// </summary>
    private void RenderRows(IReadOnlyList<FindFriendUser> users, bool scrollToTop)
    {
        if (content == null || friendItemPrefab == null)
        {
            LogManager.LogWarning("[FindFriendSearch] content or friendItemPrefab is not assigned.");
            return;
        }
        EnsureInitialised();

        _users = users ?? Array.Empty<FindFriendUser>();

        Relayout();
        if (scrollToTop) ScrollToTop();
        RefreshVisibleRows();

        var hasResults = _users.Count > 0;
        SetContentActive(hasResults);
        SetNoResultArea(!hasResults);
    }

    /// <summary>
    /// Sets the resultTxt header: the "friend_suggestions" title for the find_friend list, or
    /// "user_found" pluralised by <paramref name="resultCount"/> (the server's max_user total, not
    /// the rendered list length) for a search answer. A search that found nothing (resultCount 0)
    /// hides the header entirely — noResultArea carries the empty state instead. No-op when resultTxt
    /// isn't assigned.
    /// </summary>
    private void UpdateResultLabel(bool isSearchResult, int resultCount)
    {
        bool show = !isSearchResult || resultCount > 0;
        if (resultTxt != null) resultTxt.gameObject.SetActive(show);
        if (!show || _resultTxtLocalized == null) return;

        if (isSearchResult) _resultTxtLocalized.SetTextPlural("user_found", resultCount);
        else _resultTxtLocalized.SetText("friend_suggestions");
    }

    private void SetLoadingOverlay(bool isActive)
    {
        if (loadingOverlay != null) loadingOverlay.SetActive(isActive);
    }

    private void SetContentActive(bool isActive)
    {
        if (content != null) content.gameObject.SetActive(isActive);
    }

    private void SetNoResultArea(bool isActive)
    {
        if (noResultArea != null) noResultArea.SetActive(isActive);
    }

    private void SetLoadMoreActive(bool isActive)
    {
        if (loadMoreBtn != null) loadMoreBtn.gameObject.SetActive(isActive);
    }

    private void SetClearButtonActive(bool isActive)
    {
        if (clearBtn != null) clearBtn.gameObject.SetActive(isActive);
    }

    /// <summary>Show the error label with <paramref name="key"/> (args substituted via its LocalizedText,
    /// so it re-resolves on a language switch).</summary>
    private void ShowWarning(string key, params object[] args)
    {
        if (warningTxt == null) return;
        _warningTxtLocalized?.SetText(key, args);
        warningTxt.gameObject.SetActive(true);
    }

    private void HideWarning()
    {
        if (warningTxt != null) warningTxt.gameObject.SetActive(false);
    }

    /// <summary>Resize the pool and content for the current _users and force every slot to re-bind on the next refresh.</summary>
    private void Relayout()
    {
        // Viewport height depends on the surrounding layout, which may not have run yet when this
        // is called from OnEnable.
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

    private void BindRow(FriendSearchItem row, int index)
    {
        var rect = (RectTransform)row.transform;
        rect.anchoredPosition = new Vector2(0f, RecycledListMath.RowOffset(index, RowStep));
        row.Init(_users[index]);
    }

    /// <summary>Grow the pool to size (never shrinks; surplus rows are just hidden).</summary>
    private void EnsurePool(int size)
    {
        while (_pool.Count < size) _pool.Add(CreateRow());

        for (var i = 0; i < _pool.Count; i++)
            _pool[i].gameObject.SetActive(i < size);
    }

    private FriendSearchItem CreateRow()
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