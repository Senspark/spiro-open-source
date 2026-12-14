# Google Account Link / Unlink / Delete

> See also: `apple_account_auth.md` for Sign In with Apple, which follows the same Link/Login/ForceLogin/Unlink shape with provider-specific differences noted there.

## Overview

`GoogleLoginService` wraps the native Google Sign-In SDK (`Assets/GoogleSignIn/`) and is the only place that talks to it. `AuthManager` exposes the higher-level link/unlink/kick API that the rest of the app (mainly `SettingSceneManager`) calls. Account deletion is implemented as: unlink the Google account from the server, then kick the user back to the login flow.

| Layer | Class | Responsibility |
|---|---|---|
| UI | `SettingSceneManager` | "Save Progress" (link), "Login" (guest only — log in to an existing account: clears local data and fetches the account's, like ChooseLoginPopup) and "Delete Account" flows, confirmation popups |
| UI | `LoginAccountPopup` | Google/Apple chooser shown by `ChooseLoginPopup`'s "Continue with Account" and `SettingSceneManager`'s "Save Progress" / "Login" buttons; picking Google fires the caller's link/login callback |
| Session | `AuthManager` | `IsLinked` state, persists link flag to `SaveManager`, exposes `LinkGoogle`/`UnlinkGoogle`/`Kick` |
| SDK | `GoogleLoginService` | Talks to the native Google Sign-In plugin and to `ServerApiCall.GoogleApi` |

---

## Credential acquisition: link/login vs. unlink

`Link`, `Login`, and `ForceLogin` need a fresh `(googleId, email, jwt)` triple from the SDK — the `jwt` is a Google ID token that's only valid for a few minutes, so it's fetched fresh from the SDK on every one of those calls.

- **Link** (`LinkGoogleAsync`, "Save Progress") always calls `GetGoogleCredentials(isSilent: false)` — interactive by design. It signs out of whatever's cached, reconfigures, and shows the native account picker so the user explicitly confirms which Google account to attach, even if a session is already cached.
- **Login** calls `GetGoogleCredentials(isSilent: false)` (interactive). Used by `ChooseLoginPopup`'s "Continue with Account" and `SettingSceneManager`'s "Login" button (guest→existing account). Unlike **Link** (Save Progress), which keeps/pushes the current guest data, **Login** replaces it: the clear+fetch runs inside `LoginGoogleAsync`/`ForceLoginGoogleAsync`'s `ServerBackup.LoadFromServerAsync`, which is only reached on a successful auth — so a cancelled/failed login never touches local data. In the Settings "Login" path an "already linked elsewhere" account is the *normal* case (force-login loads its cloud data), not a conflict; on success `SettingSceneManager` runs `LoadingSceneManager.ContinueLoginFlow()` for the same full post-login navigation the boot flow uses.
- **Detecting "already linked elsewhere"** differs by endpoint: `link_google` still returns HTTP **409**, parsed by `ServerApiCall.ParseResponseWithStatus`'s `case 409` into `ErrorCodes.GoogleAccountAlreadyLinked`. `login_google` instead returns HTTP **200** with `data.code === "GOOGLE_ACCOUNT_ALREADY_LINKED"` (and no `client_secret`) — `LoginGoogleAsync` checks `result.Data.Code` before saving any credentials and, if set, reports the same `(false, ErrorCodes.GoogleAccountAlreadyLinked)` signal that the 409 path produces for `link`. Either way, callers (`ChooseLoginPopup`, `SettingSceneManager`) see one consistent error code regardless of which HTTP shape triggered it.
- **Force-login** (triggered when `login`/`link` comes back with `GOOGLE_ACCOUNT_ALREADY_LINKED`) reuses the `(googleId, email, jwt)` triple that the immediately-preceding `GetGoogleCredentials` call just cached (`_cachedGoogleId`/`_cachedEmail`/`_cachedJwt`) instead of asking the native SDK again. It only falls back to a fresh `GetGoogleCredentials(isSilent: true)` call if nothing is cached. This avoids a second native round-trip right after a `SignOut()`+`SignIn()` cycle, which was observed to hang `SignInSilently()` indefinitely (no return, no exception) and freeze the login UI — most reliably reproduced as: login → logout → log in again with the same Google account.
- `GetGoogleCredentials` wraps only the **silent** `SignInSilently()` call with a 15s timeout (`SilentSignInTimeoutMs`, via `Task.WhenAny` against `Task.Delay`). If it doesn't resolve in time, it's treated as a failure (`ErrorCodes.UnknownError`) rather than hanging the caller forever — there's no user in the loop on that path and no UI to recover it, and the abandoned task is observed via `ContinueWith` so a late fault can't resurface as an `UnobservedTaskException`.
- The **interactive** `SignIn()` call has deliberately **no timeout**. It previously shared the same 15s budget, but that clock started the instant the native account picker appeared, so any user who spent longer than 15s in it — adding a new Google account, 2FA, accepting Google's consent screens — was failed with "Sign-in timed out" and had valid credentials discarded. `Task.Delay` keeps ticking while the app is backgrounded by the native UI and `Task.WhenAny` latches whichever task finished first, so the error surfaced right as the app returned to the foreground from a *successful* sign-in. The user can always cancel the sheet, so waiting as long as they need is the correct behaviour.
- `SignOut()` resets `_isSigningIn` and clears the cached credential triple, so a logout never carries over stale sign-in state into the next login attempt.
- **Stale-token guard**: the native SDK has been observed to hand back a *cached* `GoogleSignInUser` (with an already-expired `IdToken`) from an interactive `SignIn()` call right after a `SignOut()`, instead of minting a fresh token — `SignOut()` alone doesn't clear whatever session Play Services has cached. Reproduces as: log in → log out → log back in with the same account → server's `GoogleJwtVerificationMiddleware` rejects the token with "Token used too late" and the client sees `errorCode: UNAUTHORIZED` on the *first* `LoginGoogle` call (not force-login). `GetGoogleCredentials` now decodes the `exp` claim of every `IdToken` it gets back (`IsJwtStale`, base64url-decodes the JWT payload — no signature check, that's the server's job) and, for the interactive path only, if the token is already expired (or within 60s of expiring) it calls `GoogleSignIn.DefaultInstance.Disconnect()` (which actually revokes the cached session/consent, unlike `SignOut()`) and retries the sign-in once. A silent (`isSilent: true`) attempt that comes back stale just fails — there's no UI to recover it.
- All four public entry points (`LinkGoogle`, `LoginGoogle`, `ForceLoginGoogle`, `UnlinkGoogle`) are fire-and-forget (`_ = ...Async(callback)`); they're now wrapped in a `SafeRunAsync` helper that catches any unhandled exception and still invokes `callback` with a failure — previously an exception thrown mid-flow (e.g. from `ServerBackup.LoadFromServerAsync`) would be silently discarded and the caller's UI (typically a loading overlay) would never be told to stop waiting. `SafeRunAsync` also reports the caught exception to Firebase Crashlytics via `FirebaseReporter.ReportClientError()` (tagged `GoogleLoginService.<operation>`), since this is a client-only failure that never reaches the server. `GetGoogleCredentials` reports native `GoogleSignIn.SignInException`s the same way (except a user-initiated `Canceled`, which isn't a bug) — see `Assets/docs/firebase_error_reporting.md`.
- On a successful `link`/`login`/`force_login` server response, the `(googleId, email, jwt)` used for that call are saved locally via `UserService.SaveGoogleAuthInfo(googleId, email, jwt)` (PlayerPrefs keys `user_googleId` / `user_googleEmail` / `user_googleJwt`), in addition to the existing guest/clientSecret/userName credentials.
- **`link_google`'s response intentionally omits `guestName`/`clientSecret`/`userName` when the calling client already holds valid credentials** (nothing changed server-side, so there's nothing new to send). `UserService.SaveGoogleCredentials` treats a blank incoming field as "no change" and keeps the existing local value rather than overwriting it with an empty string — this matters because `SaveGoogleAuthInfo` (called right after, in the same success block) always saves the **fresh** SDK-sourced `googleId`/`email`/`jwt` regardless of what the server returned, so without this fallback a response with blank credential fields would desync local credentials (cleared) from local Google auth info (still valid), which is exactly what caused unlink to send empty `x-username`/`x-secret` headers in practice.
- **Unlink** (`UnlinkGoogleAsync`, "Delete Account") no longer talks to the Google SDK at all. It reads the previously-saved `googleId`/`email`/`jwt` via `UserService.GetGoogleId()` / `GetGoogleEmail()` / `GetGoogleJwt()` and sends them straight to `ServerApiCall.GoogleApi("unlink", googleId, email, jwt)`. The server validates unlink by comparing the request's `jwt` against the one it stored at link time for that `google_id`/`email`, rather than re-verifying a fresh Google ID token. If any of the three were never saved (e.g. an old install, or Google was linked before this change shipped), unlink fails locally before any network call.
- On a successful (or attempted) unlink, the local id/email/JWT are cleared via `UserService.ClearGoogleAuthInfo()` and the native Google session is still signed out locally for UI cleanliness — but that `SignOut()` no longer gates the server call.

`ForceLoginGoogleAsync` (silent-only, used for auto-login at app launch) intentionally has no interactive fallback — it must never pop UI unprompted on launch.

- **Connectivity guard**: `ServerApiCall.GoogleApi` checks `Application.internetReachability` before attempting any of the four operations (`login`/`link`/`force_login`/`unlink`). If the device is offline (`NetworkReachability.NotReachable`), it short-circuits immediately — no HTTP request is sent — shows a `PopupManager.ShowNotification("No Connection", "No internet connection.\nPlease try again.")` popup, and returns `ApiResponse<T>.Fail(ErrorCodes.NoInternetConnection, ...)` to the caller. All call sites of these four operations today are interactive (user-initiated button presses in `ChooseLoginPopup`/`SettingSceneManager`, both routed through the `LoginAccountPopup` Google/Apple chooser), so this popup never fires unprompted.

---

## Editor testing

`GoogleLoginService` never talks to the native SDK in the Unity Editor (`#if UNITY_EDITOR` in `GetGoogleCredentials`) — instead it reads a fake `(googleId, email, jwt)` triple from `EditorService` (`Assets/_Project/Scripts/Shared/EditorService.cs`), which stores the values in PlayerPrefs so they survive editor restarts. Edit them via **Tools ▸ Login ▸ Edit Editor Test Accounts** (`Assets/_Project/Scripts/Editor/Login/EditorTestAccountWindow.cs`). If any field is empty, `GetGoogleCredentials` logs an error naming that menu path instead of silently returning blank credentials to the server. `EditorService.SharedJwt` is shared verbatim with `AppleLoginService`'s `EditorTestIdentityToken` slot — see `apple_account_auth.md` — so there's only one fake token to configure for both providers.

---

## Account Deletion Flow

```
SettingSceneManager.OnDeleteAccount
  → ShowDeletionWarning → ProceedToDeletionConfirm
  → ShowConfirmDeletion → ExecuteAccountDeletion
       → AuthManager.UnlinkGoogle
            → GoogleLoginService.UnlinkGoogleAsync
                 → UserService.GetGoogleId() / GetGoogleEmail() / GetGoogleJwt()  (no Google SDK round-trip)
                      → any missing → fail locally, no network call
                 → ServerApiCall.GoogleApi("unlink", googleId, email, jwt)
                 → UserService.ClearGoogleAuthInfo() + native SignOut() (best-effort)
       → success → ShowBeingDeletedNotification → AuthManager.Kick(isDeleted: true)
       → failure → error notification
```

`AuthManager.UnlinkGoogle` clears `IsLinked` locally regardless of the server result (logs a warning on failure rather than blocking) — `ExecuteAccountDeletion` is what actually surfaces failure to the user and stops the deletion from completing.

---

## SDK version pin: `play-services-auth` 21.6.0

`Assets/ThirdParty/GoogleSignIn/Editor/GoogleSignInDependencies.xml` pins
`com.google.android.gms:play-services-auth` to an exact **21.6.0**. Two constraints hold it there,
one on each side:

**Floor — 19.2.0.** Everything below that crashes. `SignInHubActivity.onCreate` (the internal
Activity the SDK starts to run the account picker) reads `getIntent().getAction()` and calls
`action.equals(...)` on it with the action as the receiver, so an instance re-created with an
action-less Intent NPEs before it can reach its own "Unknown action → finish" bail-out. The spec
used to read `16+`, which is a Gradle *prefix* match rather than "16 or newer", so it silently
resolved to **16.0.1 (2018)** and shipped that crash. Google added an explicit
`if (action == null) { Log.e("AuthSignInClient", "Null action"); setResult(SIGN_IN_FAILED); finish(); }`
guard in 19.2.0. See `Assets/_Project/Plan/android_restore_after_process_death_crashes.md` (crash #5)
for the disassembly and the version bisect.

**Ceiling — 22.0.0.** Do **not** bump past 21.6.0. 22.0.0 deletes `GoogleSignInApi`,
`GoogleSignInResult` and `Auth.GOOGLE_SIGN_IN_API` / `Auth.GoogleSignInApi`. Our Unity plugin is the
prebuilt `google-signin-support-1.0.4.aar` (`Assets/Plugins/Android/`), whose `GoogleSignInFragment`
calls all four on the legacy `GoogleApiClient` surface — 22.x turns the crash into a
`NoClassDefFoundError` on the first sign-in. Moving past 21.6.0 means replacing the Unity plugin
with Credential Manager, which is a separate piece of work.

After changing this pin, run **Assets ▸ External Dependency Manager ▸ Android Resolver ▸ Force
Resolve** and smoke-test `LoginGoogle`, `ForceLoginGoogle`, `LinkGoogle` and `UnlinkGoogle` on a
device — the Editor path (above) never touches the native SDK and will not catch a resolution break.
