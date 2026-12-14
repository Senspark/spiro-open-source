# Consumable Pack Purchases (Daily, Server-Reset)

## Overview

Some shop items are one-per-day consumable "packs" — today just `meditation_pack`. A pack can be
bought once, then is hidden from the shop until the server's calendar day rolls over and makes it
purchasable again. **The server is the sole owner of this reset.** The client has no cooldown timer
of its own — it only mirrors whatever `alreadyBought` bool the server last returned, and on a
successful purchase asserts a one-way "bought now" event.

`PackPurchaseService` (static class, `Script/Shop/PackPurchaseService.cs`) owns this state. It
caches an array of `PackPurchaseItem { packKey, alreadyBought }` in PlayerPrefs and syncs it with
the server via two asymmetric request types (see [Server API](#server-api)).

## Boot Sequence

Wired in `LoadingSceneManager.SetupShopManagers()`, right after auth/server/core managers are set
up and before Home navigation:

```csharp
PackPurchaseService.LoadFromPrefs();
_ = PackPurchaseService.SyncFromServer();
```

1. `LoadFromPrefs()` — synchronous. Parses the cached JSON array from
   `SaveManager.KEY_PACK_PURCHASES` so `IsPurchased()` works immediately, even before the network
   call returns.
2. `SyncFromServer()` — fire-and-forget async pull. On success, overwrites the in-memory cache and
   re-writes PlayerPrefs. **On failure (server error, unreachable, no internet), it logs a warning
   and keeps the last cached PlayerPrefs value** — the shop is never blocked or shown incorrectly
   just because the network call failed.

## Account switch / logout

The "bought today" state is **per account**, but `PackPurchaseService._items` is a session-long
static cache that survives an in-session account change — and the boot init above is not re-run on
either switch path. Both paths must therefore call `PackPurchaseService.ResetState()` (drops the
in-memory cache and reloads it from prefs) so the previous account's value can't leak into the next
account and keep the pack hidden:

- **Sign-out** (`LoadingSceneManager.RestartLoginFlow`) — `ResetState()` runs **after**
  `SaveManager.DeleteAll()` so it reloads the cleared (not-bought) prefs. A fresh guest then starts
  not-bought; a returning account's real state is pulled by the restore below.
- **Account switch / login restore** (`ServerBackup.LoadFromServerAsync`) — `ResetState()` runs with
  the other in-memory singleton resets after `DeleteAll()`, and `SyncFromServer()` is awaited in the
  per-domain pull step to fetch the new account's authoritative state.

`ResetState()` makes the offline/server-error fallback the cleared value instead of the stale
previous-account value; `SyncFromServer()` then corrects it to the server's truth when reachable.

## Purchase Flow

`ShopManager.BuyMeditationPackCoroutineAsync()`, after `PurchaseManager.Purchase(productId)`
succeeds:

```csharp
_ = PackPurchaseService.MarkPurchased(PackPurchaseService.KeyMeditation); // days defaults to 1
```

`MarkPurchased(packKey, days = 1)`:
1. Sets `alreadyBought = true` locally and writes PlayerPrefs **immediately** — so the shop reflects
   the purchase instantly, independent of network.
2. Pushes `{ packKey, days }` to the server in the background. `days` tells the server how many
   calendar-day rollovers to block the pack for (see [Server API](#server-api) — anchored to
   midnight, not a rolling 24h timer). If the push fails, the local PlayerPrefs value still stands
   as the fallback for next launch/sync.

## Query (Shop UI Gating)

`ShopSceneManager.InitializeMeditationRow()`:

```csharp
bool alreadyPurchased = PurchaseManager.IsMeditationPurchased(); // -> PackPurchaseService.IsPurchased(KeyMeditation)
_enableMeditation = !alreadyPurchased;
meditationPackRow.SetActive(_enableMeditation);
```

Row is shown while `alreadyBought == false`, hidden while `true`.

## Dev/Cheat Reset

`CheatManagerApp`'s `reset_meditation_pack` command calls
`PackPurchaseService.ResetLocalCheat(KeyMeditation)` — a **local-only** override for testing (no
server call, since there is no "unbuy" server operation). The next real `SyncFromServer()` pull
will overwrite this with the server's actual value.

## Server API

Both endpoints require the same auth headers as every other `ServerApiCall` push/pull (`x-device`,
`x-timestamp`, `x-signature`).

| Method | Type string | Direction | When called |
|---|---|---|---|
| `Pull<List<PackPurchaseItem>>` | `user_pack_purchases` | server → client | App boot, right after auth/services are ready |
| `Push<object>` | `push_pack_purchases` | client → server | Immediately after a successful in-app purchase |

**Pull response:** `ApiResponse<List<PackPurchaseItem>>`

```csharp
class PackPurchaseItem {
    string PackKey       // "packKey"       — e.g. "meditation_pack"
    bool   AlreadyBought // "alreadyBought" — true if bought today (server calendar day)
}
```

One entry per known pack key. Today only `meditation_pack` exists; more packs can be added later
without any shape change — the client already treats `_items` as an arbitrary-length keyed list.

**Push payload:** `{ "packKey": "meditation_pack", "days": 1 }` — the client never sends
`alreadyBought` itself; it only asserts "bought now, block for `days` calendar-day rollovers."
`days` is a positive integer, `1` for the standard "blocked until tomorrow" behavior. The server
anchors expiry to midnight (`expiry = CURRENT_DATE + days`), not a rolling `days × 24h` timer from
the exact push timestamp — e.g. pushing `days: 1` at 11:58pm unblocks the pack at the very next
midnight, a couple of minutes later, not 24 hours later. The server is solely responsible for
resetting a pack back to `alreadyBought: false` on that rollover — the client has no cooldown
logic of its own.

`resp.Success` is false on HTTP errors, network failures, or auth failures — treated the same as
"server unreachable" (fall back to cached prefs, no crash/blocking).

## Data Persistence

| Key | Storage | Type | Meaning |
|---|---|---|---|
| `SaveManager.KEY_PACK_PURCHASES` | PlayerPrefs (string) | JSON array of `PackPurchaseItem` | Last known purchase state per pack key |

## Consumers

| Consumer | What it does |
|---|---|
| `PurchaseManager.IsMeditationPurchased()` | Thin wrapper over `PackPurchaseService.IsPurchased(KeyMeditation)` |
| `ShopSceneManager.InitializeMeditationRow()` | Shows/hides `meditationPackRow` based on purchase state |
| `ShopManager.BuyMeditationPackCoroutineAsync()` | Calls `MarkPurchased()` after a successful IAP purchase |
| `CheatManagerApp` (`reset_meditation_pack`) | Calls `ResetLocalCheat()` for local dev testing |

## Adding a New Pack

1. Add a new `Key*` constant to `PackPurchaseService` (e.g. `KeyStreakFreeze = "streak_freeze_pack"`).
2. Wire a new shop row consumer following `ShopSceneManager.InitializeMeditationRow()`'s pattern:
   call `PackPurchaseService.IsPurchased(yourKey)` to gate visibility, and
   `PackPurchaseService.MarkPurchased(yourKey)` on purchase success.
3. No service-layer change needed — `PackPurchaseService`'s `_items` list, PlayerPrefs cache, and
   the `user_pack_purchases`/`push_pack_purchases` request types already support an arbitrary
   number of pack keys.

## Key Classes

| Class | File | Role |
|---|---|---|
| `PackPurchaseService` | `Script/Shop/PackPurchaseService.cs` | Owns pack-purchase cache, PlayerPrefs sync, server push/pull |
| `PackPurchaseItem` | `Script/Shop/PackPurchaseService.cs` | DTO: `packKey` / `alreadyBought` |
| `PurchaseManager` | `Script/Shop/PurchaseManager.cs` | `IsMeditationPurchased()` wrapper |
| `ShopManager` | `Script/Shop/ShopManager.cs` | Calls `MarkPurchased()` on purchase success |
| `ShopSceneManager` | `Script/Shop/ShopSceneManager.cs` | Shows/hides the meditation pack row based on purchase state |
| `CheatManagerApp` | `Script/Cheat/CheatManagerApp.cs` | `reset_meditation_pack` dev cheat |
| `ServerApiCall` | `Script/Shared/ServerApiCall.cs` | Generic `Push<T>`/`Pull<T>` HTTP layer |
| `SaveManager` | `Script/Shared/SaveManager.cs` | PlayerPrefs wrapper; `KEY_PACK_PURCHASES` |
