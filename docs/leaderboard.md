# Leaderboard

Covers `LeaderboardManager` (data/logic, plain C# singleton — **not** a MonoBehaviour, not on any
prefab) and `LeaderboardSceneManager` (UI, `Leaderboard/LeaderboardScene.prefab`). Two boards:
**Season** (partitioned into 6 leagues, Bronze → Mega, reset each season) and **Lifetime** (single
flat ranking, never resets).

## Data lifecycle (plain-C# singleton, not tied to the screen)

`LeaderboardManager` is a plain C# singleton, same shape as `AchievementManager`: it self-creates on
first `Instance` access (lazy `_instance ??= new LeaderboardManager()`, like `FitnessManager`) and
loads its `LeaderboardConfig` in the constructor via `Resources.Load<LeaderboardConfig>("LeaderboardConfig")`
(the asset lives at `Assets/_Project/Resources/LeaderboardConfig.asset`; it keeps its GUID, so the
`AchievementInfo` / `AchievementItemCell` serialized references to it are unaffected). The data layer
is deliberately **decoupled from the Leaderboard screen** so it fetches once per login and stays warm
on a 120s timer, whether or not the screen is open:

- **Bootstrap once at boot.** `LoadingSceneManager` calls
  `LeaderboardManager.Instance.InitializeSharedData()` (the `Instance` getter self-creates the
  singleton — no prefab lookup, no creation code in `LoadingSceneManager`). `InitializeSharedData`
  **restores the last persisted state** (`LoadPersistedData`, see below), subscribes to
  `BalancesManager.OnBalanceChanged`, and starts the refresh loop. It does **not** fetch here.
  Because the singleton isn't a GameObject, there's no `DontDestroyOnLoad`/active-state to manage —
  the loop runs on the UniTask player loop for the whole session.
- **Fetch once per login (main), throttled.** `FetchSharedDataAsync()` is fired (fire-and-forget) by
  `LoadingSceneManager.LoadTabBarAndNavigateAsync` on **every** login — boot *and* account switch
  (that path re-runs on re-login; the boot-only preload block does not) — so a fresh account never
  shows the previous one's cached rows. It is **throttled** (`LeaderboardSaveData.ShouldSkipFetch`):
  skipped only when the last *successful* fetch was less than `RefreshIntervalSeconds` ago **and there
  is cached board data to display**. The data guard matters — a save with a recent timestamp but no
  board data (a first run after adding these fields, or any partial state) must **not** skip, or the
  board would sit empty until the window elapsed. The last-fetch time is persisted, so the throttle
  **survives an app restart** — closing and reopening the app quickly won't re-fetch (and re-show) the
  same server snapshot, which only regenerates ~every interval. On logout the persisted state is reset
  (`LeaderboardSaveData` doesn't `PersistThroughLogout`), so an account switch always fetches.
  **Explicit-login override:** `FetchSharedDataAsync(bool force)` — when the user logs in by explicitly
  choosing **guest or account** (the `ChooseLoginPopup` callbacks and the post-tutorial auto-guest path
  in `CheckAuthAndNavigateAsync`, threaded through `LoadTabBarAndNavigateAsync(forceLeaderboardFetch: true)`),
  `force` is true so this one fetch bypasses the throttle even if the persisted window hasn't elapsed.
  The cached-credentials boot path leaves `force` false, so a quick app reopen stays throttled.
- **Persisted computed state (save after every update, display on a throttled restart).**
  `LeaderboardSaveData` stores the manager's **computed** state — `myDataSeason`, `rankListSeason`
  (per-league buckets), `currentSeasonTime`, `myDataLifetime`, `rankListLifetime`, and the lifetime
  server baseline (`lifetimeServerRows` + `lifetimeServerMyStarCore` / `lifetimeServerMyRank`) — plus
  `lastFetchUnixSeconds`. `LeaderboardManager.SaveToDisk(stampFetchTime)` writes it after **both**
  update paths: a fetch (`DoFetchAsync`, `stampFetchTime` = both boards succeeded) **and** a local
  star-core patch (`HandleBalanceChanged` / `RefreshMyDataFromLocal`, `stampFetchTime: false`).
  **Per-board null guard:** `SaveToDisk` only writes a board's fields when that board actually has
  data (`_myDataSeason` / `_myDataLifetime` non-null), so it never clobbers a saved board with null —
  e.g. a local/screen-open save running before the season fetch has populated won't erase a
  previously-saved season board (the bug where lifetime restored but season came back empty). A
  fetch therefore persists whichever board succeeded even if the other failed. Local patches never
  move the throttle window. The fetch save uses `SaveManager.FlushImmediate()`
  (durable at once, so a quick restart finds it); the frequent local-patch save uses the debounced
  `Flush()` (lifetime is re-derivable from the balance on next launch anyway). Storing the *computed*
  state (not the raw server payload) is what lets a local patch survive a restart too. On the next
  launch `LoadPersistedData`
  restores those fields straight into the in-memory caches, re-emits them (and re-feeds the
  achievement rank records), so the board displays immediately. The lifetime server baseline is
  restored too, so the first local patch after a restart simulates on the real snapshot instead of
  wiping every other row. When this session's fetch is **skipped** by the throttle, the restored data
  stays on screen until the next 120s tick; a non-skipped fetch overwrites it. Only whole (both-board)
  fetches stamp the throttle, so a partial failure retries rather than being locked out.
- **120s interval refresh (main).** `AutoRefreshLoopAsync` (an `async UniTaskVoid` loop driven by a
  session-lived `CancellationTokenSource`) re-runs the fetch every `RefreshIntervalSeconds` (120s,
  mirrors the React `REFRESH_INTERVAL`). An async loop (rather than a coroutine) is what lets the
  refresh run without a MonoBehaviour host. It delays *first*, so the per-login fetch above owns the
  initial load and the loop only supplies subsequent refreshes. The loop calls the underlying
  `DoFetchAsync` directly, **bypassing** the throttle — it is itself the interval cadence, so it must
  never be throttled against its own previous tick. Only a fully successful fetch (both boards)
  records the fetch time, so a partial failure retries on the next tick rather than being locked out.
- **Local simulation between fetches (sub).** `HandleBalanceChanged` (subscribed persistently in
  `InitializeSharedData`) patches the user's own row locally on a star-core change so it updates
  immediately without waiting for the next fetch — see the "Local-first my row" section below.
- **Screen open no longer fetches.** `LeaderboardManager` has no screen-tied fetch/refresh (it isn't
  a MonoBehaviour and has no `OnEnable`/`OnDisable` at all). Opening the screen just renders the
  already-cached data:
  `LeaderboardSceneManager.OnEnable` → `SelectTab` + `RefreshMyDataFromLocal` re-emit the cached
  season/lifetime data via the refresh events. If the 120s fetch (or a local change) lands **while
  the screen is open**, its refresh events fire and the visible list repaints live — this is retained
  as-is.
- **Each tab paints its OWN board on (re)open.** The season and lifetime panels are only toggled
  active/inactive (never destroyed) for the whole app session, so `SelectTab` must repaint the *active*
  tab from its own cached board — otherwise a stale/empty panel (or the other board's data) can linger.
  It emits **per tab**: the Season tab calls `manager.UpdateCurrentLeague()` (→ `EmitCurrentLeagueData`
  → `OnSeasonDataRefreshed`, plus `OnLeagueChanged` for the title/crown/arrows); the Lifetime tab calls
  `manager.EmitCachedLifetimeData()` (→ `OnLifetimeDataRefreshed` straight from `_myDataLifetime` /
  `_rankListLifetime`). It no longer emits the season board unconditionally on both tabs. Both emit
  helpers are no-ops until a fetch has populated that board, and `UpdateLeagueDisplay()` still runs for
  both tabs so the header is correct either way.

## Server fetch details
- `ApplySeasonData`/`ApplyLifetimeData` sort the server's `RankingList` by `StarCore` desc,
  partition the season list into league buckets via `LeagueForStarCore` (see below), and rank
  within each bucket/list by position (1-based). `MaxLeagueSize` (200) caps `clientRankInLeague`
  before it's trusted over the server's own `MyData.Rank`.
- **League ranges & boundaries (`LeagueForStarCore`).** A league spans
  `[GetMinStarScore(league), GetMaxStarScore(league)]`, where the upper bound is the **next league's
  minimum** (`GetMaxStarScore` = `MinStarCore` of `league + 1`, or `long.MaxValue` for the top tier).
  A value exactly on a boundary belongs to the **lower** league — with Silver's min at 1000, star
  core 1000 is still Bronze and Silver starts at 1001, matching the displayed "From 0 to 1000" /
  "From > 1000 to 5000" range text. `LeagueForStarCore` walks lowest → highest and returns the first
  league whose max the score doesn't exceed. It's the single source of truth for row bucketing (both
  the `ApplySeasonData` and `RefreshMySeasonDataLocal` parse loops) and for the user's own tier when
  their row isn't in the fetched list.
- **My league when my row isn't in the fetched list.** The user's own tier normally comes from
  where their row lands while walking `RankingList` (`foundMeInList`). If the server truncates the
  list to a top-N and the user sits below it, their row is absent — so `ApplySeasonData` falls back
  to `LeagueForStarCore(myStarCore)`, which maps the score to a tier via the same
  `LeaderboardConfig.MinStarCore` thresholds (highest tier met wins, Bronze is the floor) instead of
  leaving the tier at its Bronze default. Without this a high-scoring player outside the returned
  list would render as Bronze **and** miss the tier achievements their score has earned, since
  `GrantLeagueTierAchievements` keys off this tier.
- **Tie ordering is deterministic.** Every ranking sort (both server-parse paths and the two local
  re-rank paths, `RefreshMySeasonDataLocal` / `RefreshMyLifetimeDataLocal`) goes through the shared
  `CompareRanking` comparator: star core descending, then **user name ordinal ascending** as a
  stable tie-breaker. `List.Sort` is unstable, so without the secondary key, users tied on the same
  star core would be ordered arbitrarily and differently on each re-sort — making a tied user's
  positional rank jitter, so the value recorded into `SeasonRankRecord` / `HighestRankRecord` could
  land one off from the rank shown in the list (e.g. a user truly at 14 gets 13 or 15 recorded). The
  fixed tie-break keeps the same user at the same position across every sort, so the achievement
  rank always matches the row the user sees.
- League-tier and Mega-placement achievements (`GrantLeagueTierAchievements`, top-10/3/2/1) are
  granted **only** from a confirmed server fetch in `ApplySeasonData` — never from the local-patch
  path below, since placement isn't final until the server agrees.
- **Best-rank personal bests** are recorded from the server load paths *and* the local balance-change
  patch: `ApplySeasonData` and `HandleBalanceChanged` feed the user's tier + rank to
  `AchievementManager.UpdateHighestSeasonRank`, and `ApplyLifetimeData` and `HandleBalanceChanged` feed
  the lifetime rank to `UpdateHighestOverallRank`. Feeding the local patch means earning star core
  improves the records immediately, without waiting for the next fetch. Both keep only a strictly
  better standing (smaller rank number, tier-first for the season one), so a *spend* that worsens the
  local lifetime rank is rejected and never drags a record down — see `docs/achievement.md`
  § Leaderboard rank records.
- **Shared with Achievements (records don't depend on visiting the Leaderboard first).** Because
  those record updates are a side-effect of `ApplySeasonData` / `ApplyLifetimeData`, and the fetch is
  driven by the persistent data lifecycle above (per-login `FetchSharedDataAsync` + the 120s loop)
  rather than by opening the Leaderboard, opening the **Achievements** screen first still shows
  up-to-date `SeasonRankRecord` / `HighestRankRecord`. The same fetch feeds both screens, so the
  records come out identical whichever the user opens first.

## Local-first "my" row (no waiting on the 2-minute interval)

The server board is stale as soon as the user earns star core, so the user's **own** row (star
core, league, rank, and their entry inside the ranking list) is patched locally and immediately,
independent of the fetch interval. Season and lifetime now follow **different** rules for how that
local patch works:

### Season — delta tracking, never moves down

The season board only ever moves up, never down, even though the underlying
`BalancesManager.StarCore` balance can dip when the user spends star core elsewhere (shop, fusion).

`_lastKnownStarCoreBalance` (nullable) remembers the last observed raw balance.
`ConsumePositiveStarCoreDelta(currentBalance)` diffs the new balance against it and returns only
the positive part — 0 for a decrease (spend) or for the very first observation, which just
establishes the baseline without producing a delta. This is what lets the season board reflect
"how much did the user actually earn" instead of "what's the balance right now": a spend-then-earn
sequence still credits the earn even though the balance never climbs back above where it was
before the spend.

- `HandleBalanceChanged` (subscribed to `BalancesManager.OnBalanceChanged`, filtered to
  `TokenType.StarCore`) consumes the delta and, only if positive, calls
  `ApplyLocalSeasonStarCoreIncrease(increase)`.
- `ApplyLocalSeasonStarCoreIncrease(increase)` adds `increase` on top of whatever is currently
  cached (`_myDataSeason.starCore`) and passes that sum as the *candidate* into
  `RefreshMySeasonDataLocal`.
- **Merge rule** inside `RefreshMySeasonDataLocal`: the candidate replaces the cached "my" value
  only when it is **strictly greater** than what's cached. Since a cached+increase candidate is
  always greater when increase > 0, this always applies from the live-balance-change path — the
  check exists for the other caller (the fetch path, see below), where the candidate can
  legitimately be less than or equal.
- When the candidate wins, only the user's own row is touched: all league buckets are flattened,
  the user's row is updated/inserted, then everything is fully re-sorted and re-partitioned into
  leagues (so league, in-league rank, and position all stay consistent) — every other user's row
  keeps its server value.
- Whenever the current time is **outside the live season window** (`IsOutsideSeason()` — the season
  hasn't started yet, or has already passed its `endDate`), the season side is frozen at the server's
  value and further local increases are skipped — star core earned before the season opens or after it
  closes still flows into the lifetime board. `HandleBalanceChanged` also skips the `SeasonRankRecord`
  update in this window (the lifetime board / `HighestRankRecord` are season-independent and keep
  updating).

**Surviving a server fetch.** `ApplySeasonData` snapshots the currently-cached value
(`previousSeasonStarCore`) *before* overwriting `_myDataSeason` with the freshly-parsed server
data, then passes that snapshot as the candidate into `RefreshMySeasonDataLocal`. This preserves a
local increase across the 2-minute fetch even when the user's current spendable balance is, by
then, lower than the cached leaderboard value (they spent some of what they earned) — the raw
balance is never compared directly against server data, only the previously-displayed value is.

**Season-rollover exception.** The carried `previousSeasonStarCore` floor belongs to whatever
season was last fetched, but `LeaderboardManager` is a session-long singleton whose state survives
across screen close/reopen (and across the 120s fetches). So after a **new season has started**,
that floor is from the *old* season. `ApplySeasonData`
therefore compares the fetched `CurrentSeason.Season` id against the cached `_currentSeasonTime.seasonId`;
on a mismatch (`seasonChanged`) it floors with **this fetch's own** `myStarCore` instead of the
stale carried value, so the fresh (correctly lower) new-season server value stands rather than the
previous season's higher score. It also resets `_lastKnownStarCoreBalance = null` so the local
earn-delta baseline re-seeds for the new season. Note this is distinct from `IsOutsideSeason()`, which
covers any time the current season isn't live — before its `startDate` (upcoming) or after its
`endDate` has passed (ended) but no new season has begun yet.

### Lifetime — trust the server on fetch, simulate local changes in between

Unlike season, the lifetime board **fully trusts the server on every fetch** and only *simulates*
a local star-core change in the window between fetches (so an earn/spend shows immediately instead
of waiting up to `RefreshIntervalSeconds`). The next fetch resets everything back to the server.

**On fetch (`ApplyLifetimeData`).** The server already returns `RankingList` sorted by star core
desc, and `MyData.Rank` is the user's position in that ordering. So:
- The list is **stable-sorted** (`OrderByDescending`, not `List.Sort` with a tie-break) so tied rows
  keep the server's order — a client tie-break would move the user's row within a tie group and make
  its positional rank disagree with `MyData.Rank`. Ranks are then purely positional (1..N).
- The user's own row is placed by **`MyData.Rank`**: when the server rank is within the top-N
  (`MaxLeagueSize`), the user's row is physically **moved** to that position in the list and the list
  is renumbered, so the list agrees with `MyData.Rank` even when the star-core sort (or the server's
  own ranking) would land them elsewhere (e.g. sorted position 50 but `MyData.Rank` 2 → moved to the
  2nd slot). When the rank is beyond the cap, the list is left as-sorted and only `MyData` carries the
  user's standing.
- `_myDataLifetime` takes the server's `MyData` star core + rank verbatim.
- The server list + MyData standing are cached in `_lifetimeServerRows` / `_lifetimeServerMyStarCore`
  / `_lifetimeServerMyRank` as the baseline for simulation.

**Between fetches (`SimulateLifetimeLocalChange`, from `RefreshMyLifetimeFromLocalBalance`).** Always
rebuilt from the cached server snapshot (never the previously-simulated list, so repeated sims don't
accumulate drift), minus the user's own row, then:
- `MyData`'s **star core is always updated** with the new value (the user's summary row).
- A **zero** balance stays **unranked** (`rank = -1`, shown as `"-"`), matching the season board.
- Otherwise the new rank is recalculated at the **bottom of any tie group**: `rank = (rows strictly
  above) + (rows with equal star core) + 1`.
- **rank ≤ `MaxLeagueSize` (200):** update `MyData.rank` **and** place the user's row in the list at
  that rank (push everyone below down one, drop anyone past the cap), then renumber.
- **rank > 200:** **`MyData.rank` is left unchanged** (the top-200 list can't place the user
  accurately) and the `RankingList` stays as the server snapshot — only the star core moved.

**Triggers:**
1. `LeaderboardManager.HandleBalanceChanged` — any star-core change while the leaderboard screen is
   open updates rank/list live (season only on a genuine increase, lifetime on any change),
   without waiting for #2 or #3.
2. `LeaderboardSceneManager.OnEnable` calls `RefreshMyDataFromLocal()`, which runs the season delta
   check and unconditionally refreshes lifetime from the raw balance — this re-emits the current
   cached/simulated data so the freshly-opened UI paints it right away (the refresh events now have a
   subscriber). State like `_myDataSeason` / `_lastKnownStarCoreBalance` persists on the singleton
   across screen close/reopen.
3. Every server fetch — `ApplySeasonData` re-offers the previous cached season value per the merge
   rule above; `ApplyLifetimeData` fully trusts the server for lifetime (no local re-apply — the
   local simulation only runs from #1/#2 between fetches).

Because `LeaderboardManager` is a session-long singleton, the `OnBalanceChanged` subscription (#1)
is live for the **whole app session** (subscribed in `InitializeSharedData`), so the user's own row
is kept current even while the board is closed; #2 then just repaints that current state on open.

## Browsed league vs. the user's own league

`LeaderboardManager.CurrentLeague` (`_currentLeague`) is UI browse state — which league's bucket
the scroll list currently shows — and is **not** the same as the user's real league
(`MyLeague`, i.e. `_myDataSeason.league`). The "MyDataRow" summary at the top of the Season panel
always reflects `MyLeague` (via `_myDataSeason`, kept accurate by the local-patch logic above), but
the scrollable list below only shows `_rankListSeason[CurrentLeague]` — so if the two leagues
differ, the user's own row appears correctly in the summary but is absent from the list below it
(they've moved into a different league bucket than the one being browsed).

`LeaderboardSceneManager.SelectTab` defaults `CurrentLeague` to `MyLeague` whenever the Season tab
is opened, so the two agree by default; the left/right arrows (`PrevLeague`/`NextLeague`) can still
move `CurrentLeague` away from `MyLeague` to browse other leagues within that session. If season
data hasn't been fetched yet when the tab opens (`HasMySeasonData == false`), `CurrentLeague` falls
back to Bronze and `_pendingLeagueSync` catches the next `OnSeasonDataRefreshed` to jump to the now-
known `MyLeague` exactly once.

## Username changes (rename) & stale server rows

When the user renames themselves, `PopupProfile` calls `LeaderboardManager.SetUserName(oldName,
newName)` after the server `ChangeName` succeeds. The server updates the account record immediately,
but the leaderboard **snapshot** returned by the `leaderboard` / `leaderboard_lifetime` endpoints only
regenerates on its own cadence — so a fetch that lands within the ~2-minute `RefreshIntervalSeconds`
window after a rename can still list the user under the **old** name. Without handling, that stale row
would render as a separate "ghost" player while the local-patch logic adds the user's real row under
the new name (a visible duplicate).

`SetUserName` does two things:

1. **Immediate patch** — renames the user's own cached rows (`_myDataSeason`, `_myDataLifetime`, and
   the matching entry in each `_rankListSeason` bucket / `_rankListLifetime`) from `oldName` to
   `newName`, so the open screen updates instantly without waiting for a fetch.
2. **Remembers the old name** — appends `oldName` to `_oldUserNames` (skipping no-op renames and
   dupes; renaming *back* to a remembered name drops it from the list, since it's the live name
   again). This list is the record of names the server snapshot might still be lagging on.

On the **next** (and every subsequent) fetch, `ApplySeasonData` / `ApplyLifetimeData` run each parsed
row through `NormalizeMyRowIdentity(row, myName)`:

- `IsMyRowName` treats a row as the user's own when its name is either the live `myName` **or** any
  entry in `_oldUserNames`.
- A matched row is re-mapped onto the **current identity**: `userName` → live name, `avatar` →
  the current avatar (`AvatarManager.Instance.GetData().ToServerString()`, the inverse of
  `UserAvatarData.ParseFromServer`). The returned effective name is what the season loop uses for
  league/rank detection, so the re-mapped row is correctly recognized as "mine".
- **Star core is deliberately not overridden here.** The user's own score on each board is owned by
  `RefreshMySeasonDataLocal` (season: only ever moves up) and `RefreshMyLifetimeDataLocal` (lifetime:
  mirrors the live balance), both of which run at the end of the respective `Apply*` and find the row
  by the now-current name. Overriding star core during parse would fight those rules.

`_oldUserNames` is in-memory only and is cleared by `ResetState()` on sign-out (a new account starts
with no rename history). It relies on the same name-based identity assumption as the pre-existing
immediate-patch loop; because a server snapshot represents one account as a single row, an old-name
and new-name row don't coexist in the same fetch.

## Sign-out / account switch

`LeaderboardManager` is a session-long C# singleton (never rebuilt across sign-out — the static
`_instance` persists) — so its cached fields (`_myDataSeason`, `_myDataLifetime`, `_rankListSeason`,
`_rankListLifetime`, `_currentSeasonTime`, `_lastKnownStarCoreBalance`, `_oldUserNames`) survive a
sign-out on their own. `ResetState()` clears all of them back to their constructor defaults
(`_currentLeague = League.Bronze`, everything else null/empty) and is called from
`LoadingSceneManager.RestartLoginFlow()` alongside the other managers' resets, so signing out and
logging into a different (e.g. guest) account doesn't briefly show the previous
account's cached star core, league, or ranking rows before the next fetch overwrites them — without
it, `ApplySeasonData`'s `previousSeasonStarCore` snapshot could even resurrect the old account's
star core under the new account's username via the "candidate is ahead of cached" merge rule.

**Account switch via login-from-Settings is a SEPARATE reset path.** Linking/logging into an account
from the Settings screen (`SettingSceneManager` → `GoogleLoginService`/`AppleLoginService` →
`ServerBackup.LoadFromServerAsync`) does **not** run `RestartLoginFlow`, so `ResetState()` would never
fire on that path on its own. `LoadFromServerAsync` (the single choke point that replaces all local
data with the new account's — for both Google and Apple, new and existing accounts) therefore calls
`LeaderboardManager.Instance?.ResetState()` in its Step 1, right after `SaveManager.DeleteAll()`.
`DeleteAll` only wipes the *persisted* `LeaderboardSaveData` (so the throttle can't skip and
`LoadPersistedData` won't restore stale rows), not the in-memory singleton fields — so without this
explicit reset the previous account's `_myDataSeason` survives and the post-login fetch's
`ApplySeasonData` floors the new (lower) season score back up to it via the never-goes-down merge:
**lifetime updates correctly but season keeps showing the old account's data.** The reset runs before
`LoadBalancesAsync` fires `OnBalanceChanged`, so the balance-change handler starts from a clean
`_lastKnownStarCoreBalance` baseline.

## List rendering (virtualized / recycling scroll)

Both scroll lists (the per-league season list and the lifetime list) are rendered by
`RecyclingRankingList` (`Leaderboard/RecyclingRankingList.cs`), one instance per `ScrollRect`,
created lazily by `LeaderboardSceneManager` (`SeasonList` / `LifetimeList`). Rendering runs on every
data refresh (~every 2 minutes) and on every league switch, and each row is heavy — the
`LeaderboardItem` prefab holds an `AvatarRenderer` (8 stacked `Image` layers) plus rank icons and
TMP texts, and `MaxDisplayItems` caps a list at 200 rows.

**Why virtualize:** the earlier approaches (`Destroy`/`Instantiate` every refresh, then object
pooling) still kept **all** rows active under a `VerticalLayoutGroup`, so a 200-row list paid a full
layout rebuild on every change — the scroll hitch. Virtualization instantiates only the rows that
fit the viewport (plus a small buffer) and recycles them as the user scrolls, so cost is O(visible)
≈ 12 rows regardless of list length, for both instantiation and layout.

**How it works** (`RecyclingRankingList`):

- `SetData(data, max)` sizes the content to the full virtual height (`count * (rowHeight + spacing)
  − spacing`), resets scroll to the top, and lays out the visible window.
- On every `ScrollRect.onValueChanged`, `UpdateVisible` computes the first visible index from
  `content.anchoredPosition.y / stride` and a pool size from the **current** viewport height
  (`ceil(viewportHeight / stride) + 1 + buffer`) — so it self-adjusts to any screen size /
  orientation; the season ScrollView stretching with screen height is fine.
- Each row's pool slot is `dataIndex % poolSize`; within a contiguous window no two indices share a
  slot, so a row rebinds (repositions + `SetData`) **only** when it actually recycles, not every
  frame. Rows leaving the window are `SetActive(false)`.
- Row metrics come from `LeaderboardSceneManager` serialized fields `rowHeight` (144), `rowSpacing`
  (20), `rowBuffer` (2) — keep these in sync with the prefab.
- `LeaderboardSceneManager.SelectTab` calls `Refresh()` on the shown list, because data can be bound
  while the panel (and its viewport) is inactive — see the synchronous `UpdateCurrentLeague` →
  `OnSeasonDataRefreshed` path in `SelectTab`, which fires before the panel is `SetActive(true)`.
  `Dispose()` (removes the scroll listener) is called from `OnDestroy`.

**Prefab setup — handled in code, no manual Editor changes needed:**

The recycler makes itself robust so the lists work regardless of the prefab's layout wiring:

- In its constructor it **disables** any `LayoutGroup` and `ContentSizeFitter` found on the content.
  A `ContentSizeFitter` would otherwise clamp the content height to only the active (pooled) rows —
  the classic symptom being *"the list only scrolls ~10 rows"* — and a `LayoutGroup` would override
  the row positions.
- When it instantiates each row it forces the row's RectTransform to top-stretch (AnchorMin (0,1) /
  AnchorMax (1,1)), pivot y = 1, `sizeDelta = (0, rowHeight)` — so `anchoredPosition.y` placement is
  correct no matter how the prefab root was anchored, and the row width follows the content.

The content RectTransform itself must stay top-anchored (AnchorMin/Max y = 1, pivot y = 1) — that is
already how `LeaderboardScene.prefab` ships. The one value to keep in sync manually: if the row
height or gap changes in the prefab, update `rowHeight` / `rowSpacing` on the
`LeaderboardSceneManager` component to match.

## Key files

- `Leaderboard/LeaderboardManager.cs` — fetch, merge/local-patch logic, league partitioning, events.
- `Leaderboard/LeaderboardSceneManager.cs` — UI wiring, tab/league switching, countdown, list render.
- `Leaderboard/RecyclingRankingList.cs` — virtualized/recycling scroll list used by both boards.
- `Shared/BalancesManager.cs` — `StarCore` property + `OnBalanceChanged` event source.
