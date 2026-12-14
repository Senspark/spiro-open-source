# Achievement System

## What it does

Tracks and displays two categories of user achievements:
- **Personal Bests** — 9 stat-based milestones (e.g. longest streak, total playtime). Each has a per-day `count` (reset to 0 at the new day — see [New-day rollover](#new-day-rollover)) that increments as its condition fires, and an all-time best `maxCount` (+ date) that is refreshed whenever `count` reaches it. The UI displays `maxCount` (the record).
- **Rewards** — milestone rewards unlocked by completing in-game actions (e.g. first meditation, Focus sessions, fusion counts).

Achievements are shown in `AchievementScene` and the top-3 personal bests surface in `ProfileScene`.

---

## Data model

### Runtime data (`AchievementManager`)

| Class | Fields | Purpose |
|---|---|---|
| `PersonalBestData` | `AchievementType type`, `int count`, `int maxCount`, `string date`, `bool isNew` | Live record for one personal-best stat; `count` is today's running value (reset to 0 at the new day, except non-reset types), `maxCount` is the all-time best (survives the reset), `date` is when `maxCount` was last set, `isNew` flags a new record not yet seen by the user |
| `RewardData` | `AchievementType type`, `int count`, `string date`, `bool isNew`, `int progress`, `bool isClaimed` | Live record for one reward milestone; `isNew` flags a newly earned reward not yet seen by the user; `progress` is a 0-based index into `RewardDataEntry.conditions[]` selecting the active tier; `isClaimed` is `true` when the final tier has been claimed and no more tiers remain |

Both are stored in-memory lists inside `AchievementManager` and persisted to `PlayerPrefs` as JSON.

### Config data (`AchievementConfig` ScriptableObject)

Two separate serialized lists with distinct entry classes:

| Class | Fields | Used for |
|---|---|---|
| `AchievementConfig` | `Sprite fallbackLockedFrame`, `Sprite fallbackLockedFrameInfo`, `List<PersonalBestEntry> personalBests`, `List<RewardEntry> entries` | Root asset; the two fallback frames are used when a reward entry leaves its own locked frame unset |
| `PersonalBestEntry` | `AchievementType type`, `PersonalBestDataEntry dataEntry` | Personal best config |
| `PersonalBestDataEntry` | `string name`, `string desc`, `AchievementFrameType frameType` | Display data for a personal best; `frameType` selects the frame styling (sprite + count material/color) from `AchievementFrameConfig` |
| `RewardEntry` | `AchievementType type`, `RewardDataEntry dataEntry` | Reward config |
| `RewardDataEntry` | `Sprite mascot`, `Sprite mascotInfo`, `string name`, `Sprite lockedFrame`, `Sprite lockedFrameInfo`, `RewardDataConditionEntry[] conditions`, `string completeText` | Display data for a reward; `lockedFrame` (cell) / `lockedFrameInfo` (info panel) are shown before the first condition is reached |
| `RewardDataConditionEntry` | `int condition`, `string desc`, `AchievementFrameType frameType`, `string rewards` | One milestone threshold — `frameType` selects the per-tier frame styling from `AchievementFrameConfig` (see below), plus description and reward string |

> The count-text `Material`/`Color` all live on `AchievementFrameConfig` (below): the shared locked pair `lockedMat`/`lockedColor`, and the per-entry unlocked pair `frameMat`/`frameColor`. `AchievementConfig` no longer carries any count-text material/color.

Asset path: `Assets/Script/AchievementConfig.asset`

### Frame config (`AchievementFrameConfig` ScriptableObject)

A separate asset that maps a per-tier `AchievementFrameType` to its frame visuals. Backed by a **single** lazily-built dictionary (`GetFrame(type)` → `EnsureDictionary()`), mirroring `AchievementConfig`'s lookup pattern.

| Class | Fields | Used for |
|---|---|---|
| `AchievementFrameConfig` | `Material lockedMat`, `Color lockedColor`, `List<AchievementFrameEntry> entries` | Root asset; the shared locked count-text mat/color, plus `GetFrame(AchievementFrameType)` returning the matching entry (or `null`) |
| `AchievementFrameEntry` | `AchievementFrameType type`, `AchievementFrameDataEntry dataEntry` | One frame mapping |
| `AchievementFrameDataEntry` | `Sprite frameImg`, `Material frameMat`, `Color frameColor` | The frame sprite plus the count-text material/color applied when **unlocked** |

`AchievementFrameType` (defined in `AchievementFrameConfig.cs`): `Frame1`…`Frame8`, then the 8 personal-best names (`SuperMeditation`, `LongestStreak`, `StarCoreRecord`, `QualitySession`, `TotalPlaytime`, `SuperLevel`, `FusionMaster`, `MasterCollector`, `DiplomacyGod`).

Both `AchievementItemCell` and `AchievementInfo` hold a serialized `frameConfig` (`AchievementFrameConfig`) reference alongside `config`, and resolve the frame the same way for **both** reward and personal-best cells:
- **Reward** → `frameConfig.GetFrame(conditionEntry.frameType)`.
- **Personal best** → `frameConfig.GetFrame(dataEntry.frameType)`.

When the lookup returns an entry with data, `frameImg` sets the frame sprite and, if **unlocked**, `frameMat`/`frameColor` style the count text. When **locked** (a reward below its first condition, or a personal best with `maxCount < 1`), the count text uses `frameConfig.lockedMat`/`lockedColor` instead.

> **Count material vs. the localization font.** `frameMat`/`lockedMat` are authored on the reference **LiberationSans SDF** font. Under a language whose font is swapped (e.g. NotoSansJP), `LocalizedText.ApplyFont` re-fonts the count text only on **enable / language change** — a plain `RefreshAchievement()` (no active-toggle, no language switch) would leave the LiberationSans atlas material on the swapped-font text and render the digits in the wrong font. So `AchievementItemCell` never assigns these materials raw: `ApplyCountMaterial(mat)` re-bases the style onto the count text's **current** font via `LocalizationService.ResolveMaterialVariant(font, suffix)` (suffix = the `LiberationSans SDF - <suffix>` catalog name), falling back to the authored material when the font is the reference LiberationSans or the style can't be resolved. See localization.md → "Material presets across a font swap".

Asset path: `Assets/_Project/Scripts/Script/AchievementFrameConfig.asset`

**Locked-frame lookup with fallback.** `AchievementConfig` exposes two helpers that return the per-reward locked frame, falling back to the shared fallback sprite when the entry leaves it unset:
- `GetLockedFrame(RewardDataEntry)` → `dataEntry.lockedFrame ?? fallbackLockedFrame` (used by `AchievementItemCell`).
- `GetLockedFrameInfo(RewardDataEntry)` → `dataEntry.lockedFrameInfo ?? fallbackLockedFrameInfo` (used by `AchievementInfo`).

`AchievementManager.GetLockedFrame(RewardDataEntry)` delegates to the config's `GetLockedFrame` (falling back to the raw `dataEntry.lockedFrame` if the config didn't load), so cells that only hold `dataEntry` can resolve the fallback.

### `AchievementType` enum

Defined in `AchievementConfig.cs`. First 9 values are Personal Bests; the rest are Rewards:

```
// Personal Bests (indices 0–8)
SuperMeditation, LongestStreak, StarCoreRecord, QualitySession,
TotalPlaytime, SuperLevel, FusionMaster, MasterCollector, DiplomacyGod

// Rewards (indices 9+)
Med_01, Med_02, … Sq_01, Str_01, Zen_01, Fus_01, Sc_01, Aqu_01, Com_01, Prs_01, …
```

---

## AchievementManager (singleton)

`DontDestroyOnLoad`. Created in `LoadingSceneManager.Start()`. Access via `AchievementManager.Instance`.

### Initialization

On `Awake()` calls `Load()`:
1. Reads `KEY_ACHIEVEMENT_PERSONAL_BEST` from `SaveManager` (JSON → `PersonalBestListWrapper`).
2. If empty, seeds defaults via `SeedPersonalBestDefaults()` — creates one `PersonalBestData` per type in `PersonalBestTypes[]` with `count = 0`, `maxCount = 0`, `date = ""`, `isNew = false`. If **non-empty**, `BackfillMissingPersonalBests()` appends a default entry for any `PersonalBestTypes[]` type absent from the loaded save (so a save written before a type was added still gains it), saving once if anything was added.
3. Reads `KEY_ACHIEVEMENT_REWARD` from `SaveManager` (JSON → `RewardListWrapper`).
4. If empty, seeds defaults via `SeedRewardDefaults()` — creates one `RewardData` per type in `RewardTypes[]` with `count = 0`, `isNew = false`. If **non-empty**, `BackfillMissingRewards()` does the same missing-type backfill against `RewardTypes[]`.

> **`InitAsync()` re-derives records from live sources at boot.** It calls `Load()`, then computes the sync via `UpdatePersonalBestsInternal() | UpdateRewardsInternal()` (both return a dirty flag and do **not** save/push themselves — matching names/shape so `InitAsync` coalesces them), saves once at the end if either changed, then calls `PushToServer()` **unconditionally** — the debounced push also flushes any delta left unsynced by a previous failed push or an app close inside the debounce window, and makes no network call when the baseline is already current.
>
> **`UpdatePersonalBestsInternal()`** re-derives the five singleton-backed personal bests from their sources, refreshing each all-time record:
> ```
> StreakRecord    ← StreakManager.GetMeditationStreakCount()      (when StreakManager exists)
> ZenRecord       ← SpiritLevelManager.Level                      (when SpiritLevelManager exists)
> StarCoreRecord  ← (int)BalancesManager.StarCore                 (when BalancesManager exists)
> PlaytimeRecord  ← Floor(PlaytimeSaveData.totalPlaytime / 60)    // hours
> MasterCollector ← # items above "common" across Fish + FishTank + Landscape  (GetAboveCommonInventoryCount; a missing manager counts as 0)
> ```
> Because of boot order (`BalancesManager` → `SpiritLevelManager` → `AchievementManager` → `StreakManager` → … → inventory managers), `StreakManager` and the inventories don't exist yet at `AchievementManager.InitAsync()`. `StreakRecord` is re-derived when `StreakManager.InitAsync()` calls `SyncPersonalBests()`, and `MasterCollector` when `LoadingSceneManager.SetupInventoryManagers()` calls `SyncPersonalBests()` after the inventories load.
>
> **`UpdateRewardsInternal()`** syncs the queryable reward types from the same live sources (each guarded by its singleton), via `SetRewardInternal` (set-if-greater):
> ```
> StreakGuru       ← StreakManager.GetMeditationStreakCount()
> ZenMaster        ← SpiritLevelManager.Level
> CoreHunter       ← (int)BalancesManager.StarCore
> AquariumCurator  ← FishTankManager.GetFishTanks().Count
> MarineCollector  ← FishManager.GetFishes().Count
> LandscapeCurator ← LandscapeManager.GetLandscapes().Count
> MeditationAdept  ← Floor(PlaytimeSaveData.totalPlaytime / 60)
> UltimateCurator  ← 1 when all three inventories hold a "super_legend" item (CheckSuperLegendCollection)
> ZenHarmony       ← 1 when all 8 per-mode mastery rewards are maxed (CheckZenHarmony)
> ```
> Same boot-order caveat as the personal bests: at `AchievementManager.InitAsync()` the meditation
> and inventory managers don't exist yet, so `StreakGuru`, the three `*Curator`/`Collector` rewards,
> and `UltimateCurator` **cannot** be derived there — only `CoreHunter`, `ZenMaster` and
> `MeditationAdept` (whose sources exist earlier) resolve at boot. To fill in the rest,
> `LoadingSceneManager` runs a **second pass** — `AchievementManager.RefreshDerivedRewards()` — right
> after `SetupMeditationService()` (by which point the inventory and streak managers exist), mirroring
> how the PB side re-runs its derivation post-inventory. Without this pass a reset/re-seeded reward
> list would leave those rewards stuck at 0 until an unrelated gameplay event or a server restore.
>

> **The cumulative all-time records** (`MeditationRecord`, `QualitySession`, `FusionRecord`) are **not** synced and **not** daily-reset — they only ever increase via `UpdatePersonalBest` at their condition event (see [Stat integrations](#stat-integrations)). **The three per-day records** (`MeditationRecordDay`, `StarCoreRecordDay`, `PlaytimeRecordDay`) count up during the day and reset to 0 at rollover (`maxCount` keeps the best single day).

### Public API

| Method | Description |
|---|---|
| `GetPersonalBestData()` | Returns a **filtered copy** — only entries with `maxCount > 0` (untouched records are hidden). `FindAll` returns a new list, so the stored order is untouched |
| `GetRewardData()` | Returns a sorted copy of `_rewards` — by `progress` desc, then `isNew` desc |
| `GetRewardCount(AchievementType)` | Current stored `count` for a reward type, or `0` if there's no entry. Used by `CheckFoundingFlowAsync` to skip the server call when the reward is already granted |
| `GetLockedFrame(RewardDataEntry)` | Reward's locked frame with the config's shared fallback applied when unset; delegates to `AchievementConfig.GetLockedFrame` |
| `UpdatePersonalBest(AchievementType, int delta = 1)` | Adds `delta` (default 1) to `count` (via `UpdatePersonalBestInternal` → `SetPersonalBestInternal`); when the new `count >= maxCount`, refreshes the record (`maxCount = count`, `date` = today, `isNew = true`). Saves + pushes if changed. Primary path for the cumulative and per-day types |
| `SetPersonalBest(AchievementType, int value)` | Sets `count` to an absolute `value` (never lowers it — set-if-greater); refreshes the record when the new `count >= maxCount`. Used for the singleton-backed records (e.g. `StreakRecord` ← streak, `ZenRecord` ← spirit level). Saves + pushes if changed |
| `ResetDailyCount()` | Zeroes the `count` of the three per-day records only (`MeditationRecordDay`, `StarCoreRecordDay`, `PlaytimeRecordDay` — leaves `maxCount`/`date`/`isNew` intact). Everything else (cumulative and singleton-backed records) is left untouched. Saves + pushes if changed. Called from `DailyManager.ResetData()` at the new day — see [New-day rollover](#new-day-rollover) |
| `UpdateReward(AchievementType, int delta = 1)` | Adds `delta` (default 1) to the reward's `count` (via `UpdateRewardInternal` → `SetRewardInternal`), then re-evaluates the `ZenHarmony` meta-reward (`CheckZenHarmony`). Use for count-up events that increment once per occurrence (per-mode sessions, fusions, quality meditations). Saves + pushes if changed |
| `SetReward(AchievementType, int value)` | Sets the reward's `count` to an absolute `value` (never lowers it — set-if-greater). Use for values sourced from an absolute progression/collection size (levels, star cores, collection counts, streaks) or one-time unlock flags (league/rank tiers, FirstSplash). Saves + pushes if changed |
| `ClearIsNew(AchievementType)` | Clears `isNew` on the matching entry in both `_personalBests` and `_rewards`; if at least one entry changed, saves **and pushes** — `isNew` is part of each entry's sync signature, so the cleared badge must reach the server or it would reappear on the next device / restore |
| `SaveRewards()` | Public wrapper around `Save()` — used by `AchievementInfo.HandleClaim` to persist `progress` and `isClaimed` |
| `RefreshSuperLegendCollection()` | Calls `CheckSuperLegendCollection()` (sets `UltimateCurator` to 1 once all three inventories hold a `super_legend` item) and saves if it was newly met. Called from each inventory manager's `Save()` |
| `RefreshDerivedRewards()` | Public save+push wrapper around `UpdateRewardsInternal()`: re-derives the source-backed rewards and saves + pushes once if changed. Called from the boot step in `LoadingSceneManager` right after `SetupMeditationService()`, so `StreakGuru`, the `*Curator`/`Collector` rewards and `UltimateCurator` — which the inventory/streak managers weren't around to derive at `InitAsync()` — are filled in. Values only rise (`SetRewardInternal` is set-if-greater), so it can't lower a real reward |
| `SyncPersonalBests()` | Public standalone save+push wrapper around the private `UpdatePersonalBestsInternal()` core; re-derives the singleton-backed records and saves + pushes once if changed. Called by `StreakManager.InitAsync()`, the post-inventory boot step in `LoadingSceneManager`, and after a guest re-seed (`ChooseLoginPopup`). At boot, `InitAsync()` calls the non-saving core directly so its push coalesces with the reward sync |
| `SeedDefaults()` | Clears both lists **and the sync baseline** and re-seeds `PersonalBestTypes`/`RewardTypes` defaults — used on guest sign-in when there's no server data to restore |
| `SeedDefaultsAndPush()` | Guest-login entry point (called from `ChooseLoginPopup.HandlePlayAsGuest`): `SeedDefaults()` → `UpdatePersonalBestsInternal()` (re-derive singleton-backed records) → `Save()` → `PushToServer()`. Because `SeedDefaults` cleared the sync baseline, the push sends every seeded entry as a **single full delta**, storing the new guest's achievement data server-side. The push's `MakeSureAuthenticate` lazily awaits guest registration first (sharing the in-flight `Register` call), so nothing is lost if registration hasn't completed |
| `EnsureSeededAndPush(bool forceFullPush)` | Account-login store (called from `ServerBackup.LoadAchievementAsync` only after a **successful** pull): `BackfillMissingPersonalBests()`/`BackfillMissingRewards()` (seed any type the server didn't provide) → optionally clear the baseline → `Save()` → `PushToServer()`. **`forceFullPush = true`** (brand-new account, empty server record — `hadData == false`): clears the baseline so the full seeded set is stored server-side as one delta (needed because `ApplyServerData` re-baselined the local defaults). **`forceFullPush = false`** (existing account): baseline already matches the merged server data, so it's a normal **delta** push — sends only the newly-backfilled types, or makes **no network call** when nothing was missing |
| `PushToServer()` | Fire-and-forget **debounced delta** push to `"push_achievement"` — cancels the pending push, restarts a 2 s window, then delegates to `PushDeltaAsync` (see [Delta sync](#delta-sync)). Safe to call from every mutator: a burst collapses into one request |
| `PullFromServerAsync()` | Pulls from `"user_achievement"` endpoint and `ApplyServerData`-merges the result, then runs `ReconcileRewardConditions()` on the merged data (see [Reward condition reconcile](#reward-condition-reconcile-config-threshold-increase)); returns `(success, hadData)` — `success` is `true` only when the pull **succeeded and was applied** (so `ServerBackup` never overwrites an existing account after a failed pull), and `hadData` is `true` when the server actually returned entries (`false` = brand-new account with an empty server record, which drives `forceFullPush`) |
| `ReconcileRewardConditions()` | Clamps every reward's progression back to a state consistent with its stored `count` under the **current** config thresholds, then saves + pushes the delta if anything changed (idempotent — no network call when already consistent). Called after `ApplyServerData` in `PullFromServerAsync`; the boot pass folds the non-saving core into `InitAsync`. See [Reward condition reconcile](#reward-condition-reconcile-config-threshold-increase) |
| `ReconcileFromServerIfSeededEmptyAsync()` | Boot self-heal. **No-ops unless `_pushSuppressedUntilReconcile` is set** (this session seeded from an empty save); when set, runs `PullFromServerAsync()` → (on success) `EnsureSeededAndPush(forceFullPush: !hadData)` — the same pull+reconcile as the login restore. Called from `LoadingSceneManager.LoadTabBarAndNavigateAsync()` (login-confirmed). The only boot-time achievement pull; see [Boot push gating](#boot-push-gating-protects-server-data-from-a-lost-local-save) |
| `ApplyServerData(ServerAchievementData)` | **Upserts** each server entry into the local lists **by type** (updates an existing entry in place, adds an unknown one) — types the server didn't send are left untouched, so a partial/delta pull won't wipe local entries. Then **rebuilds the sync baseline** (`RebuildSyncBaseline`) so the merged data isn't re-pushed, clears `_pushSuppressedUntilReconcile`, and saves |
| `CheckFoundingFlowAsync()` | One-time, account-only startup check for the `FoundingFlow` reward — pulls `Pull<bool>("user_checkFoundingFlow")` only when the `checkFoundingFlow` PlayerPrefs flag is still `false` and `GetRewardCount(FoundingFlow) == 0`; a `true` response grants + pushes the reward and latches the flag. See [FoundingFlow one-time check](#foundingflow-one-time-check) |
| `UpdateCommunityBuilderFromServerAsync()` | Fetches the current user's friend total (`ServerApiCall.GetFriendCount(allFriend: true)` → `POST /api/community/friend_count`, body `{ "all_friend": true }`, response `{ "data": { "friend_count": N } }`) and feeds it into the `CommunityBuilder` reward via `SetRewardInternal` (set-if-greater, same path as every other derived reward) — a strictly-greater count raises count + stamps date/isNew on reaching a tier, then saves + pushes; equal-or-lower no-ops. Returns `true` when the reward changed. Called **(1)** at the end of `PullFromServerAsync()` (right after the achievement data is applied) and **(2)** from `PopupProfile` when the current user opens their **own** profile (which re-renders the reward cells if it changed). A failed/unavailable call leaves the reward untouched (logged only) |
| `ResetState()` | Clears in-memory lists **and the sync baseline** on logout (no disk write; `achievement.sav` is wiped by `SaveManager.DeleteAll`) |

### Private helpers

| Method | Description |
|---|---|
| `SetPersonalBestInternal(type, value)` | Set-if-greater core for personal bests: sets `count` to `value` when higher; if the new `count >= maxCount`, raises `maxCount`, stamps `date` = today, sets `isNew`. No save. Returns `true` if changed |
| `UpdatePersonalBestInternal(type, delta)` | Adds `delta` to the entry's current `count` then routes through `SetPersonalBestInternal`; no-op when `delta == 0` or the entry is missing; no save. Returns `true` if changed |
| `SetRewardInternal(type, value)` | Set-if-greater core for rewards: sets `count` to `value` when higher; if unclaimed and the new `count` reaches the current progress tier's `conditions[progress].condition`, stamps `date` = today and sets `isNew`. No save. Returns `true` if changed |
| `UpdateRewardInternal(type, delta)` | Adds `delta` to the reward's current `count` then routes through `SetRewardInternal`; no-op when `delta == 0` or the entry is missing; no save. Returns `true` if changed |
| `GetAboveCommonInventoryCount()` | Counts owned items above `"common"` rarity across Fish + FishTank + Landscape (a missing manager counts as 0) and syncs `MasterCollector` to it via `UpdatePersonalBestInternal`; returns `true` if changed |
| `CheckSuperLegendCollection()` | Sets `UltimateCurator` to `1` (via `SetRewardInternal`) when all three inventories hold a `"super_legend"` item; returns `true` if changed |
| `CheckZenHarmony()` | Sets `ZenHarmony` to `1` (via `SetRewardInternal`, a one-way unlock latch) once all 8 per-mode mastery rewards (`FocusChampion`, `RelaxGuru`, `CalmTitan`, `WalkGuru`, `SleepAngel`, `AutoplayTitan`, `ManualEngineer`, `SportChampion`) have each reached their highest condition (`IsRewardMaxed`); returns `true` if changed. Called after every `UpdateReward` and in the boot sync |
| `IsRewardMaxed(type)` / `GetMaxCondition(type)` | `IsRewardMaxed` returns `true` once a reward's `count` reaches its highest configured `conditions[].condition` (from `GetMaxCondition`, which returns the largest threshold, or 0 if none) |
| `BackfillMissingPersonalBests()` / `BackfillMissingRewards()` | On a non-empty loaded save, append a default entry for any current `PersonalBestTypes[]`/`RewardTypes[]` type absent from the save; save once if anything was added |
| `Signature(pb)` / `Signature(rw)` | `SyncSignatureUtil.Compute(entry)` — a stable MD5-of-JSON hash of the stored entry, used only to detect change for delta sync |
| `LoadSyncBaseline()` / `SaveSyncBaseline()` / `RebuildSyncBaseline()` | Load/persist the `type → signature` baselines (stored in `AchievementSaveData.personalBestSignatures` / `rewardSignatures`); `RebuildSyncBaseline` resets them to match the current in-memory data (after a server restore) |
| `PushDeltaAsync()` | Single-flight gate around `PushDeltaOnceAsync`: while a push is in flight a concurrent call only sets `_pushQueued` and returns; the in-flight push re-runs once after committing its baseline. Never two `push_achievement` requests at the same time |
| `PushDeltaOnceAsync()` | One delta round-trip: builds `ServerAchievementData` from only the entries whose signature differs from the baseline; returns without a network call when nothing changed; on success commits the sent signatures to the baseline (a failed push is retried as the same delta on the next `Save`) |
| `ReconcileRewardConditionsInternal()` / `ReconcileRewardCondition(rw)` | The non-saving core of the reward condition reconcile: loops every reward and clamps its progression to match its `count` under the current thresholds; returns `true` if any entry changed. No save/push (callers decide). See [Reward condition reconcile](#reward-condition-reconcile-config-threshold-increase) |

### Delta sync

Every `Save()` fires `PushToServer()` (debounced — see below). Rather than re-uploading **both entire collections** each time,
the push sends only entries that are new or changed since the last successful push — following the
[`delta_sync_client.md`](../_Project/Plan/delta_sync_client.md) pattern (as used by the inventory
managers), adapted for achievements:

- **Baseline:** two `Dictionary<AchievementType, string>` maps (`_syncedPbSignatures`,
  `_syncedRewardSignatures`) of `type → signature` as of the last successful push, persisted inside
  `AchievementSaveData`.
- **Diff:** at push time, each entry's `Signature()` is compared to its baseline; only differing (or
  never-sent) entries go into the payload. If nothing differs, **no network call** is made.
- **No tombstones:** achievement types are a fixed, ever-growing enum set that is never deleted, so —
  unlike the inventory managers — the delta has no `isDeleted` entries.
- **Commit on success only:** the baseline is advanced only when the push succeeds, so a failed push
  is retried (same delta) on the next `Save`.
- **Debounced (2 s) + single-flight:** `PushToServer()` doesn't push immediately — it cancels the
  pending push and restarts a 2-second window (`PushDebounceMs`, same pattern as `BalancesManager`),
  so a burst of mutations collapses into **one** request. On top of that, `PushDeltaAsync` allows only
  one request in flight at a time; a push requested during one is coalesced into a single re-run
  afterwards. Both are required because the baseline is committed only *after* the HTTP response:
  without them, every overlapping push diffs against the same stale baseline and re-sends the identical
  payload. This is what caused the duplicate `push_achievement` storm on first guest launch — the seed
  (full 51-entry delta), the spirit-level records, each first-gift inventory grant and the boot sync all
  pushed separately, and all of them unblocked simultaneously when the shared lazy `Register()` finished.
- **Boot flush:** `InitAsync()` calls `PushToServer()` (not only when the boot sync changed something)
  so a delta left unsynced by a failed push — or by the app being closed inside the debounce window —
  is retried on the next launch. Costs nothing when the baseline is already current. **Suppressed**
  when the local save was seeded from empty this session — see *Boot push gating* below.
- **Cancelled on logout:** `ResetState()` cancels any push still waiting in the debounce window so it
  can't fire against the next user's session.
- **Server contract:** the endpoint must **upsert each entry by its `Type` key** (partial arrays are a
  delta, not a full replace). Do not re-enable the `TEMP`-disabled push until the `push_achievement`
  handler does upsert-by-type — otherwise a partial push would wipe the untouched types.
- **Pull is symmetric:** `ApplyServerData` (from `PullFromServerAsync` / `ServerBackup` login restore)
  **merges by type** — it upserts each returned entry into the local lists in place rather than
  clear+replace, so a partial/delta pull updates only the types it carries and leaves the rest intact.
  It then re-baselines the merged state so the just-pulled data isn't echoed back on the next push.

### Reward condition reconcile (config threshold increase)

When a new build **raises** a reward's `conditions[].condition` thresholds (e.g. a tier that used to
unlock at `1/5/10` now needs `10/50/100`), a user whose stored `count` sat above the OLD thresholds
would be stranded in an inconsistent state: still "unlocked / claimed / dated" for a tier their
`count` no longer reaches. `ReconcileRewardConditions()` fixes this by re-deriving each reward's
progression from its `count` against the **current** config.

**Per-reward rule** (`ReconcileRewardCondition`):
- `reachedTiers` = how many ascending tiers the stored `count` now reaches.
- `claimedTiers` = tiers already claimed (`progress`, bumped to full length when `isClaimed`).
- Clamp claimed tiers **down** to `reachedTiers` — **never up** (claiming grants items, so we never
  auto-claim). Convert back to `progress` / `isClaimed`.
- If `count` no longer reaches even the first tier → **re-lock**: clear `date` and `isNew` (the cell
  then hides the mascot and shows the locked frame). `count` itself is **never changed** — the user
  keeps their raw progress toward the (now-higher) tier.
- A reward whose conditions were unchanged or made **easier** is left exactly as-is.

**No accidental re-grant:** by construction the clamped current tier always has `count < its
threshold`, so no reward is left immediately claimable after a reconcile — the user must re-earn the
new, higher threshold before the claim button reappears.

**Worked examples** — conditions `1/5/10` → `10/50/100`:

| Before (old cfg) | `count` | After reconcile (new cfg) |
|---|---|---|
| unlocked, tier 0 claimed (`progress 1`) | `3` | **re-locked** — `progress 0`, `isClaimed false`, `date`/`isNew` cleared, mascot hidden |
| unlocked, tiers 0–1 claimed (`progress 2`) | `10` | unlocked, `progress 1` (tier 0 kept, working toward `50`); not claimable (`10 < 50`) |
| fully claimed (`isClaimed`) | `60` | `progress 2`, `isClaimed false` (tiers 0–1 kept), working toward `100`; not claimable |
| fully claimed (`isClaimed`) | `150` | unchanged — `count` still reaches every tier |

**When it runs** (idempotent; pushes only when it actually changed something):
- **Boot:** the non-saving core `ReconcileRewardConditionsInternal()` is folded into `InitAsync`'s
  dirty check, sharing the single `Save()` + boot `PushToServer()`. Runs for **every** user on the
  first launch of the new build (boot always calls `InitAsync`); the reconcile needs only the local
  `count` + new config, not fresh server data.
- **After every server pull:** `PullFromServerAsync` calls `ReconcileRewardConditions()` right after
  `ApplyServerData`, so an account whose data was last written by an OLD build (restored on a fresh
  device, or switched into on this one) is clawed back the same way. The change is pushed as a delta
  against the baseline `ApplyServerData` just rebuilt.

No version flag is needed: the reconcile only ever *reduces* progression to a consistent state, so
once a user is consistent every later run is a no-op (and makes no network call).

### Boot push gating (protects server data from a lost local save)

Normal boot **never pulls** achievement data — it only pushes. So if a device's `achievement.sav`
is lost/corrupted (or its entries are dropped by `RemoveUnknown*` after an enum change), `Load()`
re-seeds the missing list(s) to **defaults (all 0)**, and the unguarded boot push would then send
those defaults and **overwrite a populated server record** — the reported data-loss (personal bests
intact, rewards wiped to 0 except the few re-derivable from live sources).

To prevent that, `Load()` sets a session flag **`_pushSuppressedUntilReconcile`** whenever it seeds
either list from an empty save. While set, **every** push is short-circuited at `PushDeltaAsync`
(covers the boot flush, `RefreshDerivedRewards`, and any incidental gameplay push) — a defaulted set
never reaches the server against its empty baseline (which would otherwise send *all* entries). The
flag is cleared only by a path that has established the authoritative set first:

| Path | When | Why it's safe to push after |
|---|---|---|
| `ApplyServerData(data)` | account login restore **or the boot self-heal pull**, `data != null` | server data merged into the local lists + re-baselined |
| `EnsureSeededAndPush()` | after a successful pull (login restore **or boot self-heal**) | authoritative establish step; also covers a brand-new account whose server returned `null` (which makes `ApplyServerData` early-return) |
| `SeedDefaults()` | guest (re)establish (`SeedDefaultsAndPush`) | a guest genuinely has no server record; this seed *is* the authoritative set |
| `ResetState()` | logout | clean slate — the next login re-establishes eligibility via one of the above |

A **failed** pull leaves the flag set, so pushes stay suppressed until a later successful reconcile —
never pushing defaults over server data.

**Boot self-heal pull (closes the returning-user gap).** The flag is session-scoped, and an
already-signed-in account does **not** re-run a login restore on a normal launch (that only happens
right after a fresh Google/Apple sign-in — `GoogleLoginService`/`AppleLoginService` →
`ServerBackup.LoadFromServerAsync`). So without more, a device that lost its save is protected for the
*seeded* session but could still push defaults over the server on the **next** launch (the save now
holds the defaulted data, so `Load()` no longer seeds). To close that,
`AchievementManager.ReconcileFromServerIfSeededEmptyAsync()` is called from
`LoadingSceneManager.LoadTabBarAndNavigateAsync()` (login-confirmed): it **no-ops unless the flag is
set**, and when it is set it runs the same pull+reconcile as the login restore
(`PullFromServerAsync` → `ApplyServerData` clears the flag, then `EnsureSeededAndPush`). Because every
*other* seed-from-empty path (fresh guest, account login restore) has already cleared the flag by the
time this runs, a flag still set here means precisely *"returning signed-in user, lost local data, no
re-login this launch"* — the reported case. This is the **only** boot-time achievement pull; every
other normal launch still pushes-only. A failed self-heal pull keeps the flag set and retries next
launch, so the server is never overwritten with defaults.

### Server sync DTOs

```csharp
ServerAchievementEntry  { string Type, int Count, int MaxCount, string Date, bool IsNew, int Progress, bool IsClaimed }
ServerAchievementData   { List<ServerAchievementEntry> PersonalBests, Rewards }
```

Push and pull use the same per-entry fields (only the entry set differs — push sends the changed
subset, pull returns the full set), and every field written by `PushToServer()` is read back by
`ApplyServerData()`:
- **Personal bests** send/restore `Type`, `Count`, `MaxCount`, `Date`, `IsNew`.
- **Rewards** send/restore `Type`, `Count`, `Date`, `IsNew`, `Progress`, `IsClaimed`.

> The two leaderboard rank records (`HighestRankRecord`, `SeasonRankRecord`) are **device-only** and
> excluded from both push and pull — see [Leaderboard rank records](#leaderboard-rank-records).

`ServerBackup.LoadAchievementAsync()` calls `PullFromServerAsync()` during user login restore, then — only if the pull succeeded — calls `EnsureSeededAndPush(forceFullPush: !hadData)`. A brand-new account (empty server record) gets its full seeded set stored; an existing account only pushes newly-backfilled types (or makes no call when nothing was missing).

### FoundingFlow one-time check

Separate from the pre-registration path (`docs/pre_registration_reward.md`), a signed-in account
can be granted the `FoundingFlow` reward at startup via a dedicated server check. This exists
because normal boot **doesn't pull** achievement data (it only pushes — the sole exception is the
seed-from-empty self-heal in *Boot push gating* above) — so an account the server later marks as a
founding user would otherwise never learn about it on a device that has already completed its login
restore.

**Flow** — `LoadingSceneManager.LoadTabBarAndNavigateAsync()` (login confirmed, i.e. after the first
online session) fire-and-forget calls `AchievementManager.CheckFoundingFlowAsync()` unconditionally;
the account-linked branching happens inside the method:

```
CheckFoundingFlowAsync()
   │  PlayerPrefs "checkFoundingFlow" == 1 ? ──yes──▶ return (already resolved)
   │  GetRewardCount(FoundingFlow) != 0     ? ──yes──▶ return (already granted, e.g. pre-reg path)
   ▼
   │  linked account (Google/Apple) ?
   ├─ no (guest)  → latch flag, return (can't qualify)
   ▼ yes
   │  ServerApiCall.Instance == null ? ──yes──▶ return (flag unlatched; a later launch retries)
   ▼
Pull<bool>("user_checkFoundingFlow")
   ├─ call failed                     → return (flag unlatched; a later launch retries)
   ├─ data == true (founder confirmed)→ SetReward(FoundingFlow, 1)  (grants + pushes), then latch ▼
   └─ data == false (not a founder)   ────────────────────────────────────────────────────────┐
                                                                                               ▼
                                        PlayerPrefs "checkFoundingFlow" = 1; PlayerPrefs.Save()
```

- The `checkFoundingFlow` flag lives in **PlayerPrefs** (not `SaveManager`), default `false`. It's
  latched to `1` for a **guest** (not linked — can't qualify) and on **any successful server
  response** (`true` or `false`) for a linked account — so the check runs **exactly once**, after the
  first online session, and never repeats. Only a failed server call for a linked account leaves it
  unlatched so a later launch retries. The `GetRewardCount(FoundingFlow) != 0` guard also
  short-circuits it when the reward was already granted another way (e.g. the pre-registration path).
- Because a guest latches the flag on first run, a user who plays as a guest first and links a
  Google/Apple account **later** won't be re-checked by this path — matching the "run once after the
  first time online" intent. (An eligible account still gets FoundingFlow through the
  pre-registration path or a fresh install's first online session while linked.)
- `SetReward(FoundingFlow, 1)` handles the local save **and** the server push (it's a set-if-greater
  one-time flag), so no extra push is needed here.

---

## Leaderboard rank records

Two personal bests track the user's best **leaderboard** standing instead of a stat that counts up.
Both are fed by `LeaderboardManager` every time it loads data (in `ApplySeasonData` /
`ApplyLifetimeData` — i.e. on tab-open and on each 2-minute auto-refresh), and both are **rank records
where a smaller number is better** — the inverse of every other personal best — so they go through
dedicated set-if-*better* methods rather than the generic set-if-greater `SetPersonalBestInternal`.

| Type | Fed from | "Better" means | Update method |
|---|---|---|---|
| `HighestRankRecord` | lifetime board — `_myDataLifetime.rank` | smaller rank number | `UpdateHighestOverallRank(int rank)` |
| `SeasonRankRecord` | season board — `_myDataSeason.league` + `.rank` | **higher tier first** (Bronze < Silver < … < Mega), then smaller rank within the tier | `UpdateHighestSeasonRank(int league, int rank)` |

- **Device-only — never synced.** Both types are in `LocalOnlyPersonalBestTypes`, so
  `PushDeltaOnceAsync` skips them on push and `ApplyServerData` skips them on pull. Their update methods
  call `Save()` (local persistence, so the best-ever survives an app restart) but **not**
  `PushToServer()`. They're re-derived from the leaderboard's own (server-sourced) data on every fetch,
  so there's nothing to gain from routing them through the achievement sync — and on a fresh
  install / account restore they simply start empty and rebuild from the first leaderboard load.
- Both store the rank number in `count` **and** `maxCount` (so the record surfaces via the usual
  `maxCount > 0` filter and the UI shows the rank number), stamp `date`/`isNew` on an improvement, and
  only ever move to a **strictly better** standing — a worse rank on a later load is ignored. A rank
  of `<= 0` (unranked / not loaded yet) is a no-op.
- `SeasonRankRecord` also stores the tier in `PersonalBestData.league` (persisted locally) so the
  tier-then-number comparison survives across seasons on-device (a fresh season starting at Bronze
  never overwrites a stored higher tier).
- **Frame:** `SeasonRankRecord` is the one personal best whose frame sprite does **not** come from
  `AchievementFrameConfig`. Both the cell (`AchievementItemCell`) and the info panel (`AchievementInfo`)
  override it with `LeaderboardConfig.GetAchievementIcon((League)data.league)` — the league-tier
  achievement icon matching the tier the record was set at. Both components hold a serialized
  `leaderboardConfig` reference for this; the override is skipped (leaving the `AchievementFrameConfig`
  sprite) if that reference or the icon is unset.

---

## New-day rollover

Personal bests keep two numbers: a per-day `count` that is zeroed at the new day and increments as its condition fires, and an all-time best `maxCount` that only ever climbs. This matches `DailyManager`'s existing daily cadence (star core / steps).

- `AchievementManager.ResetDailyCount()` zeroes the `count` of the three per-day records only — `MeditationRecordDay`, `StarCoreRecordDay`, `PlaytimeRecordDay` — leaving `maxCount`, `date`, and `isNew` untouched, then saves + pushes (only if something changed).
- **Left untouched**: everything else. The singleton-backed records (`StreakRecord`, `ZenRecord`, `StarCoreRecord`, `PlaytimeRecord`, `MasterCollector`) are re-derived from their sources at boot / `SyncPersonalBests()`, not at rollover; the cumulative all-time records (`MeditationRecord`, `QualitySession`, `FusionRecord`) only ever grow via `UpdatePersonalBest` at their condition event.
- It is invoked from `DailyManager.ResetData()` — the single hook that already fires:
  - at real UTC midnight (`ScheduleMidnightResetAsync`),
  - when the app launches into a new day (`DailyManager.Load()` sees a date mismatch),
  - via the **Simulate New Day** cheat (`DailyManager.SimulateNewDay`).
- Init order guarantees `AchievementManager` exists before `DailyManager` (`LoadingSceneManager` creates it first), so the null-conditional call in `ResetData()` always resolves at startup.

**Cheats** (`CheatManagerApp`, "Achievement" category):

| Cheat | Method | Effect |
|---|---|---|
| Reset Personal Bests (All-Time) | `CheatResetPersonalBests()` | Clears + re-seeds all entries — both `count` and `maxCount` → 0 |
| Reset Personal Bests (Today) | `ResetDailyCount()` | Zeroes only the three per-day records' `count`; keeps the all-time best. Mirrors the new-day rollover |
| Unlock All Personal Bests | `CheatUnlockPersonalBests(1)` | Bumps every `PersonalBestTypes` entry **still at `count == 0`** up to 1 (refreshing `maxCount`) so it surfaces in the UI; entries already `> 0` are left as-is. Seeds any missing type |
| Reset Rewards | `CheatResetRewards()` | Clears + re-seeds all reward entries (`count` → 0, `progress`/`isClaimed`/`isNew` reset) |
| Next Award Tier | `CheatAdvanceRewards()` | Raises every reward's `count` to its **current** progress tier's `conditions[progress].condition` (via `SetRewardInternal`), so each reads as freshly reached/claimable; claiming then bumps `progress`, so re-running walks rewards up their tiers. Rewards already at/above their current tier, or with no conditions, are skipped |
| Max Awards | `CheatMaxRewards()` | Sets every reward's `count` to its largest `conditions[].condition` and advances `progress` to the final tier, so all rewards read as unlocked and maxed. Rewards whose config has no conditions are skipped |
| Set Meditate Start Time (HH:mm) | text input → `MeditationManager.Instance.meditateStartTime` | Parses an `HH:mm` string (00:00–23:59) and stamps `meditateStartTime` with **today's date** at that local time, so the next ≥5-min session end evaluates the time-of-day reward windows (`DawnGuardian`/`MoonDreamer`/`EarlyBird`/`NightOwl`) against it. Note each reward also requires the session to **end in its mode** (Focus / Sleep / Move / Sleep respectively), so set the matching mode too. Invalid input shows an error dialog and no-ops |
| Achievement info On/Off | toggle, persisted to `CheatSaveData.cheatAchievement` | Toggles the in-popup dev cheat panel (see [In-popup cheat panel](#in-popup-cheat-panel-achievementinfo)). Default off. On toggle, emits `EventKey.CheatAchievement` so any open `AchievementInfo` shows/hides its `cheatPanel` live |

### In-popup cheat panel (`AchievementInfo`)

`AchievementInfo` hosts a dev-only `cheatPanel` (authored inactive) that operates on **whichever
achievement the popup is currently showing** (`_rewardData` OR `_personalBestData`):

- **Visibility** — driven by `CheatSaveData.cheatAchievement`. `OnEnable` applies the saved value on
  every open; the `EventKey.CheatAchievement` subscription is kept for the popup's whole lifetime
  (`Awake` → `OnDestroy`, **not** `OnEnable`/`OnDisable`) so toggling the "Achievement info On/Off"
  cheat updates it live. It has to be lifetime-scoped: the cheat overlay opening over this popup can
  flip its enabled state, and an `OnEnable`/`OnDisable` subscription would unsubscribe mid-toggle and
  miss the "Off", leaving `cheatPanel` stuck visible.
- `RefreshCheat()` (called from `OnEnable` and after every action) sets `localizationTxt` to the active
  language code (`LocalizationService.CurrentLanguage`) and `currentCountTxt` to the live raw `count`
  (`AchievementManager.CheatGetCount(type)`).
- **Language ◀ / ▶** (`localizationLeftBtn` / `localizationRightBtn`) — cycle through
  `LocalizationService.GetAvailableLanguages()` (wraps), `SetLanguage(...)`, then repopulate the popup.
- **+1 / +5 / +10 / +50** and **Reset** — call `AchievementManager.CheatSetCountExact(type, value)`
  (add-to-current, or 0 for reset) then repopulate. **Raising** routes through the real internal
  cores (`SetPersonalBestInternal` / `SetRewardInternal` + `CheckZenHarmony`), so crossing a
  threshold behaves exactly like a real award: a personal best refreshes `maxCount`/`date`/`isNew`
  once `count >= maxCount`, and a reward sets `date`/`isNew` once `count >= conditions[progress].condition`.
  **Lowering** (Reset → 0) just drops the running `count`, keeping the all-time record untouched —
  this is the one thing the real set-if-greater path can't do.

---

## AchievementConfig lookup

```csharp
// Get display data for a personal best
PersonalBestEntry entry = config.GetPersonalBest(AchievementType.LongestStreak);
// entry.dataEntry: PersonalBestDataEntry (name, desc, frameType — no rewards)

// Get display data for a reward
RewardEntry entry = config.GetReward(AchievementType.Med_01);
// entry.dataEntry: RewardDataEntry (mascot, mascotInfo, name, lockedFrame, lockedFrameInfo, conditions, completeText)

// Resolve the locked frame (with shared fallback)
Sprite locked     = config.GetLockedFrame(entry.dataEntry);      // cell frame
Sprite lockedInfo = config.GetLockedFrameInfo(entry.dataEntry);  // info-panel frame
```

`GetReward` / `GetPersonalBest` build their dictionaries lazily on first call (`EnsureDictionaries()`).

---

## AchievementScene

### Navigation

1. The only entry point is ProfileScene's achievements button (`ButtonHandler` with `actionId = NavigateToAchievementScene`), which calls `GameNavigationService.GoToAchievementScene()`. That pushes the profile being left on the community back stack, then `LoadScene("AchievementScene")`.
2. **Whose achievements** comes from `GameNavigationService.AchievementSceneViewed`, which `PopupProfile` keeps in step with the profile on screen: `null` = own (live `AchievementManager`, fully interactive), a `ViewedAchievements` = someone else's (read-only, see [Viewing another user's achievements](#viewing-another-users-achievements-read-only)).
3. `ScenePrefabNavigator` activates `Resources/Prefabs/AchievementScene.prefab` and hides the TabBar (`hideTabBar = true`).
4. `AchievementSceneManager.backButton` is forced to `NavigateBackInStack` on every enable, so Back returns to the exact profile (own or someone else's) the scene was opened from. AchievementScene is part of the community back stack (see `docs/community.md`).

### AchievementSceneManager

Root component on `AchievementScene.prefab`. On `OnEnable()` hides `AchievementInfo`, reads `_viewed = GameNavigationService.AchievementSceneViewed` (`IsReadOnly = _viewed != null`), forces `backButton` to `NavigateBackInStack`, then calls `RefreshAchievement()` which delegates to two methods. When `IsReadOnly`, both read from `_viewed` instead of `AchievementManager` and pass `isReadOnly: true` to every cell / wrapper / `info.SetData`:

**`RefreshPersonalBests()`**
1. Fetches `GetPersonalBestData()` from `AchievementManager`, sorts descending by `maxCount` (the all-time record).
2. Paginates into pages of `personalItems.Length` cells; left/right buttons step through pages.
3. Each `AchievementItemCell` is filled via `SetData(PersonalBestData, PersonalBestDataEntry, OpenInfo)`.

**`RefreshRewards()`**
1. Destroys all existing children of the `rewards` `Transform`.
2. Fetches `GetRewardData()` from `AchievementManager`.
3. Reads capacity per wrapper from `rewardItems.GetDataCount()`.
4. Loops through rewards in chunks: instantiates one `AchievementItemWrapper` prefab per chunk under `rewards`, calls `wrapper.SetData(chunk)` with `OpenRewardInfo` as the callback.

`OpenInfo` / `OpenRewardInfo` — call the matching `info.SetData(...)` overload and show the `AchievementInfo` panel.

Serialized fields: `leftBtn`, `rightBtn`, `info` (`AchievementInfo`), `config` (`AchievementConfig`), `personalItems` (`AchievementItemCell[]`), `rewards` (`Transform` container), `rewardItems` (`AchievementItemWrapper` prefab).

### AchievementInfo

Detail panel shown when a cell's info button is tapped. `backBtn` is wired in `Awake` to hide the panel (`gameObject.SetActive(false)`).

Has two `SetData` overloads. Shared serialized fields: `frame`, `mascot`, `countTxt`, `dateTxt`, `descTxt`, `claimBtn`, `backBtn`, `dateBg`, plus `config` (`AchievementConfig`, for locked-frame fallback) and `frameConfig` (`AchievementFrameConfig`, provides the count-text `lockedMat`/`lockedColor` and per-frame `frameMat`/`frameColor`). The **unlock progress bar** adds four more: `unlockSlider` (`Slider`), `curProgressTxt`, `maxProgressTxt`, and `fullArea` (`GameObject`). The reward overload (`RefreshInfo`) mirrors `AchievementItemCell`'s reward styling.

| Field | Personal best | Reward (`RefreshInfo`) |
|---|---|---|
| `countTxt` text | `data.maxCount` (all-time record), active when `maxCount > 0` | **condition milestone** — `firstCondition` while `count < firstCondition`, else the largest condition value already reached, **capped at the current tier's threshold** (`conditionEntry.condition`) so a count that has run far past the active tier still shows only that tier; active only for **multi-condition** rewards (`conditions.Length > 1`), hidden for single-condition ones |
| `countTxt` material/color | `maxCount < 1` → `frameConfig.lockedMat`/`lockedColor`; else `frameEntry.dataEntry.frameMat`/`frameColor` (frame entry from `dataEntry.frameType`) | `locked` → `frameConfig.lockedMat`/`lockedColor`; else (if the frame entry resolves) `frameEntry.dataEntry.frameMat`/`frameColor` (with `alpha = 1`), where `locked = count < firstCondition`. When unlocked but no frame entry resolves, the material/color are left unchanged |
| `frame` | `frameConfig.GetFrame(dataEntry.frameType).dataEntry.frameImg`, always shown | **locked only** — `config.GetLockedFrameInfo(dataEntry)`, shown only while locked |
| `mascot` | hidden | `dataEntry.mascotInfo`; **hidden while locked**, shown once the first condition is reached |
| `dateBg` | active when `data.maxCount > 0` | own profile: active **only after the first claim** — `everClaimed && firstCondition != null` (before the first claim the unlock bar occupies its place). Read-only (another user): active when the server sent a date **and** the achievement is unlocked — `hasDate && !locked` (see [read-only](#viewing-another-users-achievements-read-only)) |
| `descTxt` | `dataEntry.desc` with `[x]` → `data.maxCount` | `completeText` when the final tier is claimed, else `conditionEntry.desc` |
| `claimBtn` | hidden | visible when `conditionEntry != null && count >= conditionEntry.condition && !data.isClaimed` |
| `unlockSlider` | **hidden** | shown **only before the first claim** — see [Unlock progress bar](#unlock-progress-bar-reward-only) |
| `fullArea` | **hidden** | active only while the slider is shown **and** the tier is reached (slider full) |

`conditionEntry = dataEntry.conditions[data.progress]` (bounds-checked; `null` if out of range). The reward `SetData` only stores `_rewardData`/`_rewardDataEntry` and calls `RefreshInfo()`; the granted items are shown at claim time via `PopupBuySummary`.

#### Unlock progress bar (reward only)

The `unlockSlider` is the **first-unlock** indicator: it tracks the reward's `count` toward the first tier's threshold and is **retired for good once any tier has been claimed**, with the date row taking its place from then on. It's driven entirely in `RefreshInfo` (personal bests always hide it and `fullArea`):

- **`everClaimed = data.progress > 0 || data.isClaimed`** — `true` once at least one tier has been claimed. Covers both multi-tier rewards (each claim advances `progress`) and single-tier rewards (final claim sets `isClaimed`).
- **`showSlider = !everClaimed && conditionEntry != null`** — the slider (and its `curProgressTxt`/`maxProgressTxt`) is visible only before the first claim. Because `progress` is still `0` in that window, `conditionEntry == firstCondition`, so the bar always measures against the first tier.
- While shown: `curProgressTxt = min(count, conditionEntry.condition)`, `maxProgressTxt = conditionEntry.condition`, and `unlockSlider.value = clamp01(count / conditionEntry.condition)`.
- `fullArea` is active when `showSlider && reached` (`reached = count >= conditionEntry.condition`) — i.e. the tier is reached but not yet claimed, so the slider is full and the claim button is up.

State summary:

| State | `unlockSlider` | `fullArea` | `dateBg` |
|---|---|---|---|
| Before first claim, working toward tier 1 | shown (partial `count / tier1`) | off | hidden |
| Before first claim, tier 1 reached (claim pending) | shown (full) | **on** | hidden |
| After first claim (`progress > 0`, or single-tier `isClaimed`) | **hidden** | hidden | **shown** |

**Reward string format:** `quantity-type-rarity` per reward, comma-separated. Example: `1-Fish-Common,2-Landscape-Common`. `parts[2]` is a `Rarity` enum name; `GrantRewards` converts it to the snake_case key via `RarityHelper.ToSnakeCase`.

**Claim flow (`claimBtn` → `HandleClaim`):**
1. `VibrationHelper.Vibrate()`, `AchievementManager.ClearIsNew(type)`
2. Read `conditionEntry = conditions[data.progress]` (current tier, before advancing)
3. `granted = GrantRewards(conditionEntry?.rewards)` (wrapped in try/catch → `AutoBugReporter.ReportError`). `GrantRewards` both **creates** each item and returns them as a `List<ShopItemResult>` (mirroring `ShopManager.CreateItems`):
   - `FishTank` (checked before `Fish`) → `FishTankManager.CreateFishTankWithRarity` → `ShopItemResult` per `FishTankData` (`firstStat=starCoreCapacity`, `secondStat=cfg.decorSlot`)
   - `Fish` → `FishManager.CreateFishWithRarity` → `ShopItemResult` per `FishData` (`firstStat=cfg.bonusRate`, `secondStat=weight`, `fishSize`, `containId=fishTankId`)
   - `Landscape` → `LandscapeManager.CreateLandscapeWithRarity` → `ShopItemResult` per `LandscapeData` (`firstStat=cfg.bonusRate`, `secondStat=weight`, `creatureName`)
   - `Diamond` → `BalancesManager.Instance.Token += quantity`, and also added to the returned list as a `Diamond` `ShopItemResult` card
   - **Ordering:** before returning, if the reward contains any `Diamond` and any non-diamond item, the list is stably reordered so **diamonds come first** (remaining item cards keep their relative order)
4. `ShowRewardSummary(granted)` — if non-empty, `PopupManager.GetOrLoad(PopupManager.BuySummary)` → `PopupBuySummary.Show("ACHIEVEMENT REWARD", items, onClose)` where `onClose` hides the popup
5. Advance tier (`nextProgress = data.progress + 1`):
   - If `nextProgress < conditions.Length`: `data.progress = nextProgress`, `data.isClaimed = false`
   - If at last condition: `data.isClaimed = true`, progress unchanged
6. `AchievementManager.Instance.SaveRewards()` — persists `progress` and `isClaimed` to `PlayerPrefs`, then `RefreshInfo()`

---

## ProfileScene — personal bests and rewards

`PopupProfile.RefreshOwnAchievements()` (own profile, from `Refresh()` and `EventKey.RefreshAchievement`) / `RefreshUserAchievements()` (someone else's, once `friend_profile` answers). The whole section is `archivementWrapperObject`, hidden while another user's profile is loading.

**Rewards** (`rewardItems[]`, a fixed set of cells in the prefab — nothing is instantiated):
1. Own profile: `AchievementManager.GetRewardData()`. Someone else's: `ViewedAchievements.OrderRewardsForDisplay(viewed.Rewards, …)` (unlocked first, then `count` descending).
2. `FillRewardCells` fills the cells in order via `SetData(RewardData, RewardDataEntry, OpenRewardInfo, isReadOnly)`, skipping types missing from `AchievementConfig`.
3. Hides remaining cells.

`OpenRewardInfo` calls `info.SetData(data, dataEntry, isReadOnly: !IsOwnProfile)` and shows the `AchievementInfo` panel.

Personal bests are not shown on ProfileScene (only in AchievementScene).

---

## Viewing another user's achievements (read-only)

`friend_profile` returns an `achievement` block with the same shape as `user_achievement`
(`UserProfileResult.Achievement`, a `ServerAchievementData`), but only with public fields:

| | Sent | Defaulted by the client |
|---|---|---|
| Personal best | `type`, `maxCount`, `date` | `count = 0`, `isNew = false`, `league = 0` |
| Reward | `type`, `count`, `progress`, `date` | `isNew = false`, `isClaimed = false` |

`Shared/ViewedAchievements.FromServer` maps it into **fresh** `PersonalBestData` / `RewardData`
objects — never written into `AchievementManager`. Unknown type strings and repeated types (first
wins) are dropped; negative `count` / `progress` / `maxCount` are clamped to 0.
A reward's `progress` is **re-derived from `count`** (`ViewedAchievements.ProgressFromCount`: the
highest tier whose threshold `count` has reached) when `PopupProfile` passes its `AchievementConfig`
to `FromServer`. The cells / info popup cap the shown milestone at `conditions[progress]` (own profile:
unclaimed tiers stay hidden), so using the owner's claimed `progress` would show an unclaimed user at
the first tier (e.g. always `1`). The shown values are a snapshot of the `friend_profile` fetch, not live. Only the entries the
server returned are shown. When the block is missing or both lists are empty the user is rendered
as a fresh account: every `AchievementManager.DefaultPersonalBestTypes` / `DefaultRewardTypes`
entry at zero (all locked). Tests: `Editor/Tests/ViewedAchievementsTests.cs`.

**Read-only mode** (`isReadOnly` optional parameter, default `false` so own-data call sites are unchanged):
- `AchievementItemCell.SetData(..., isReadOnly)`: no "new" badge, never sets `data.isNew`, and the
  info tap skips `AchievementManager.ClearIsNew` (it would clear the *current* user's flag). The tap
  still opens the info popup.
- `AchievementInfo.SetData(..., isReadOnly)`: `claimBtn` hidden (and `HandleClaim` is a no-op), dev
  cheat panel hidden (its buttons edit the current user's counts). Set on every `SetData`, so the
  next own-data open resets it. The unlock progress bar is always hidden (like the claim button), so
  `dateBg` is driven purely by the server-sent date — but gated on the achievement being **unlocked**
  (`hasDate && !locked`, where `locked = count < firstCondition`), so a date on a still-locked reward
  never surfaces a date background.
- `AchievementItemWrapper.SetData(list, isReadOnly)` passes it through.

Known gap: `SeasonRankRecord` has no `league` in the response, so another user's record shows the
Bronze icon (pending backend).

---

## AchievementItemCell

Has two `SetData` overloads — one for personal bests, one for rewards. Both store the callback as a parameterless `Action` closure and track `_cellType` for `ClearIsNew`. Serialized alongside the UI refs: `config` (`AchievementConfig`, for locked-frame fallback) and `frameConfig` (`AchievementFrameConfig`, provides the count-text `lockedMat`/`lockedColor` and per-frame `frameMat`/`frameColor`).

**Personal best** — `SetData(PersonalBestData, PersonalBestDataEntry, Action<…>)`:
- `frame` ← `frameConfig.GetFrame(dataEntry.frameType).dataEntry.frameImg`; `countTxt` / `countShadow` ← `data.maxCount` (the all-time record), `countTxt` active when `maxCount > 0`; info text ← `data.date`
- **Count material/color:** `maxCount < 1` → `frameConfig.lockedMat`/`lockedColor`; otherwise the frame entry's `frameMat`/`frameColor` (when it resolves)
- `frameShadow` — **always hidden** (personal-best cells never use the locked frame)
- `titleShadow` / `countShadow` — active when `data.maxCount < 1`
- `mascot` — hidden; `newBadge` — active when `data.isNew`

**Reward** — `SetData(RewardData, RewardDataEntry, Action<…>)`. Defines `showShadow` / `locked` = `firstCondition != null && data.count < firstCondition.condition` (i.e. the count hasn't reached the first milestone):
- `conditionEntry` = `dataEntry.conditions[data.progress]` (bounds-checked; `null` if out of range); `firstCondition` = `conditions[0]`
- **countTxt** displays a **condition milestone**, not the raw count: `firstCondition` while locked, otherwise the largest condition value `≤ data.count` (the loop doesn't assume `conditions` is sorted), then **clamped to the current tier's `conditionEntry.condition`** so a count beyond the active tier never shows a higher tier's value. `countShadow` uses the same value. Shown only for **multi-condition** rewards (`conditions.Length > 1`) — single-condition rewards hide it.
- **Material/color:** while `locked`, `countTxt` uses `frameConfig.lockedMat`/`lockedColor`; when unlocked and the frame entry resolves, it uses `frameEntry.dataEntry.frameMat`/`frameColor` (otherwise left unchanged). `countShadow` is active only while `locked`.
- **frame / frameShadow:** `frame` ← `frameConfig.GetFrame(conditionEntry.frameType).dataEntry.frameImg` (resolved via the single frame dictionary; only assigned when the entry and its sprite exist), but while `locked` both `frame` and `frameShadow` use the locked frame resolved via `AchievementManager.Instance.GetLockedFrame(dataEntry)` (→ `config.GetLockedFrame`, with fallback). `frameShadow` is active only while `locked`.
- **mascot** ← `dataEntry.mascot`; hidden while `locked`, shown once unlocked.
- **infoTxt** — hidden while `locked`; for multi-condition rewards its text is `LocalizationService.Format("count_of_condition", data.progress, conditions.Length)`. `titleTxt` ← `dataEntry.name`. All `infoTxt` writes are null-guarded.
- `newBadge` ← `data.isNew`

`infoBtn` listeners are wired in `OnEnable` / `OnDisable` to avoid stacking on reuse.

`HandleInfo()` — called when `infoBtn` is tapped:
1. Calls `AchievementManager.Instance.ClearIsNew(_cellType)` (no-op for reward types).
2. Hides `newBadge`.
3. Invokes the stored `Action` closure to open the detail panel.

---

## AchievementItemWrapper

Groups a fixed set of `AchievementItemCell` children (configured in the Inspector). Used as an instantiated prefab to fill the rewards section of `AchievementSceneManager`.

`OnEnable()` — hides all child cells.

**`SetData` overloads** — both iterate `items[]`, activate and populate cells up to `list.Count`, hide the rest:
- `SetData(List<(PersonalBestData, PersonalBestDataEntry, Action<...>)>)`
- `SetData(List<(RewardData, RewardDataEntry, Action<...>)>)`

`GetDataCount()` — returns `items.Length`; used by `AchievementSceneManager` to determine chunk size before instantiating each wrapper.

---

## Stat integrations

### Personal best types

The 11 personal-best types fall into three groups: **cumulative** all-time counters (only ever grow, never reset), **singleton-backed** records (re-derived from a source at boot / `SyncPersonalBests()`), and **per-day** counters (zeroed each new day by `ResetDailyCount()`). `maxCount` (the all-time best) is refreshed whenever `count` reaches it and is what the UI displays.

| Type | Group | Update site | Call | `count` means |
|---|---|---|---|---|
| `MeditationRecord` | cumulative | `RewardPopupController.SetMeditationTimes` when `>= 300s` | `UpdatePersonalBest(MeditationRecord)` (+1) | all-time # of ≥5-min meditations |
| `QualitySession` | cumulative | `RewardPopupController.SetMeditationTimes` when `>= 3600s` | `UpdatePersonalBest(QualitySession)` (+1) | all-time # of ≥60-min sessions |
| `FusionRecord` | cumulative | `FusionSceneManager` (per successful fusion) | `UpdatePersonalBest(FusionRecord)` (+1) | all-time # of fusions |
| `StreakRecord` | singleton | `StreakManager` + boot sync | `SetPersonalBest(StreakRecord, count)` | current meditation streak |
| `ZenRecord` | singleton | `SpiritLevelManager.Level` setter + boot sync | `SetPersonalBest(ZenRecord, level)` | current spirit level |
| `StarCoreRecord` | singleton | boot sync ← `(int)BalancesManager.StarCore` | via `UpdatePersonalBestsInternal` | current star-core balance |
| `PlaytimeRecord` | singleton | boot sync + `RewardPopupController.SetMeditationTimes` (per session) | `SetPersonalBest(PlaytimeRecord, Floor(totalPlaytime / 60))` (absolute) | total playtime, **hours** |
| `MasterCollector` | singleton | boot sync ← # above-common items across all 3 inventories | via `GetAboveCommonInventoryCount` | # owned items above `"common"` |
| `MeditationRecordDay` | per-day | (per-day feeder — wire at the `>= 300s` event) | `UpdatePersonalBest(MeditationRecordDay)` (+1) | # of ≥5-min meditations **today** |
| `StarCoreRecordDay` | per-day | (per-day feeder — wire at star-core collect) | `UpdatePersonalBest(StarCoreRecordDay, earned)` | star cores collected **today** |
| `PlaytimeRecordDay` | per-day | `RewardPopupController.SetMeditationTimes` (per session) | `SetPersonalBest(PlaytimeRecordDay, Floor(dailyPlaytime / 60))` (absolute, from the per-day float source) | **hours** meditated **today** |

In every case, `maxCount` (the all-time best) is refreshed inside `SetPersonalBestInternal` whenever `count` reaches it, and the UI displays `maxCount`.

> **Playtime is whole hours (`int`) but accumulates without rounding loss.** `count` is always `int`, so the playtime records store whole hours. The fractional part lives in the float sources `PlaytimeSaveData.totalPlaytime` / `dailyPlaytime` (both in minutes), and the records are set **absolutely** to `Floor(minutes / 60)` each session — never by adding floored per-session hour deltas (which would drop every sub-hour session). `dailyPlaytime` is reset to 0 at rollover in `DailyManager.ResetData` (alongside `ResetDailyCount`).

> **Note:** the per-mode types (`FocusChampion`, `RelaxGuru`, …) at the `modeType` switch in `SetMeditationTimes` are **reward** types, not personal bests, so `UpdatePersonalBest(modeType.Value)` is a no-op for them (unchanged pre-existing behavior).

---

### Reward types (`UpdateRewardCount`)

All reward type counts only ever increase (`newCount > entry.count` guard). Sets `isNew = true` and saves locally.

#### `FirstBreath` ← `RewardPopupController.SetMeditationTimes()`
- When `meditationTime >= 300s`: calls `UpdateRewardCount(FirstBreath, 1)`. Fires once and is a no-op thereafter.

#### Mode session counts ← `RewardPopupController.SetMeditationTimes()`
- When `meditationTime >= 300s`, maps `GameModeManager.Instance.UserIntent` to a reward type and increments by 1:

| `GameMode` | Reward type |
|---|---|
| `Focus` | `Focus` |
| `Relax` | `Relax` |
| `Calm` | `Calm` |
| `Move` | `Move` |
| `Sleep` | `Sleep` |
| `AutoPlay` | `Autoplay` |

`Sport`, `Manual`, `None` are ignored.

#### Time-of-day rewards (`DawnGuardian` / `MoonDreamer` / `EarlyBird` / `NightOwl`) ← `RewardPopupController.SetMeditationTimes()`
- **Start-time snapshot:** `PopupChooseMode.OnMeditateButtonClicked()` stores the local wall-clock start time in `MeditationManager.Instance.meditateStartTime` (a nullable `DateTime`, reset to `null` in `MeditationManager.ResetState()`). It's the time the session *started*, not when the reward popup shows.
- At session end, inside the `meditationTime >= 300s` block, each reward requires **two** conditions: the **local start hour** (`meditateStartTime.Value.Hour`) falls in its window **AND** the session **ended in the required mode** (`GameModeManager.Instance.UserIntent` at session end). `DawnGuardian` / `MoonDreamer` are incremented per session with `UpdateReward(type)` (+1); **`EarlyBird` / `NightOwl` count DAYS, not sessions**, so they use `UpdateRewardOncePerDay(type)` (see below). The check is skipped when `meditateStartTime` has no value.
- The windows **deliberately overlap** and are evaluated **independently** — one session can advance more than one reward:

| Reward | Start-hour window (local) | End mode | Note |
|---|---|---|---|
| `DawnGuardian` | `5 ≤ hour ≤ 9` (05:00–09:59) | `Focus` | |
| `MoonDreamer` | `21 ≤ hour ≤ 23` (21:00–23:59) | `Sleep` | overlaps `NightOwl` (same mode) at 22–23 |
| `EarlyBird` | `4 ≤ hour ≤ 6` (04:00–06:59) | `Move` (Walk) | |
| `NightOwl` | `22 ≤ hour ≤ 23` (22:00–23:59) | `Sleep` | overlaps `MoonDreamer` (same mode) |

  Because each reward also fixes the end mode, only rewards sharing that mode can be advanced by one
  session — e.g. a ≥5-min **Sleep** session started at **22:00** advances **both** `MoonDreamer` and
  `NightOwl`; a **Focus** session started at 06:00 advances `DawnGuardian` but not `EarlyBird` (which
  needs `Move`), even though the hour is in both windows.
- **Delta-safe sync:** `UpdateReward` adds +1 in-memory then fires the debounced (2 s), single-flight delta push (upsert-by-type), so the several increments from one session coalesce into one request and the server never sees a decrease. See [Delta sync](#delta-sync).

##### Once-per-day cap (`EarlyBird` / `NightOwl`)
- These count **days**, so `AchievementManager.UpdateRewardOncePerDay(type)` increments at most once per **local** calendar day (local, to match the local start-hour windows). A second qualifying session the same day no-ops.
- The "already counted today" marker is `RewardData.lastCountDate` (`"yyyy-MM-dd"`, `""`/null = never) — **persisted and server-synced** on the reward entry. It must sync (not be device-local) so the cap holds when the user logs out and into **other accounts on the same day**: a device-local marker would be overwritten by the account's server pull, or wrongly shared across accounts.
- `lastCountDate` is included in the delta-sync signature automatically (`SyncSignatureUtil` JSONs the whole `RewardData`), pushed via `ServerAchievementEntry.LastCountDate` and restored in `ApplyServerData`. It is **distinct** from the display `date` field (`"MMM d, yyyy"`, the earned-tier date shown on the cell). Server contract — incl. the "absent key on push = keep stored value" rule for safe mixed-version rollout — is in `_Project/Plan/reward_last_count_date_sync_server.md`.

#### `MasterOfConsistency` (perfect week) ← `StreakManager.IncreaseStreak()`
- Evaluated **at check-time** by `StreakManager.EvaluateWeeklyConsistency(today)` — a perfect week is now **7 consecutive `Checked` days**, not a fixed Mon→Sun week. When the current unbroken `Checked` run (anchored on `_firstDayChecked`) reaches a full `DaysHistoryLength` window (`DaysPassed(_firstDayChecked, today) == DaysHistoryLength - 1` **and** every `daysStatus[i] == Checked`), it calls `UpdateReward(MasterOfConsistency)` (+1).
- **Non-overlapping weeks:** after granting, the anchor is cleared so the next `Checked` day starts a fresh run (a 14-day streak → 2 awards). Any `Freeze`/`Recovery`/reset re-anchors `_firstDayChecked = today`. See `docs/streak.md` → "Weekly perfect-week award".
- Both the achievement (`UpdateReward`'s delta push) and the `firstDayChecked` anchor (`SaveDays` → `push_streak`) reach the server.

#### `Hour` ← `RewardPopupController.SetMeditationTimes()`
- Every session: `UpdateRewardCount(Hour, Floor(totalPlaytime / 60))` — tracks total hours of meditation.
- **On init** — `UpdateRewardsInternal()` reads `SaveManager.KEY_PLAYTIME`.

#### `Depth` ← `RewardPopupController.SetMeditationTimes()`
- When `meditationTime >= 3600s`: increments by 1 — counts 60-minute sessions.

#### `Streak` ← `StreakManager`
- On every meditation streak change (local `SetActivityState` and server pull): `UpdateRewardCount(Streak, count)`.
- **On init** — `UpdateRewardsInternal()` reads `StreakManager.GetMeditationStreakCount()`.

#### `StreakRecover` ← `StreakManager.SetActivityState()`
- One-time unlock (`SetReward(StreakRecover, 1)`) awarded when the live meditation streak climbs back up to a **previous best** — i.e. the new `count` equals the `StreakRecord` `maxCount` captured *before* this update. Because `StreakRecord` only ever grows, the count exceeds the record during the first climb and can only *equal* it when the streak has been rebuilt to a past peak on a later run, so no explicit date check is needed. Guarded by `prevRecord > 0` (can't "recover" a streak never held). Only evaluated on the live increase path, not on server restore (the flag itself round-trips through the achievement sync).

#### `Zen` ← `SpiritLevelManager`
- On every `Level` setter call: `UpdateRewardCount(Zen, value)` — mirrors spirit level.
- **On init** — `UpdateRewardsInternal()` reads `SpiritLevelManager.Instance.Level`.

#### `Fusion` and `FusionRarity` ← `FusionSceneManager`
- `IncrementFusionMaster()` (called on every successful fusion) calls `UpdateRewardCount` for both, each incrementing by 1.

#### `StarCore` ← `RewardPopupController.ReceiveStarCore()`
- `UpdateRewardCount(StarCore, mgr.starCore)` — cumulative star core total, updated each session alongside `StarCoreRecord`.
- **On init** — `UpdateRewardsInternal()` reads `BalancesManager.Instance.StarCore`.

#### League tier rewards ← `LeaderboardManager.GrantLeagueTierAchievements()`
- Called from `ApplySeasonData()` with the user's **own** league (`myLeague`, computed from the season ranking list), so the grant reflects the user's real standing.
- Non-exclusive `SetReward(type, 1)` checks — reaching a higher league also sets all lower tiers: `SilverAscendant` (≥Silver), `GoldenChampion` (≥Gold), `PlatinumElite` (≥Platinum), `DiamondMaster` (≥Diamond), `MegaLegend` (≥Mega).
- **Not** `SetCurrentLeague()`: that only tracks the league being *browsed* in the UI (reset to Bronze on tab select, moved by Prev/Next), which is not the user's standing, so it must not grant these.

#### `AquariumCurator`, `MarineCollector`, `LandscapeCurator` ← inventory managers
- All three are **cumulative-created**: each manager's create paths queue **every** created item
  (all rarities) into a dedicated pending counter — `_pendingAquariumCurator` (`FishTankManager`),
  `_pendingMarineCollector` (`FishManager`), `_pendingLandscapeCurator` (`LandscapeManager`) — flushed
  once per `Save()` via `UpdateReward(<Curator>, _pending…)`. They count items ever *created*, so they
  only ever increase.
- They are deliberately **not** set from `GetFishTanks()/GetFishes()/GetLandscapes().Count` in `Save()`,
  because fusion removes materials from inventory, so the live count isn't the number ever created. The
  fusion consume paths (`RemoveFishTankById` / `RemoveFishById` / `RemoveLandscapeById`) don't touch the
  counters, so a fusion of 3→1 nets +1 (the created output only).
- **On init** — `UpdateRewardsInternal()` calls `SetRewardInternal(<Curator>, <current count>)` for each
  as a one-time **floor** (set-if-greater): guarantees the cumulative value never reads below the current
  inventory size (covers migrating users and cheat-only seed paths). Because it's set-if-greater, a low
  post-fusion count simply no-ops.

#### `MasterCollector` (incremental credit) ← inventory managers
- Alongside the boot `GetAboveCommonInventoryCount()` sync, each manager's create paths queue **Rare-and-up**
  created items into `_pendingMasterCollector`, flushed once per `Save()` via
  `UpdatePersonalBest(MasterCollector, _pendingMasterCollector)`.
- **Pending survives an unavailable `AchievementManager`:** the pending counter is only zeroed **after** the
  credit is actually handed off (`AchievementManager.Instance != null`). If the manager isn't up yet (early
  boot / just after sign-out), the count is kept so the **next `Save()` retries** it instead of silently
  dropping the credit. Once handed off, `UpdatePersonalBest` persists it and does the debounced delta push,
  which itself retries on failure via `_hasPendingPush` + `PendingSyncCoordinator` — so the credit is
  pending-safe end to end. The cumulative curator counters above (`_pendingMarineCollector` /
  `_pendingAquariumCurator` / `_pendingLandscapeCurator`) carry the **same null-guard** in their `Save()`
  flush for the same reason.

#### `SuperLegendCollection` ← inventory managers
- Each `Save()` calls `RefreshSuperLegendCollection()` → `CheckSuperLegendCollection()`: requires at least one `"super_legend"` item in each of the three inventories. Sets count to `1` via `UpdateRewardCountInternal`; fires once.
- **On init** — `UpdateRewardsInternal()` calls `CheckSuperLegendCollection()`.

#### `Top` ← `LeaderboardManager`
- After lifetime leaderboard data is parsed from the server: if `lifetimeRank > 0 && lifetimeRank <= 10`, calls `UpdateRewardCount(Top, 1)` — fires once when the user first enters the lifetime top 10.

#### `FoundingFlow` ← `PreRegistrationRewardService.RunCheckAsync()` **or** `AchievementManager.CheckFoundingFlowAsync()`
- **Pre-registration path:** when the server confirms the pre-registration reward is granted (grant/save time, before the popup is shown — not the Claim tap), calls `SetReward(FoundingFlow, 1)` — a one-time unlock flag so every eligible pre-registered user gets it regardless of whether/when they tap Claim (see `docs/pre_registration_reward.md`).
- **Startup server-check path:** at boot (after the first online session), `LoadingSceneManager.LoadTabBarAndNavigateAsync()` calls `AchievementManager.CheckFoundingFlowAsync()` unconditionally, but **only** acts when the local `checkFoundingFlow` PlayerPrefs flag is still `false` **and** the FoundingFlow reward hasn't already been granted (`GetRewardCount(FoundingFlow) == 0`). A **guest** (no linked Google/Apple account) can't qualify and just latches the flag. A **linked** account asks the server once (`Pull<bool>("user_checkFoundingFlow")`); a `true` response calls `SetReward(FoundingFlow, 1)` (grants + pushes). Any successful response (or the guest case) latches `checkFoundingFlow = 1` in PlayerPrefs so the check runs exactly once; only a failed server call leaves it unlatched for a later launch to retry. See [FoundingFlow one-time check](#foundingflow-one-time-check).

#### `CommunityBuilder` ← `ServerApiCall.GetFriendCount()` (server-sourced)
- Driven by the user's **friend total**, which only the server knows — so unlike the other derived rewards it isn't read from a local singleton but fetched via `AchievementManager.UpdateCommunityBuilderFromServerAsync()` → `POST /api/community/friend_count` (body `{ "all_friend": true }`, response `{ "data": { "friend_count": N } }`), then applied with `SetRewardInternal(CommunityBuilder, friendCount)` (set-if-greater; raises count + stamps date/isNew on reaching a tier, then saves + pushes). A strictly-greater count updates; equal-or-lower no-ops.
- **Fetched at two points:** (1) at the end of `PullFromServerAsync()`, right after the pulled achievement data is applied (covers login restore + the boot `ReconcileFromServerIfSeededEmptyAsync` self-heal); (2) when the current user opens their **own** profile — `PopupProfile.FetchAndShowUserProfileAsync` (own branch) fires `RefreshOwnCommunityBuilderAsync()`, which re-renders the reward cells if the count changed and the own profile is still shown.
- A failed/unavailable call leaves the reward untouched (logged only).

### Reward display order
Both `AchievementSceneManager.RefreshRewards()` and `PopupProfile` sort rewards by `count` descending before rendering (`OrderByDescending(r => r.count)`), so the most-progressed achievements appear first.

---

## Persistence

| Key (SaveManager) | Content |
|---|---|
| `KEY_ACHIEVEMENT_PERSONAL_BEST` | JSON-wrapped `List<PersonalBestData>` |
| `KEY_ACHIEVEMENT_REWARD` | JSON-wrapped `List<RewardData>` |

---

## Key files

| File | Role |
|---|---|
| `Script/AchievementConfig.cs` | `AchievementType` enum, `PersonalBestEntry`, `PersonalBestDataEntry`, `RewardEntry`, `RewardDataEntry` (condition frame now via `AchievementFrameType`), `AchievementConfig` ScriptableObject (locked mat/color only) |
| `Script/AchievementFrameConfig.cs` | `AchievementFrameType` enum, `AchievementFrameEntry`, `AchievementFrameDataEntry` (`frameImg`/`frameMat`/`frameColor`), `AchievementFrameConfig` ScriptableObject — single-dictionary `GetFrame(type)` lookup |
| `Script/AchievementSceneManager.cs` | `RefreshPersonalBests` (paginated) + `RefreshRewards` (instantiates wrappers, rewards sorted by count desc); owns `OpenInfo` / `OpenRewardInfo` |
| `Script/AchievementItemWrapper.cs` | Groups `AchievementItemCell[]`; two `SetData` overloads (personal best / reward); `GetDataCount()` |
| `Script/AchievementItemCell.cs` | Single cell UI — two `SetData` overloads; static frame/condition helpers; `HandleInfo` |
| `Script/AchievementInfo.cs` | Detail panel — two `SetData` overloads; `backBtn` closes itself |
| `Unity/Script/Shared/AchievementManager.cs` | Singleton — runtime lists, persistence, server sync |
| `Unity/Script/Home/PopupProfile.cs` | Top-3 personal bests in ProfileScene |
| `Unity/Script/Shared/ServerBackup.cs` | `LoadAchievementAsync()` on login restore |
| `Unity/Script/Meditation/StreakManager.cs` | Updates `LongestStreak` + `Streak` on local increase and server pull |
| `Unity/Script/Fusion/FusionSceneManager.cs` | `IncrementFusionMaster()` updates `FusionMaster`, `Fusion`, `FusionRarity` on each successful fusion |
| `Unity/Script/Inventory/FishTankManager.cs` | create fns queue Rare-and-up tanks (`_pendingMasterCollector`) **and all created tanks** (`_pendingAquariumCurator`); `Save()` flushes `MasterCollector` + cumulative `AquariumCurator` (via `UpdateReward`, increment-only — no per-save inventory floor) + `SuperLegendCollection`. Never-below-inventory floor applied once at boot in `AchievementManager.UpdateRewardsInternal` |
| `Unity/Script/Inventory/FishManager.cs` | create fns queue Rare-and-up fish (`_pendingMasterCollector`) **and all created fish** (`_pendingMarineCollector`); `Save()` flushes `MasterCollector` + cumulative `MarineCollector` (via `UpdateReward`, increment-only — no per-save inventory floor) + `SuperLegendCollection`. Never-below-inventory floor applied once at boot in `AchievementManager.UpdateRewardsInternal` |
| `Unity/Script/Inventory/LandscapeManager.cs` | create fns queue Rare-and-up landscapes (`_pendingMasterCollector`) **and all created landscapes** (`_pendingLandscapeCurator`); `Save()` flushes `MasterCollector` + cumulative `LandscapeCurator` (via `UpdateReward`, increment-only — no per-save inventory floor) + `SuperLegendCollection`. The never-below-inventory floor for `LandscapeCurator` is applied once at boot in `AchievementManager.UpdateRewardsInternal` |
| `Cocos/Scripts/UI/RewardPopupController.cs` | `SetMeditationTimes()` updates `TotalPlaytime`, `Hour`, `SuperMeditation`, `FirstBreath`, mode sessions, `Depth`, `QualitySession`; `ReceiveStarCore()` updates `StarCoreRecord`, `StarCore` |
| `Unity/Script/Shared/SpiritLevelManager.cs` | `Level` setter updates `SuperLevel` + `Zen` |
| `Unity/Script/Leaderboard/LeaderboardManager.cs` | `ApplySeasonData()` grants league tier rewards (`SilverAscendant`…`MegaLegend`) via `GrantLeagueTierAchievements(myLeague)` and Mega top-placement rewards (`OceanElite`/`AbyssMonarch`/`OceanSovereign`/`LeviathanKing`); lifetime data parse updates `Top`. `SetCurrentLeague()` is browse-view state only (no achievements) |
| `Unity/Script/Shared/SaveManager.cs` | `KEY_ACHIEVEMENT_PERSONAL_BEST`, `KEY_ACHIEVEMENT_REWARD` |
| `Resources/Prefabs/AchievementScene.prefab` | Scene prefab |
| `Script/AchievementConfig.asset` | ScriptableObject instance — fill in Unity Inspector |
| `Script/AchievementFrameConfig.asset` | Frame ScriptableObject instance — map each `AchievementFrameType` to its `frameImg`/`frameMat`/`frameColor` in the Inspector |