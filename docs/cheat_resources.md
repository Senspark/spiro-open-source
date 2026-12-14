# Resources cheats

Dev-only cheats in the cheat panel under **Resources**: `Add Star Core`, `Add Spirit Point`, `Add
Token`. Each is a numeric field pre-filled with `1000` plus a **Run** button.

There are no "Remove" cheats — resources can only ever be spent through real gameplay (shop,
fusion, etc.), never subtracted directly from the cheat panel.

---

## Add Star Core

Grants a star core amount straight to the wallet and updates ranking/leaderboard the same way the
real meditation-reward award path (`RewardPopupController.ReceiveStarCore`) does — but,
deliberately, without crediting fish tank capacity:

1. **Push to server ranking** — `ServerApiCall.Instance.Push<bool>("push_ranking", new { starCore
   = v })`, fire-and-forget, same call the real reward flow makes.
2. **Update the balance** — `BalancesManager.Instance.StarCore += v`. This is the single choke
   point (`BalancesManager.Notify`) every balance change goes through, so it also:
   - fires `OnBalanceChanged`, which `LeaderboardManager.HandleBalanceChanged` listens for
     (only while the Leaderboard screen is open/enabled) to bump the **local** season/lifetime
     leaderboard rows immediately, without waiting for the next periodic server fetch;
   - debounces a `push_balance` server sync 2 seconds later.
3. **Update achievement trackers** — `AchievementManager.Instance`: `SetPersonalBest` /
   `UpdatePersonalBest` for `StarCoreRecord` / `StarCoreRecordDay`, and `SetReward` for
   `CoreHunter`, all using the post-add balance total.

Fish tank capacity (`FishTankManager.Instance?.IncreaseStarCore(v)`) is intentionally **not**
called here — this cheat only tops up the balance/ranking/leaderboard, it doesn't grant fish tank
capacity.

Amounts `<= 0` are rejected with a toast instead of running (no-op cheat presses shouldn't push a
`0` ranking update or a no-op achievement call).

## Add Spirit Point / Add Token

Simple balance grants — `BalancesManager.Instance.SpiritPoint += v` / `.Token += v`. No ranking
push: the leaderboard is star-core only (`LeaderboardManager.HandleBalanceChanged` ignores every
other `TokenType`), and neither resource feeds fish tank capacity or achievements.

---

## Key files

| File | Role |
|---|---|
| `Scripts/Cheat/CheatManagerApp.cs` | `add_starcore` / `add_spiritpoint` / `add_token` registrations under the `"Resources"` group. |
| `Scripts/Shared/BalancesManager.cs` | `StarCore`/`SpiritPoint`/`Token` setters, `Notify()` choke point, debounced `push_balance`. |
| `Scripts/Leaderboard/LeaderboardManager.cs` | `HandleBalanceChanged` — local season/lifetime leaderboard refresh on `OnBalanceChanged`. |
| `Scripts/UI/RewardPopupController.cs` | `ReceiveStarCore()` — the real meditation-reward flow this cheat partially mirrors (balance/ranking, but not fish tank crediting). |
| `Scripts/Shared/AchievementManager.cs` | `SetPersonalBest`, `UpdatePersonalBest`, `SetReward`. |
