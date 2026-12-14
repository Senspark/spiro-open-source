# Session Kick Handling

## Overview

A "kick" happens when the server tells the client its session is no longer valid — either the account was logged in from another device (HTTP 401 on `check_session`/most API calls) or the user explicitly signs out / deletes their account. All 401/kick detection funnels into one shared reaction method, `AuthManager.HandleKicked(bool showWarning)`, so every call site behaves consistently and none of them can forget to wipe credentials, reset cheat state, or restart the login flow.

**`AuthManager` is the single entry point.** Callers never touch `UserService` directly for a
kick/logout — they call exactly one `AuthManager` method (`HandleKicked` for a server-side kick,
`Kick`/`Logout` for a deliberate sign-out or account deletion) and `AuthManager` coordinates
everything else (credential teardown, popup, cheat-state reset, navigation back to login) itself.

| Layer | Class | Responsibility |
|---|---|---|
| Detection | `ServerApiCall` | Spots HTTP 401 in `CheckSession()` and `ParseResponseWithStatus<T>()`, then calls `AuthManager.Instance.HandleKicked(showWarning)` — that's the only call needed |
| Entry point | `AuthManager.HandleKicked(bool showWarning)` / `AuthManager.Kick(bool isDeleted)` | Owns the whole reaction: delegates credential teardown to `UserService.Kick(...)`, decides whether to show a popup, and always ends in the shared `ResetAndRestart()` core |
| Credential teardown | `UserService.Kick(showWarning, forceKick)` | Clears saved credentials, fires `OnKicked(bool showWarning)` — subscribers include `AuthManager` (clears `IsLinked`) and `CheatManagerApp` (resets cheat state). Idempotent — safe to call even if already kicked |
| Shared teardown core | `AuthManager.ResetAndRestart()` (private) | Resets cheat state and restarts the login flow. Used by both `Kick` and `HandleKicked` so a deliberate logout and a server-side kick always clear identical state |
| Popup | `PopupManager.ShowKickedUser(Action onReload)` | Shows the "logged in elsewhere" modal; `onReload` fires when the user taps Reload |
| Restart | `LoadingSceneManager.RestartLoginFlow()` | Full sign-out reset: clears all managers' local state and PlayerPrefs, hides scene prefabs/popups, restarts the login sequence |

---

## `AuthManager.HandleKicked(bool showWarning = true)`

This is the **single, self-contained** call whenever a kick/401 is detected — callers don't need to touch `UserService` at all:

```csharp
public void HandleKicked(bool showWarning = true)
{
    // Credential teardown lives here now — idempotent, safe even if already kicked.
    UserService.Instance?.Kick(showWarning);

    if (showWarning && PopupManager.Instance != null && LoadingSceneManager.Instance != null)
        PopupManager.Instance.ShowKickedUser(onReload: ResetAndRestart);
    else
        ResetAndRestart();
}

// Shared by HandleKicked and Kick (see below):
private void ResetAndRestart()
{
    CheatManagerApp.Instance?.ResetAllCheatState();
    LoadingSceneManager.Instance?.RestartLoginFlow();
}
```

- **`showWarning = true`** — wipe credentials, show `KickedUserPopup` ("logged in from another device") and wait for the user to tap Reload before resetting cheat state and restarting the login flow.
- **`showWarning = false`** — wipe credentials, skip the popup, reset cheat state and restart the login flow immediately.
- If `PopupManager`/`LoadingSceneManager` aren't ready yet, it falls back to the direct restart path rather than doing nothing.

`HandleKicked` now owns the **entire reaction**: credential teardown (delegated to `UserService.Kick`), the popup decision, cheat-state reset, and navigation. Callers just call it — nothing else.

Note: `CheatManagerApp.ResetAllCheatState()` is called here explicitly for clarity, but it is *also* already wired to run automatically via `UserService.OnKicked` → `CheatManagerApp.OnUserKicked` on every `UserService.Kick(...)` call. The explicit call is intentionally redundant (idempotent) so this method is self-contained even if that subscription is ever removed or reordered.

## `AuthManager.Kick(bool isDeleted = false)` / `Logout()`

The explicit user-initiated logout / account-deletion path (`SettingSceneManager`'s Sign Out and Delete Account buttons; `Logout()` is a thin wrapper → `Kick(false)`). Also a single call — `AuthManager` is the only class Settings needs to talk to:

```csharp
public void Kick(bool isDeleted = false)
{
    UserService.Instance?.Kick(showWarning: false, forceKick: true);
    GoogleLoginService.Instance?.SignOut();
    AppleLoginService.Instance?.SignOut();
    ResetAndRestart();   // same shared core HandleKicked uses
}
```

Unlike `HandleKicked`, this always uses `showWarning: false` (no "kicked elsewhere" popup — the user chose to leave) and additionally signs out of Google/Apple. But it now shares the same `ResetAndRestart()` core as `HandleKicked`, so a deliberate sign-out clears cheat state identically to a server-side kick — the two paths no longer drift apart.

---

## Call sites

- **`ServerApiCall.CheckSession(isKick, showWarning)`** — on 401, if `isKick` is true: `AuthManager.Instance.HandleKicked(showWarning)`. One call.
- **`ServerApiCall.ParseResponseWithStatus<T>()`** (used by `Push`/`Pull`/`ChangeName`/`Leaderboard`/`GetAudioConfig`/`GoogleApi`) — on 401: `AuthManager.Instance.HandleKicked(true)`. One call.
- **Cheat panel "Test Kick" command** (`CheatManagerApp`, category "Clear Data") — calls `AuthManager.Instance?.HandleKicked(true)` (no other setup needed; this now also performs a real credential wipe via the folded-in `UserService.Kick`, which is harmless since `RestartLoginFlow` wipes everything anyway).
- **`AuthManager.Kick(bool isDeleted)` / `Logout()`** — the explicit user-initiated logout/account-deletion path (`SettingSceneManager`'s Sign Out and Delete Account buttons). One call; see above.
- **`ServerApiCall.RunLogin()`** — a 401 here means the very first login attempt itself was rejected (the user was never actually in-session), so it just calls `UserSvc.Kick(false)` directly and returns `false` to the caller. This intentionally bypasses `AuthManager` entirely — there's no popup and no "restart login" needed since the user never got past the initial login screen.

---

## Adding a new 401/kick call site

Just call `AuthManager.Instance?.HandleKicked(showWarning)` — don't call `UserService.Kick` yourself and don't hand-roll the popup/reset/restart sequence inline. `AuthManager` is the single entry point for every kick/logout reaction (real 401s, the cheat "Test Kick" command, and deliberate sign-out all funnel through it).
