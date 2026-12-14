# Save System

## What it does

All local save data is persisted through `SaveManager` — a static gateway, never PlayerPrefs or
raw file I/O directly. Every category of data (User Credentials, Avatar, Fish, …) is a strongly-typed
C# class under `Shared/SaveData/` — the class's fields ARE the set of values valid for that
category, so there are no separate key strings anywhere in the codebase. Each category is written to
its own AES-encrypted JSON file under `Application.persistentDataPath/save/`.

```csharp
var avatar = SaveManager.Get<AvatarSaveData>();
avatar.body = 3;
SaveManager.Save(avatar);
SaveManager.Flush();
```

Choosing "which category" means choosing "which class"; choosing "which field" is just typing `.`
and letting IntelliSense show only the fields that belong to that category.

---

## Why per-category files + encryption

- **Per-category files** — instead of one flat key/value blob, each category (user credentials,
  avatar, fish collection, …) lives in its own file. Keeps a category's data self-contained and
  makes it trivial to reason about what's persisted where.
- **AES encryption** — each file's JSON is AES-256 encrypted before writing, so it can't be opened
  and hand-edited like a plain PlayerPrefs/JSON file could. This deters casual tampering; it is
  **not** a security boundary against a determined attacker with the compiled app (the key ships in
  the binary).

---

## Architecture

| File | Role |
|---|---|
| `Shared/SaveManager.cs` | Public API: `Get<T>()`, `Save<T>()`, `Flush()`, `FlushImmediate()`, `DeleteAll()`, plus the one-time PlayerPrefs migration and the `[RuntimeInitializeOnLoadMethod]` bootstrap. |
| `Shared/SaveData/SaveData.cs` | Abstract base every category class derives from. Declares `FileName`. |
| `Shared/SaveData/*SaveData.cs` | One file per category (30 total) — a `[Serializable]` class whose fields are the category's values. |
| `Shared/SaveStore.cs` | Low-level disk I/O: AES encrypt/decrypt + JSON (de)serialize of a `SaveData` object directly (no key/value layer). No Unity lifecycle, no cache — pure "object in, encrypted bytes out" and back. |
| `Shared/SaveManagerLifecycle.cs` | Hidden `DontDestroyOnLoad` `MonoBehaviour` that calls `SaveManager.FlushImmediate()` on `OnApplicationPause(true)`, `OnApplicationFocus(false)`, and `OnApplicationQuit`. |

### In-memory model

`SaveManager` holds one cached instance per `SaveData` subclass (`Dictionary<Type, SaveData>`). A
category's instance is **lazily loaded** (decrypt + JSON-deserialize its file) the first time
`Get<T>()` is called for that type, then cached for the rest of the session.

`Get<T>()` returns the **live cached instance** — mutating its fields does not by itself queue a
write. You must still call `Save<T>()` to mark the type dirty:

```csharp
var settings = SaveManager.Get<SettingsSaveData>();
settings.music = false;      // mutates the cached object, but nothing is queued yet
SaveManager.Save(settings);  // NOW it's marked dirty
SaveManager.Flush();         // queues a write (coalesced with any other Flush() call within ~300ms)
```

### Write-behind + flush

`Save<T>()` only marks that type dirty — it does **not** write to disk immediately. A dirty type's
file is written:
- Via `SaveManager.Flush()` — **debounced**, not synchronous: a cancel-and-restart timer
  (`FlushDebounceMs`, 300ms) coalesces any other `Flush()` call within that window into a single
  disk write. This exists because ~140 call sites across the codebase call `Save(); Flush();`
  back-to-back after every mutation, and without coalescing, a burst of unrelated saves a few ms
  apart (e.g. several managers reacting to one user action) would do one separate encrypted write
  per call instead of one write total. Same cancel-and-restart idiom as the server-push debounce
  in `BalancesManager`/`AchievementManager`/`DailyManager`, applied to the local disk write.
- Via `SaveManager.FlushImmediate()` — writes synchronously right now, bypassing any pending
  debounce. Used where a write must complete before the next line of code runs, or before the
  process might be killed: `SaveManagerLifecycle`'s pause/focus-loss/quit hooks, and the boot-time
  PlayerPrefs migration.

Because `SaveManagerLifecycle` calls `FlushImmediate()` on every real "app is about to go away"
path (backgrounding always precedes an OS kill on both Android and iOS), the debounce window only
widens the pre-existing "crash between `Save()` and `Flush()`" gap by ~300ms — it does not
introduce a new class of data loss.

### File layout

`Application.persistentDataPath/save/<name>.sav` — one file per `SaveData` subclass (e.g.
`user_credentials.sav`, `avatar.sav`, `fish_tank.sav`), named by that class's `FileName` override.

### Type registry (`DeleteAll()`)

`DeleteAll()` needs to enumerate every known `SaveData` subclass. Rather than a hand-maintained list
(which silently drops newly-added categories), `SaveManager` does a one-time reflection scan of its
own assembly at first use (`typeof(SaveData).Assembly.GetTypes()...`), cached after that. This only
ever runs once, near boot — never per-frame or per-save.

`DeleteAll()` clears every category **except** those whose `SaveData.PersistThroughLogout` override
returns `true` — that flag exists specifically for state that is intentionally independent of the
current login session (see `SaveData.cs`). Two categories opt in today: `TesterSaveData` (Tester
Mode flag, must keep running across a logout/re-login) and `LocalizationSaveData` (the user's chosen
UI language, a device/app preference that must survive logout, kick, and account deletion — see
`docs/localization.md`). Everything else, including `ServerSaveData`, is wiped — a logout resets the
app to the build's own server URL. Anything else that needs a value to outlive the wipe must either
override `PersistThroughLogout` or re-save it after `DeleteAll()` has run, not before (see
`cheat_change_server.md` and `UserService.PersistCredentials`).

---

## Public API

```csharp
T SaveManager.Get<T>() where T : SaveData, new();   // lazy-loads + returns the live cached instance
void SaveManager.Save<T>(T data) where T : SaveData; // marks T dirty
void SaveManager.Flush();                            // debounced write of every dirty type (~300ms coalescing window)
void SaveManager.FlushImmediate();                   // writes every dirty type's file right now, no debounce
void SaveManager.DeleteAll();                        // wipes every category, in memory and on disk
```

### Adding a new saved value

1. Add a field to the relevant `*SaveData` class under `Shared/SaveData/` (or, for a genuinely new
   category, add a new `FooSaveData : SaveData` class in its own file with a `FileName` override —
   the reflection-based type registry picks it up automatically, no registration step needed).
2. Call `SaveManager.Get<FooSaveData>()` to read/mutate it, then `SaveManager.Save(d)` to persist.
3. No migration entry is needed for a brand-new field — migration only exists to carry forward data
   that was written under the old PlayerPrefs format, before this typed-class system existed.

---

## Migration from PlayerPrefs (temporary)

Real installs are still on the original PlayerPrefs format (this typed-class system, and the
per-category-dict system before it, both shipped after most installs already existed). On first
launch, a one-time migration copies PlayerPrefs data straight into the new typed fields:

1. `SaveManager.Bootstrap()` runs via `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]`
   — fires once, before the first scene loads, earlier than any manager's first data read.
2. `MigrateFromPlayerPrefsIfNeeded()` is one method, grouped by target type: `Get<T>()` once per
   type, one `if (PlayerPrefs.HasKey(...))` block per field, `Save<T>()` once per type if anything
   changed. This is intentionally verbose/manual (not data-driven like the old table) since there's
   no generic `SetX(Category, key, value)` left to route through, and it's temporary, one-time code.
3. `FlushImmediate()` the new store and `PlayerPrefs.Save()` once at the end — this runs once at
   boot before the first scene loads and must complete before continuing, not ~300ms later.

This is **idempotent by construction** — once a key is deleted from PlayerPrefs, the next launch
finds nothing to migrate for it, so there's no separate "migration done" flag.

**This migration path is intended to be temporary.** Once all clients have upgraded past the old
PlayerPrefs format, it's safe to delete `MigrateFromPlayerPrefsIfNeeded` and the call to it inside
`Bootstrap()` (keep `Bootstrap()` itself — it also installs `SaveManagerLifecycle`).

### Notable migration-only behavior

- **Balances** int-fallback: `LegacyGetLong` reads the modern decimal-string encoding first, falling
  back to a plain PlayerPrefs int for values written by even older builds.
- **Cheat**: two legacy meditation-time keys (`cheat_time_meditation`, and an older
  `cheat_meditation_time`) are reconciled onto the single `CheatSaveData.cheatTimeMeditation` field.
- **Settings sound**: two legacy sound keys (`sound`, written by the UI, and `SOUND_ENABLED`, the
  one `AudioController` actually honored) are reconciled onto the single `SettingsSaveData.sound`
  field. `SOUND_ENABLED` is applied last so, on an old install where the two diverged, the value
  that was really controlling SFX wins. The former second field `SettingsSaveData.soundEnabled` was
  removed — it was a stale copy the Settings UI never wrote, which is why the sound toggle used to
  have no effect (see `docs/audio_native.md` → "Settings Sound-Effects Toggle").
- **Tutorial old-account backfill**: if a legacy PlayerPrefs install already had `user_guestName` but
  never wrote `tutorial_main_state`, the migration marks `TutorialSaveData.mainState`/`fusionMainState`
  as `Done` so returning old-account users skip the tutorial. This used to be a live per-load check in
  `UserService` (gated on `SaveManager.HasKey`); it's migration-only now since `HasKey` no longer
  exists — a deliberate, one-time behavior relocation, not a bug.
- Confirmed-dead legacy keys are **not** migrated at all: `guestName` (superseded by `user_guestName`),
  `toggle_state`/`last-meditation-time` (no live reader), and the `fusion_inv_{itemType}` keys (only
  ever read by the now-deleted, unused `FusionInventoryStore`).

---

## Category list (30 total)

Each maps 1:1 to a `*SaveData` class of the same name under `Shared/SaveData/`:

`UserCredentials, Auth, Subscription, Device, SpiritLevel, Activity, Avatar, Settings, Effects,
Notifications, PackPurchases, ShopAds, Meditation, Cheat, Streak, Playtime, Fitness, FirstGift,
Inventory, Fish, FishTank, Landscape, Balances, Audio, Fusion, Daily, Tutorial, Achievement,
Localization, Server, Misc, FishFeedingBuff`

`FishFeedingBuff` holds the per-fish feeding size-buff expiries (see
[feeding_scene.md](feeding_scene.md)).

`Misc` is a catch-all for small standalone counters that don't warrant their own category — currently
just `meditateDoneCount` (see [ads.md](ads.md#interstitial-gate-first-n-meditation-sessions)).

Collections (Fish/FishTank/Landscape/Achievement/PackPurchases/Audio) hold plain `List<T>`/
`Dictionary<K,V>` fields, serialized directly by Newtonsoft — no `JsonUtility` wrapper classes
(`FishListWrapper`, `SyncWrapper`, etc.) needed anymore.

`Balances`, `Avatar`, `Streak`, `ShopAds` and `Tutorial` each carry a `hasPendingPush` bool alongside
their real fields. It is not game state — it means "the last push of this category failed, so the
server is still behind". Persisting it is what lets the retry survive the app being killed: the
manager reloads the flag at boot and `PendingSyncCoordinator` re-pushes once login succeeds. A stray
`true` costs one redundant push and nothing more. `Playtime` solves the same problem with
`pendingPlaytimeDelta` instead, since it sends a delta rather than a snapshot. See
`_Project/Plan/delta_sync_client.md`.

---

## Editor tool: clearing data

`Tools → SaveManager → Clear Data` (in `SaveManagerEditorTools.cs`) wipes every category via
`SaveManager.DeleteAll()`, mirroring Unity's built-in `Edit → Clear All PlayerPrefs` — prompts for
confirmation, then deletes every `.sav` file under `Application.persistentDataPath/save/`. Use this
instead of manually deleting files from disk when you need a clean local save state during testing.
This is also the best regression check that the reflection-based type registry hasn't missed a
newly-added category — if it had, that category's file would survive a "Clear Data" run.

## Editor tool: editing data

`Tools → SaveManager → Edit Data` (also in `SaveManagerEditorTools.cs`) opens `SaveFileEditorWindow`,
which lists every category whose `.sav` file currently exists on disk. Selecting one decrypts it and
shows the pretty-printed JSON in an editable text area; Save re-serializes, prompts for confirmation,
encrypts, and overwrites the file. It's a raw JSON editor — the text is only validated as
well-formed JSON, not checked against the target `*SaveData` class's shape, so it's possible to save
a file with wrong or missing fields, same risk as hand-editing any save file.

This is implemented on top of two small additions kept intentionally minimal:
- `SaveStore.DecryptFile(path)` / `SaveStore.EncryptToFile(path, json)` — the generic (non-typed)
  counterparts to `Load<T>`/`Save`, added so raw file content can be read/written without deserializing
  into a specific `SaveData` subclass. Unlike `Load<T>`, `DecryptFile` does not swallow errors into a
  default value — a corrupt/tampered file throws, since a tool inspecting a file needs to know that
  immediately.
- `SaveManager.GetSaveFileEntries()` / `GetSaveDirectory()` / `DecryptSaveFile()` / `EncryptSaveFile()`
  — public wrappers so `SaveManagerEditorTools.cs` (a different assembly, `Assembly-CSharp-Editor`)
  can reach `SaveStore`'s internals without those internals being made broadly public. `EncryptSaveFile`
  also drops the affected type's in-memory cache entry, so if this is ever used while the app is
  running in the same process (Play Mode), a later `Get<T>()` re-reads the edited file instead of
  returning a stale cached instance.

---

## Key files

| File | Role |
|---|---|
| `Assets/_Project/Scripts/Shared/SaveManager.cs` | Public API, type registry, migration |
| `Assets/_Project/Scripts/Shared/SaveData/SaveData.cs` | Abstract base class |
| `Assets/_Project/Scripts/Shared/SaveData/*SaveData.cs` | The 28 per-category classes |
| `Assets/_Project/Scripts/Shared/SaveStore.cs` | AES encrypt/decrypt + file read/write |
| `Assets/_Project/Scripts/Shared/SaveManagerLifecycle.cs` | Pause/quit flush hook |
| `Assets/_Project/Scripts/Loading/LoadingSceneManager.cs` | App entry point — first manager reads happen in `Start()`, after `SaveManager.Bootstrap()` has already migrated data |
| `Assets/_Project/Scripts/Editor/SaveManagerEditorTools.cs` | `Tools → SaveManager → Clear Data` / `Edit Data` editor menu items |
