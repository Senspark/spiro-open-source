using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Spiro.Shared;
using Spiro.Shop;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Utilities;

public enum MusicPopupState
{
    Home,
    Meditate,
}

// Where a row currently sits within its mode section's built-in → downloaded → downloadable order.
public enum MusicRowKind
{
    BuiltIn,
    Downloaded,
    Downloadable,
}

/// <summary>
/// Production music picker/downloader. Replaces the old TrackMusicPopup +
/// Cheat/AudioDownloadPanel pairing: one scrollable list, grouped by mode header
/// (Focus/Relax/Calm/Sleep/Move/Sport/Manual), each section ordered built-in →
/// already-downloaded → not-yet-downloaded.
///
/// <b>Concrete mode (GameModeManager.UserIntent != AutoPlay/Manual):</b> only tracks suitable for
/// that mode are shown — primaryType == mode OR secondaryType == mode — but each track is still
/// grouped under the header of its own primaryType, not the selected mode. E.g. selecting Calm
/// with a Sleep track whose secondaryType is Calm shows that track under the Sleep header, not Calm.
/// The selected mode's own header always sorts first; headers shown only via a secondary-type
/// match follow it, in their usual Focus/Relax/Calm/Sleep/Move/Sport/Manual order.
///
/// <b>AutoPlay (browse-everything):</b> every section is shown, unfiltered by mode, with each
/// built-in track under its own primaryType header. Free users never reach AutoPlay
/// (SubscriptionBenefits.IsModeAllowed), so this path is subscriber-only in practice.
///
/// <b>Manual:</b> tracks are still grouped under each track's own primaryType header (no built-in
/// or downloadable track is ever tagged AudioMode.Manual, so the concrete-mode filter above would
/// always match zero tracks), but every section is additionally filtered down to tracks whose tempo
/// falls within MeditationManager.Instance.manualData.Bpm ±20 — the same window
/// MeditationManager.GetTracksForCurrentMode uses to pick what actually plays, including its
/// nearest-tempo fallback when nothing falls in range. So the popup only ever offers tracks that
/// would actually be selected for playback at the currently configured BPM.
///
/// <b>Free vs subscriber:</b> the list is built identically for both — same sections, same built-in
/// tracks, and the same downloaded/not-yet-downloaded track rows. The only difference is that for a
/// free user (CanUseDownloadMusic == false) every download row (already-downloaded or downloadable)
/// is spawned <b>locked</b> (MusicTrackItem.InitLocked) — a tap opens the subscription popup instead
/// of playing/downloading. Built-in tracks are always playable. Subscribers get the download button
/// (per-row + per-section "download all") and delete on downloaded tracks; free users get neither.
/// </summary>
public class MusicPopup : MonoBehaviour
{
    [SerializeField] private Button backButton;
    [SerializeField] private Transform listContent;
    [SerializeField] private GameObject modeHeaderPrefab;
    [SerializeField] private GameObject trackItemPrefab;
    [SerializeField] private GameObject noTrackText;

    // Localization key per section header. Section order itself comes from
    // GameModeManager.AudioModeOrder (see ModeSections below) — the same array
    // MeditationManager.GetTracksForCurrentMode sorts secondary-type matches by — so the actual
    // playback order (AudioController._songList) always lines up with these headers top-to-bottom.
    private static readonly Dictionary<AudioMode, string> ModeLocalizationKeys = new()
    {
        { AudioMode.Focus,  "focus" },
        { AudioMode.Relax,  "relax" },
        { AudioMode.Calm,   "calm" },
        { AudioMode.Sleep,  "sleep" },
        { AudioMode.Move,   "walk" },
        { AudioMode.Sport,  "sport" },
        { AudioMode.Manual, "manual" },
    };

    private static readonly (AudioMode mode, string localizationKey)[] ModeSections =
        GameModeManager.AudioModeOrder.Select(m => (m, ModeLocalizationKeys[m])).ToArray();

    // One row instantiated in listContent. Kept around (instead of throwing it away on every
    // rebuild) so a single download can patch this row in place — see OnTrackDownloaded —
    // rather than destroying and re-instantiating the entire list.
    private class RowEntry
    {
        public GameObject Go;
        public MusicTrackItem Item;
        public string Key;
        public AudioMode Mode;
        public MusicRowKind Kind;
    }

    // Track rows used to lay out one-per-row in listContent's VerticalLayoutGroup; now each mode
    // section gets its own nested grid container (spawned right after its header) so rows lay out
    // 2-per-row while the header stays a normal full-width row in the outer list.
    private const int TrackGridColumns = 2;
    private const float TrackGridSpacingX = 20f;
    private const float TrackGridSpacingY = 20f;
    private const float TrackGridCellAspectHeightOverWidth = 3.5f / 3f;

    private MusicPopupState _state;
    private readonly Dictionary<string, RowEntry> _rowsByKey = new();
    private readonly Dictionary<GameObject, RowEntry> _rowsByGo = new();

    // Headers and grid containers are one-per-AudioMode (7 max) and, once instantiated, are never
    // destroyed again — a rebuild just SetActive(false)s the ones a section no longer needs and
    // reactivates/repositions the ones it does. See RecycleActiveRows/DeactivateUnusedSections.
    private readonly Dictionary<AudioMode, GameObject> _headerGoByMode = new();
    private readonly Dictionary<AudioMode, MusicModeHeaderItem> _headerItemByMode = new();
    private readonly Dictionary<AudioMode, RectTransform> _gridContainerByMode = new();

    // Pool of inactive track-item rows (any former mode/song) available for reuse via RentRow, so a
    // rebuild reuses+re-Inits existing rows instead of Destroy+Instantiate-ing the whole list every
    // time the popup opens.
    private readonly List<GameObject> _rowPool = new();
    private readonly HashSet<string> _downloadingKeys = new();

    // Progress of a per-mode "download all" batch currently in flight. Survives a close/reopen of the
    // popup (the instance persists — PopupManager only SetActive(false)s it), so a reopened popup can
    // restore the header's {done}/{total} counter and the per-row spinners from here while the batch
    // keeps running. A mode's presence here also means its header loading state is owned entirely by
    // StartDownloadAll/DownloadAllTracksAsync, so mid-batch per-row completions (OnTrackDownloaded)
    // must not touch the header via RefreshHeaderDownloadAllVisibility.
    private sealed class BatchState
    {
        public int Total;
        public int Done;
        public readonly HashSet<string> Pending = new(); // keys not yet finished (queued or downloading)
    }
    private readonly Dictionary<AudioMode, BatchState> _activeBatches = new();
    private int _refreshToken;
    // >0 while a download this popup itself started is in flight — its own completion is
    // handled by a targeted patch (OnTrackDownloaded), so the generic
    // OnDownloadedTracksChanged → full Refresh() for that same change is skipped.
    private int _suppressChangeDepth;

    // ScrollRect that scrolls listContent — found via GetComponentInParent since it lives on an
    // ancestor (ScrollView), not on listContent itself; no prefab change needed to wire it up.
    private ScrollRect _listScrollRect;
    // Null until the first OnEnable, so the very first open never scrolls-to-top on its own.
    private GameModeManager.GameMode? _lastUserIntent;

    private void Awake()
    {
        if (backButton) backButton.onClick.AddListener(Close);
        if (listContent) _listScrollRect = listContent.GetComponentInParent<ScrollRect>();
    }

    private void OnDestroy()
    {
        if (backButton) backButton.onClick.RemoveListener(Close);
    }

    private void OnEnable()
    {
        VibrationHelper.Vibrate();

        if (SubscriptionService.Instance != null)
            SubscriptionService.Instance.OnSubscriptionChanged += OnSubscriptionChanged;
        if (AudioDownloadService.Instance != null)
            AudioDownloadService.Instance.OnDownloadedTracksChanged += OnDownloadedTracksChanged;

        ScrollToTopIfModeChanged();
        Refresh();
    }

    // The selected mode's section always sorts first in BuildList, so if the user picked a
    // different mode since this popup was last open, whatever's at the current scroll position is
    // very likely the wrong section for it — jump back to the top so the newly-relevant section is
    // immediately visible instead of hidden below wherever the previous mode left the scroll.
    // Only fires past a scroll threshold (200) so a barely-scrolled list isn't yanked for no reason.
    private void ScrollToTopIfModeChanged()
    {
        var currentIntent = GameModeManager.Instance.UserIntent;
        bool modeChanged = _lastUserIntent.HasValue && currentIntent != _lastUserIntent.Value;
        _lastUserIntent = currentIntent;

        if (!modeChanged) return;
        if (!(listContent is RectTransform contentRt)) return;
        if (contentRt.anchoredPosition.y <= 200f) return;

        contentRt.anchoredPosition = new Vector2(contentRt.anchoredPosition.x, 0f);
        if (_listScrollRect) _listScrollRect.velocity = Vector2.zero;
    }

    private void OnDisable()
    {
        if (SubscriptionService.Instance != null)
            SubscriptionService.Instance.OnSubscriptionChanged -= OnSubscriptionChanged;
        if (AudioDownloadService.Instance != null)
            AudioDownloadService.Instance.OnDownloadedTracksChanged -= OnDownloadedTracksChanged;

        _downloadingKeys.Clear();
        _refreshToken++; // invalidate any in-flight InitThenRefresh
    }

    public void SetState(MusicPopupState state)
    {
        _state = state;
    }

    private void OnSubscriptionChanged(bool _)
    {
        Refresh();
    }

    private void OnDownloadedTracksChanged()
    {
        if (!gameObject.activeInHierarchy) return;
        if (_suppressChangeDepth > 0) return; // already patched locally by our own download/delete
        Refresh();
    }

    // ── List build ──────────────────────────────────────────────────────────

    private void Refresh()
    {
        bool isPremium = SubscriptionService.Current.CanUseDownloadMusic;

        // Initialize the download service for everyone — free users now see the exact same list as
        // subscribers (download tracks included, just locked), so both paths need the download config.
        if (AudioDownloadService.Instance != null && !AudioDownloadService.Instance.IsInitialized)
        {
            int token = ++_refreshToken;
            InitThenRefresh(token).Forget();
            return;
        }

        BuildList(isPremium);
    }

    private async UniTaskVoid InitThenRefresh(int token)
    {
        try
        {
            await AudioDownloadService.Instance.Initialize();
        }
        catch (Exception ex)
        {
        }

        if (token != _refreshToken || this == null || !gameObject.activeInHierarchy) return;
        BuildList(SubscriptionService.Current.CanUseDownloadMusic);
    }

    private void BuildList(bool isPremium)
    {
        RecycleActiveRows();

        float gridCellWidth = ComputeTrackGridCellWidth();
        float gridCellHeight = gridCellWidth * TrackGridCellAspectHeightOverWidth; // 3:4 (w:h) cells, tracks computed width

        var builtIn = MeditationManager.Instance.listSong ?? new List<SongConfig>();
        var builtInKeys = new HashSet<string>(builtIn.Select(s => s.key));

        // Built for every user (not just subscribers) so the list is identical — free users see the
        // same download rows, only locked (see the per-row lock below).
        List<SongConfig> downloaded = new();
        List<DownloadTrackConfig> downloadable = new();
        if (AudioDownloadService.Instance != null && AudioDownloadService.Instance.IsInitialized)
        {
            downloaded = AudioDownloadService.Instance.BuildSongConfigs()
                .Where(s => !builtInKeys.Contains(s.key))
                .ToList();
            downloadable = AudioDownloadService.Instance.GetDownloadTracks()
                .Where(t => !t.IsDownloaded)
                .ToList();
        }

        bool hasAnyTrack = false;
        // Reflect what's actually playing, not MeditationManager.currentSong — that field only
        // gets written when a song is picked from this popup's Home-state branch, and goes stale
        // the moment playback advances via PlayNext/PlayPrevious/shuffle/auto-advance (see
        // AudioController.CurrentSong doc comment).
        string selectedKey = AudioController.Instance?.CurrentSong?.key ?? MeditationManager.Instance.currentSong?.key;

        // AutoPlay: browse every section, unfiltered by mode (the user hasn't committed to one
        // yet). Any concrete mode: only tracks suitable for that mode (primary or secondary type
        // match), grouped under each track's own primary-type header — see class doc comment.
        // Manual: still grouped under each track's own primary-type header (no built-in/downloadable
        // track is ever tagged AudioMode.Manual — see DataManager's listSong), but every section is
        // additionally filtered down to tracks whose tempo falls in the configured BPM ±20 range —
        // mirrors MeditationManager.GetTracksForCurrentMode's Manual branch, so the popup only ever
        // offers what would actually be picked for playback.
        var userIntent = GameModeManager.Instance.UserIntent;
        bool isManual = userIntent == GameModeManager.GameMode.Manual;
        bool showAll = userIntent == GameModeManager.GameMode.AutoPlay || isManual;
        AudioMode? targetMode = showAll ? null : GameModeManager.ToAudioMode(userIntent);
        if (!showAll && targetMode == null) showAll = true; // defensive: UserIntent unmapped (None)

        HashSet<string> manualAllowedKeys = null;
        int manualBpm = 0;
        if (isManual)
        {
            manualBpm = MeditationManager.Instance.manualData?.Bpm ?? 100;
            var manualCandidates = builtIn.Concat(downloaded).ToList();
            var inRange = manualCandidates
                .Where(s => s.tempo.HasValue && s.tempo.Value >= manualBpm - 20 && s.tempo.Value <= manualBpm + 20)
                .ToList();
            List<SongConfig> allowed;
            if (inRange.Count > 0)
            {
                allowed = inRange;
            }
            else
            {
                var withTempo = manualCandidates.Where(s => s.tempo.HasValue).ToList();
                if (withTempo.Count > 0)
                {
                    int minDiff = withTempo.Min(s => Math.Abs(s.tempo.Value - manualBpm));
                    allowed = withTempo.Where(s => Math.Abs(s.tempo.Value - manualBpm) == minDiff).ToList();
                }
                else
                {
                    allowed = manualCandidates; // no tempo data on any track — fall back to everything
                }
            }
            manualAllowedKeys = new HashSet<string>(allowed.Select(s => s.key));
        }

        IEnumerable<(AudioMode mode, string localizationKey)> sections = ModeSections;

        if (!showAll)
        {
            // The selected mode's own section sorts first; sections that only appear because a
            // track's secondary type matches the selection follow, in their usual relative order
            // (OrderBy is a stable sort, so ties keep ModeSections' order).
            var target = targetMode.Value;
            sections = sections.OrderBy(s => s.mode == target ? 0 : 1);
        }

        var usedModes = new HashSet<AudioMode>();
        int siblingIndex = 0;

        foreach (var (mode, localizationKey) in sections)
        {
            List<SongConfig> modeBuiltIn;
            List<SongConfig> modeDownloaded;
            List<DownloadTrackConfig> modeDownloadable;

            if (isManual)
            {
                modeBuiltIn = builtIn.Where(s => MatchesMode(s, mode) && manualAllowedKeys.Contains(s.key)).ToList();
                modeDownloaded = downloaded.Where(s => s.primaryType == mode && manualAllowedKeys.Contains(s.key)).ToList();
                modeDownloadable = downloadable
                    .Where(t => ModeMatches(t.Mode, mode) && DownloadableInBpmRange(t, manualBpm))
                    .ToList();
            }
            else if (showAll)
            {
                modeBuiltIn = builtIn.Where(s => MatchesMode(s, mode)).ToList();
                modeDownloaded = downloaded.Where(s => s.primaryType == mode).ToList();
                modeDownloadable = downloadable.Where(t => ModeMatches(t.Mode, mode)).ToList();
            }
            else
            {
                var target = targetMode.Value;
                modeBuiltIn = builtIn.Where(s => s.primaryType == mode && SuitableForTarget(s, target)).ToList();
                modeDownloaded = downloaded.Where(s => s.primaryType == mode && SuitableForTarget(s, target)).ToList();
                modeDownloadable = downloadable
                    .Where(t => ModeMatches(t.Mode, mode) && DownloadableSuitableForTarget(t, target))
                    .ToList();
            }

            if (modeBuiltIn.Count == 0 && modeDownloaded.Count == 0 && modeDownloadable.Count == 0)
                continue;

            hasAnyTrack = true;
            usedModes.Add(mode);
            siblingIndex = SpawnHeader(mode, localizationKey, modeDownloadable.Count, isPremium,
                gridCellWidth, gridCellHeight, siblingIndex);

            // Free users see the exact same rows as subscribers; only download tracks (already
            // downloaded or not-yet-downloaded) are locked for them — built-in tracks always play.
            bool lockDownloads = !isPremium;
            foreach (var song in modeBuiltIn) SpawnPlayableRow(song, mode, MusicRowKind.BuiltIn, selectedKey);
            foreach (var song in modeDownloaded) SpawnPlayableRow(song, mode, MusicRowKind.Downloaded, selectedKey, lockDownloads);
            foreach (var cfg in modeDownloadable) SpawnDownloadableRow(cfg, mode, lockDownloads);
        }

        DeactivateUnusedSections(usedModes);

        if (noTrackText) noTrackText.SetActive(!hasAnyTrack);

        // listContent's VerticalLayoutGroup has childControlHeight off (see
        // ComputeTrackGridCellWidth's comment) — it positions each section purely by trusting
        // whatever height is already sitting on that section's grid-container RectTransform.
        // That height comes from GridLayoutGroup + ContentSizeFitter, which Unity only
        // recomputes during its own deferred layout pass, not the instant rows are
        // reparented/activated above. Left alone, a section whose row count just changed (e.g.
        // the target mode jumping to the front, or a secondary-match section gaining rows) can
        // still be positioned using last build's height for a frame — every section after it
        // then overlaps until something else (a scroll, another canvas rebuild) happens to force
        // Unity to catch up. Forcing the rebuild here immediately, synchronously, is what makes
        // the list always render correctly the first frame instead of only after a scroll.
        if (listContent is RectTransform contentRt)
        {
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(contentRt);
        }
    }

    // Full-browse grouping (AutoPlay / Manual — subscriber-only paths in practice): each built-in
    // track appears once, under its own primary-type section.
    private static bool MatchesMode(SongConfig song, AudioMode mode)
        => song.primaryType == mode;

    // Concrete-mode filtering: is this track suitable for the currently selected mode at all
    // (regardless of which header it ends up grouped under)?
    private static bool SuitableForTarget(SongConfig song, AudioMode target)
        => song.primaryType == target || song.secondaryType == target;

    private static bool DownloadableSuitableForTarget(DownloadTrackConfig cfg, AudioMode target)
        => ModeMatches(cfg.Mode, target) || ModeMatches(cfg.SecondaryMode, target);

    private static bool ModeMatches(string modeStr, AudioMode mode)
        => string.Equals(modeStr, mode.ToString(), StringComparison.OrdinalIgnoreCase);

    // Manual-mode filtering for not-yet-downloaded tracks: simple ±20 range check, no nearest-tempo
    // fallback (unlike the built-in/downloaded allowed-set above) — a downloadable track can't be
    // played yet regardless, so there's no "what would actually play" fallback to mirror here.
    private static bool DownloadableInBpmRange(DownloadTrackConfig cfg, int bpm)
        => cfg.Tempo.HasValue && cfg.Tempo.Value >= bpm - 20 && cfg.Tempo.Value <= bpm + 20;

    // Places `mode`'s header + grid container at (siblingIndex, siblingIndex + 1) — reusing the
    // cached instances from a prior build if present — and returns the next free sibling index for
    // the following section. Explicit SetSiblingIndex on every build is what lets cached/reused
    // objects still re-sort into the current filter's order (e.g. the selected mode's section
    // jumping to the front) without destroying and re-instantiating anything.
    private int SpawnHeader(AudioMode mode, string localizationKey, int downloadableCount, bool isPremium,
        float gridCellWidth, float gridCellHeight, int siblingIndex)
    {
        var headerGo = GetOrCreateHeader(mode);
        if (!headerGo) return siblingIndex;

        headerGo.transform.SetSiblingIndex(siblingIndex++);
        headerGo.SetActive(true);

        var headerItem = _headerItemByMode.TryGetValue(mode, out var hi) ? hi : null;
        headerItem?.SetLabelKey(localizationKey);
        if (_activeBatches.TryGetValue(mode, out var batch))
        {
            // A "download all" batch for this mode is still running (the popup was reopened mid-batch),
            // and the running DownloadAllTracksAsync keeps updating this same cached header — restore
            // its {done}/{total} counter instead of the idle button.
            headerItem?.BeginDownloadAll(batch.Total);
            headerItem?.SetDownloadProgress(batch.Done, batch.Total);
        }
        else
        {
            bool canDownloadAll = isPremium && downloadableCount > 0;
            headerItem?.SetDownloadAll(canDownloadAll, canDownloadAll ? () => StartDownloadAll(mode, headerItem) : null);
        }

        var gridGo = GetOrCreateGridContainer(mode, gridCellWidth, gridCellHeight);
        gridGo.transform.SetSiblingIndex(siblingIndex++);
        gridGo.SetActive(true);

        return siblingIndex;
    }

    private GameObject GetOrCreateHeader(AudioMode mode)
    {
        if (_headerGoByMode.TryGetValue(mode, out var existing) && existing) return existing;
        if (!modeHeaderPrefab || !listContent) return null;

        var go = Instantiate(modeHeaderPrefab, listContent);
        var headerItem = go.GetComponent<MusicModeHeaderItem>();
        _headerGoByMode[mode] = go;
        if (headerItem) _headerItemByMode[mode] = headerItem;
        return go;
    }

    private GameObject GetOrCreateGridContainer(AudioMode mode, float cellWidth, float cellHeight)
    {
        if (_gridContainerByMode.TryGetValue(mode, out var existingRt) && existingRt)
        {
            // Cell size can change between builds (e.g. orientation/resolution change), so refresh
            // it on every reuse even though the container itself isn't recreated.
            if (existingRt.TryGetComponent<GridLayoutGroup>(out var existingGrid))
                existingGrid.cellSize = new Vector2(cellWidth, cellHeight);
            return existingRt.gameObject;
        }

        var go = CreateTrackGridContainer(cellWidth, cellHeight);
        _gridContainerByMode[mode] = (RectTransform)go.transform;
        return go;
    }

    // The width available to each row once listContent's VerticalLayoutGroup finishes stretching a
    // child to fill the content area (its own rect width minus its left/right padding); listContent's
    // width itself comes purely from the anchor-stretch chain up to the canvas, so it's already
    // resolved here without needing a layout rebuild first.
    private float ComputeTrackGridCellWidth()
    {
        float fallback = trackItemPrefab ? trackItemPrefab.GetComponent<RectTransform>().rect.width : 300f;
        if (!(listContent is RectTransform contentRect)) return fallback;

        float available = contentRect.rect.width;
        if (listContent.TryGetComponent<VerticalLayoutGroup>(out var vlg))
            available -= vlg.padding.left + vlg.padding.right;
        available -= TrackGridSpacingX * (TrackGridColumns - 1);

        float cellWidth = available / TrackGridColumns;
        return cellWidth > 0f ? cellWidth : fallback;
    }

    // One grid container per mode section, spawned right after that section's header — the header
    // stays a normal full-width row in listContent's outer VerticalLayoutGroup, while this container
    // lays out its own children (playable + downloadable rows, same trackItemPrefab) in a fixed
    // 2-column grid. Its ContentSizeFitter reports the resulting height back up to the outer group
    // (which has childControlHeight off, so it trusts whatever height each child already has).
    private GameObject CreateTrackGridContainer(float cellWidth, float cellHeight)
    {
        var go = new GameObject("TrackGrid", typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(listContent, false);
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);

        var grid = go.AddComponent<GridLayoutGroup>();
        grid.padding = new RectOffset(0, 0, 0, 0);
        grid.spacing = new Vector2(TrackGridSpacingX, TrackGridSpacingY);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = TrackGridColumns;
        grid.childAlignment = TextAnchor.UpperLeft;
        grid.cellSize = new Vector2(cellWidth, cellHeight);

        go.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        return go;
    }

    // Pops a spare row off _rowPool (reparenting it under `parent`) if one's available, otherwise
    // Instantiates a fresh one. Either way the caller still re-Inits it (InitPlayable/InitDownloadable)
    // with this row's actual data — pooling only saves the Instantiate/Destroy cost, not the Init.
    private GameObject RentRow(Transform parent)
    {
        GameObject go;
        if (_rowPool.Count > 0)
        {
            go = _rowPool[^1];
            _rowPool.RemoveAt(_rowPool.Count - 1);
            go.transform.SetParent(parent, false);
            // SetParent onto a parent this row is *already* a child of (e.g. it was recycled from
            // this exact section on a previous build and never got reparented elsewhere) is a no-op
            // for sibling index in Unity — it silently keeps the row's old, possibly-stale position
            // instead of moving it to the end. Every SpawnPlayableRow/SpawnDownloadableRow call in
            // BuildList relies on rows landing in call order (built-in → downloaded → downloadable),
            // so force it to the end explicitly rather than trusting SetParent to do it.
            go.transform.SetAsLastSibling();
        }
        else if (trackItemPrefab)
        {
            go = Instantiate(trackItemPrefab, parent);
        }
        else return null;

        go.SetActive(true);
        return go;
    }

    private void SpawnPlayableRow(SongConfig song, AudioMode mode, MusicRowKind kind, string selectedKey, bool locked = false)
    {
        if (!_gridContainerByMode.TryGetValue(mode, out var container)) return;
        var go = RentRow(container);
        if (!go) return;
        var item = go.GetComponent<MusicTrackItem>();

        // Locked (premium) row for a free user: no select wiring — a tap goes to the
        // subscription popup instead (handled inside MusicTrackItem).
        if (locked)
        {
            item.InitLocked(song.displayName, mode);
            AddRow(go, item, song.key, mode, kind);
            return;
        }

        item.InitPlayable(song.displayName, mode, isSelected: song.key == selectedKey,
            onSelect: () => SelectTrack(song));
        AddRow(go, item, song.key, mode, kind);
    }

    private void SpawnDownloadableRow(DownloadTrackConfig cfg, AudioMode mode, bool locked = false)
    {
        if (!_gridContainerByMode.TryGetValue(mode, out var container)) return;
        var go = RentRow(container);
        if (!go) return;
        var item = go.GetComponent<MusicTrackItem>();

        // Locked (free user): premium download track — no download wiring, a tap opens the
        // subscription popup (handled inside MusicTrackItem).
        if (locked)
        {
            item.InitLocked(cfg.DisplayName, mode);
            AddRow(go, item, cfg.Key, mode, MusicRowKind.Downloadable);
            return;
        }

        item.InitDownloadable(cfg.DisplayName, mode, onDownload: () => StartDownload(cfg.Key, item));
        // Restore the downloading visual for a row whose download is still running — a download this
        // popup session started, a "download all" batch still pending it, or a service-level in-flight
        // download that outlived a close/reopen. Pinned at 99 (see MusicTrackItem.SetLoading) since the
        // real progress is unknown; re-adopt it into _downloadingKeys so a re-tap is guarded.
        if (IsKeyDownloading(cfg.Key))
        {
            _downloadingKeys.Add(cfg.Key);
            item.SetLoading(true, startAtEnd: true);
        }
        AddRow(go, item, cfg.Key, mode, MusicRowKind.Downloadable);
    }

    // Is this track currently downloading, from any angle the popup must reflect: a download this
    // session started (_downloadingKeys), a "download all" batch still pending it, or an in-flight
    // download at the service level (e.g. one started before the popup was closed and reopened).
    private bool IsKeyDownloading(string key)
    {
        if (_downloadingKeys.Contains(key)) return true;
        foreach (var batch in _activeBatches.Values)
            if (batch.Pending.Contains(key)) return true;
        return AudioDownloadService.Instance != null && AudioDownloadService.Instance.IsDownloading(key);
    }

    private void AddRow(GameObject go, MusicTrackItem item, string key, AudioMode mode, MusicRowKind kind)
    {
        var row = new RowEntry { Go = go, Item = item, Key = key, Mode = mode, Kind = kind };
        _rowsByKey[key] = row;
        _rowsByGo[go] = row;
    }

    // Returns every currently-active row to _rowPool (deactivated, not destroyed) instead of
    // destroying them — BuildList's Spawn*Row calls right after this will rent them back out.
    private void RecycleActiveRows()
    {
        foreach (var row in _rowsByKey.Values)
        {
            if (!row.Go) continue;
            row.Go.SetActive(false);
            _rowPool.Add(row.Go);
        }
        _rowsByKey.Clear();
        _rowsByGo.Clear();
    }

    // Hides (never destroys) any cached header/grid container whose mode wasn't part of this build
    // — e.g. a section that had tracks last time but has none now under the current filter.
    private void DeactivateUnusedSections(HashSet<AudioMode> usedModes)
    {
        foreach (var (mode, go) in _headerGoByMode)
            if (!usedModes.Contains(mode) && go) go.SetActive(false);
        foreach (var (mode, rt) in _gridContainerByMode)
            if (!usedModes.Contains(mode) && rt) rt.gameObject.SetActive(false);
    }

    // ── Actions ─────────────────────────────────────────────────────────────

    private void SelectTrack(SongConfig song)
    {

        // Must run before ChangeSong/SetCurrentSong: in AutoPlay, this can change EffectiveMode
        // (via _musicOverride) to the picked song's own mode. EventKey.ChangeSong's handler
        // (AudioController.ChangeSong → PlayMusicByName) reads GameModeManager.EffectiveMode
        // synchronously to rebuild _songList when the song's key isn't already in the cached
        // list — if SetMusicMode ran after, that rebuild would still target the *old* mode, fail
        // to find the picked song, and fall back to playing a random song from the old mode's
        // list instead of the one the user actually picked.
        GameModeManager.Instance.SetMusicMode(song);

        switch (_state)
        {
            case MusicPopupState.Home:
                MeditationManager.Instance.SetCurrentSong(song);
                break;
            case MusicPopupState.Meditate:
                EventManager.Instance.Emit(EventKey.ChangeSong, song);
                break;
        }
        AnalyticsManager.Instance?.LogEvent(Spiro.Shared.AnalyticEvent.ChooseTrack,
            new Dictionary<string, object> { { "track_name", song.key }, { "display_name", song.displayName } });

        // Selecting a track no longer closes the popup — just update which row shows as selected.
        foreach (var row in _rowsByKey.Values)
            if (row.Kind != MusicRowKind.Downloadable)
                row.Item.SetSelected(row.Key == song.key);
    }

    // Mirrors SettingSceneManager.LinkGoogleAccount's internet-check-first pattern.
    private static bool HasInternetConnection()
        => Application.internetReachability != NetworkReachability.NotReachable;

    private static void ShowNoConnectionPopup()
    {
        PopupManager.Instance?.ShowNotification(
            "no_connection",
            "no_network_connection_please_connect_to_the_internet_to_continue",
            "music_download"
        );
    }

    private static void ShowDownloadFailedPopup()
    {
        PopupManager.Instance?.ShowNotification(
            "error",
            "failed_to_download_music_please_try_again",
            "music_download"
        );
    }

    private void StartDownload(string key, MusicTrackItem item)
    {
        // IsKeyDownloading (not just _downloadingKeys) so a re-tap can't start a second download of a
        // track that's already in flight at the service level — e.g. one started before a close/reopen.
        if (IsKeyDownloading(key)) return;

        if (!HasInternetConnection())
        {
            ShowNoConnectionPopup();
            return;
        }


        _downloadingKeys.Add(key);
        item.SetLoading(true);
        DownloadTrackAsync(key).Forget();
    }

    // Loading state always shows for at least this long, even if the download itself finishes
    // sooner, so the spinner doesn't just flash on fast/cached downloads.
    private static readonly TimeSpan MinDownloadLoadingDuration = TimeSpan.FromSeconds(2);

    // Resolves the row touched on completion by key rather than capturing a MusicTrackItem, so a
    // download that outlives a close/reopen patches the *current* row for that key (rows are recycled
    // on rebuild) instead of a stale one.
    private async UniTaskVoid DownloadTrackAsync(string key)
    {
        _suppressChangeDepth++;
        bool failed = false;
        try
        {
            // Both start immediately on creation, so awaiting them in sequence still only waits
            // as long as the slower of the two (i.e. max(download time, minimum delay)).
            var downloadTask = AudioDownloadService.Instance.DownloadTrack(key).AsUniTask();
            var minDelayTask = UniTask.Delay(MinDownloadLoadingDuration);
            await downloadTask;
            await minDelayTask;
            if (this != null && gameObject.activeInHierarchy) OnTrackDownloaded(key);
        }
        catch (Exception ex)
        {
            failed = true;
            if (_rowsByKey.TryGetValue(key, out var r) && r.Kind == MusicRowKind.Downloadable)
                r.Item.SetDownloadFailed();
            ShowDownloadFailedPopup();
        }
        finally
        {
            if (_suppressChangeDepth > 0) _suppressChangeDepth--;
            _downloadingKeys.Remove(key);
            // On success OnTrackDownloaded already restyled this exact row (done→ready); on failure
            // SetDownloadFailed above swapped it to the retry button. Only clear a still-spinning
            // state here for anything else (e.g. the popup was closed mid-download).
            if (!failed && _rowsByKey.TryGetValue(key, out var row) && row.Kind == MusicRowKind.Downloadable)
                row.Item.SetLoading(false);
        }
    }

    // Downloads every not-yet-downloaded track in `mode`'s section. Each row gets its own loading
    // spinner (same as a single-row download) and the section header shows one too, for at least
    // MinDownloadLoadingDuration overall — not per track.
    private void StartDownloadAll(AudioMode mode, MusicModeHeaderItem headerItem)
    {
        if (_activeBatches.ContainsKey(mode)) return;

        var keys = _rowsByKey.Values
            .Where(r => r.Mode == mode && r.Kind == MusicRowKind.Downloadable && !IsKeyDownloading(r.Key))
            .Select(r => r.Key)
            .ToList();
        if (keys.Count == 0) return;

        if (!HasInternetConnection())
        {
            ShowNoConnectionPopup();
            return;
        }


        var batch = new BatchState { Total = keys.Count };
        foreach (var key in keys) batch.Pending.Add(key);
        _activeBatches[mode] = batch;

        headerItem.BeginDownloadAll(batch.Total);
        foreach (var key in keys)
        {
            _downloadingKeys.Add(key);
            if (_rowsByKey.TryGetValue(key, out var row)) row.Item.SetLoading(true);
        }

        DownloadAllTracksAsync(mode, keys, headerItem).Forget();
    }

    private async UniTaskVoid DownloadAllTracksAsync(AudioMode mode, List<string> keys, MusicModeHeaderItem headerItem)
    {
        _suppressChangeDepth++;
        // Coalesce the service's own change event for the whole batch. Every other listener
        // (AudioController → BuildSongConfigs + RefreshSongList + a full native playlist push) does
        // a complete rebuild on each event, so firing it per track is O(n²) main-thread work and is
        // what made a "download all" hitch the UI despite the downloads themselves being async.
        AudioDownloadService.Instance?.BeginBatch();
        int succeeded = 0;
        try
        {
            var minDelayTask = UniTask.Delay(MinDownloadLoadingDuration);
            // One at a time — every row already shows its spinner from StartDownloadAll (below), so
            // a still-queued row reads as "downloading" and can't be tapped again. DownloadOneForAll
            // patches its own row to playable the moment it finishes, so rows complete one by one
            // instead of all flipping together at the end of the batch. Progress is tracked on the
            // BatchState (not a local) so a reopened popup can restore the {done}/{total} counter; it
            // ticks up once per finished track (success or fail) so it always reaches {total}/{total}.
            foreach (var key in keys)
            {
                if (await DownloadOneForAll(key)) succeeded++;
                if (_activeBatches.TryGetValue(mode, out var st))
                {
                    st.Pending.Remove(key);
                    st.Done++;
                    if (headerItem) headerItem.SetDownloadProgress(st.Done, st.Total);
                }
            }
            await minDelayTask;
        }
        finally
        {
            // EndBatch before dropping _suppressChangeDepth: the coalesced event must still be
            // suppressed for *this* popup (every row was already patched in place by
            // DownloadOneForAll, so a full Refresh() here would just rebuild the identical list)
            // while other listeners such as AudioController get their one rebuild.
            AudioDownloadService.Instance?.EndBatch();
            if (_suppressChangeDepth > 0) _suppressChangeDepth--;
            _activeBatches.Remove(mode);
            // At least one track downloaded: flash the "download done" tick for 2s before
            // re-evaluating the button (RefreshHeaderDownloadAllVisibility restores it if some
            // tracks failed and still show retry). All failed: skip the tick, just restore the button.
            if (headerItem && succeeded > 0)
                headerItem.CompleteDownloadAll(() => RefreshHeaderDownloadAllVisibility(mode));
            else
                RefreshHeaderDownloadAllVisibility(mode);
        }
    }

    private async UniTask<bool> DownloadOneForAll(string key)
    {
        bool failed = false;
        try
        {
            await AudioDownloadService.Instance.DownloadTrack(key).AsUniTask();
            if (this != null && gameObject.activeInHierarchy) OnTrackDownloaded(key);
        }
        catch (Exception ex)
        {
            failed = true;
            if (_rowsByKey.TryGetValue(key, out var failedRow) && failedRow.Kind == MusicRowKind.Downloadable)
                failedRow.Item.SetDownloadFailed();
            ShowDownloadFailedPopup();
        }
        finally
        {
            _downloadingKeys.Remove(key);
            // On success OnTrackDownloaded already restyled this exact row (done→ready); on failure
            // SetDownloadFailed above swapped it to the retry button. Otherwise clear a stuck spinner.
            if (!failed && _rowsByKey.TryGetValue(key, out var row) && row.Kind == MusicRowKind.Downloadable)
                row.Item.SetLoading(false);
        }
        return !failed;
    }

    // Shows/hides `mode`'s header download-all button based on whether any downloadable row
    // remains in its section. Skipped while a download-all batch for that mode is in flight — the
    // batch's own finally block owns the header's loading/visibility state in that case (see
    // _activeBatches) — so a mid-batch per-row completion doesn't prematurely clear the indicator.
    private void RefreshHeaderDownloadAllVisibility(AudioMode mode)
    {
        if (_activeBatches.ContainsKey(mode)) return;
        if (!_headerItemByMode.TryGetValue(mode, out var headerItem) || !headerItem) return;

        bool hasDownloadable = _rowsByKey.Values.Any(r => r.Mode == mode && r.Kind == MusicRowKind.Downloadable);
        headerItem.SetDownloadAll(hasDownloadable, hasDownloadable ? () => StartDownloadAll(mode, headerItem) : null);
    }

    // ── Targeted row patches (avoid destroying/re-instantiating the whole list) ──────────────

    // Converts one row from "downloadable" to "downloaded" in place: re-inits the same
    // GameObject/MusicTrackItem as playable, then moves it just past the last built-in/downloaded
    // row in its own section — no other row in any section is touched.
    private void OnTrackDownloaded(string key)
    {
        if (!_rowsByKey.TryGetValue(key, out var row) || row.Kind != MusicRowKind.Downloadable) return;

        // Single-key lookup, not BuildSongConfigs().Find(...) — during a "download all" this runs
        // once per completed track, and the full builder re-stats every downloaded file each time.
        var song = AudioDownloadService.Instance.BuildSongConfig(key);
        if (song == null) return; // unexpected; next full Refresh() (e.g. reopen) will reconcile

        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.DownloadMusic,
            new Dictionary<string, object> { { "track_name", song.key }, { "display_name", song.displayName } });

        string selectedKey = AudioController.Instance?.CurrentSong?.key ?? MeditationManager.Instance.currentSong?.key;
        row.Item.InitPlayable(song.displayName, row.Mode, isSelected: song.key == selectedKey,
            onSelect: () => SelectTrack(song),
            justDownloaded: true); // show the "download done" visual briefly, then the ready icon
        row.Kind = MusicRowKind.Downloaded;

        row.Go.transform.SetSiblingIndex(GetPlayableBoundaryIndex(row.Mode, excluding: row.Go));
        RefreshHeaderDownloadAllVisibility(row.Mode);
    }

    // Sibling index, within `mode`'s grid container, that a row entering/leaving the
    // built-in/downloaded block should land at — i.e. just past the last built-in/downloaded row,
    // before the first still-downloadable one. `excluding` is the row being moved: it must be
    // skipped while scanning (not just checked by its already-updated Kind) because it is still
    // physically sitting in the container at its old position, and counting it would throw off the
    // target index — Transform.SetSiblingIndex first removes the moved child and *then* inserts at
    // the given index, so the target must already be expressed in terms of the list with that child
    // excluded.
    private int GetPlayableBoundaryIndex(AudioMode mode, GameObject excluding)
    {
        if (!_gridContainerByMode.TryGetValue(mode, out var container) || !container) return 0;

        int index = 0;
        for (int i = 0; i < container.childCount; i++)
        {
            var child = container.GetChild(i).gameObject;
            if (child == excluding) continue;
            if (_rowsByGo.TryGetValue(child, out var entry) && entry.Kind == MusicRowKind.Downloadable)
                break;
            index++;
        }
        return index;
    }

    public void Close()
    {
        if (_state == MusicPopupState.Meditate)
        {
            if (!MeditateController.Current.IsCompleted)
            {
                var mode = GameModeManager.Instance.UserIntent;
                FunnelTrackingService.Instance.SetFeatureName($"meditate_{mode}");
            }
            else
            {
                FunnelTrackingService.Instance.SetFeatureName($"reward");
            }
        }
        else
        {
            FunnelTrackingService.Instance.SetFeatureName("play_mode");
        }


        VibrationHelper.Vibrate();
        PopupManager.Instance?.HideMusicPopup();
    }
}
