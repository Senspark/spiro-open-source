# Apple Account Link / Unlink / Delete

## Overview

Same shape as Google's flow (see `google_account_auth.md`) — `AppleLoginService` wraps the native Sign In with Apple bridge and is the only place that talks to it; `AuthManager` exposes the higher-level link/unlink/kick API the rest of the app calls; account deletion is unlink-from-server then kick. iOS only — on every other platform (and gated on top by the UI button itself never appearing) `AppleLoginService`'s public methods fail immediately with `ErrorCodes.AppleNotSupportedOnPlatform`.

| Layer | Class | Responsibility |
|---|---|---|
| UI | `ChooseLoginPopup` / `SettingSceneManager` | First-launch login choice; "Save Progress" (link), "Login" (guest only — log in to an existing account: clears local data and fetches the account's), shared "Delete Account" flows |
| UI | `LoginAccountPopup` | Google/Apple chooser shown by `ChooseLoginPopup`'s "Continue with Account" and `SettingSceneManager`'s "Save Progress" / "Login" buttons; picking Apple fires the caller's link/login callback (see `google_account_auth.md`'s **Login** note for the Login-vs-Save-Progress data difference) |
| Session | `AuthManager` | Combined `IsLinked` (Google OR Apple), `LinkApple`/`UnlinkApple`, `Kick` signs out of both providers |
| SDK | `AppleLoginService` | Talks to the native `AppleSignInPlugin.mm` bridge and to `ServerApiCall.AppleApi` |
| Native | `AppleSignInPlugin.mm` (`Assets/Plugins/iOS/AppleSignIn/`) | Thin `AuthenticationServices` wrapper, modeled on `FitnessPlugin.mm`'s singleton-class + flat-C-bridge pattern — no third-party package, since `AuthenticationServices` is a builtin OS framework |

---

## How this differs from Google

- **No silent re-authentication exists.** Google's `SignInSilently()` can mint a fresh token without UI; Apple's `ASAuthorizationAppleIDProvider` has no equivalent — `_spiro_apple_sign_in` always shows the system sheet. Consequently `GetAppleCredentials(isSilent: true)` never calls native at all — it only checks the credential triple cached by the immediately-preceding interactive call, and fails immediately (`ErrorCodes.AppleForceLoginNoCachedCredentials`) if nothing is cached. **`ForceLoginApple` only ever succeeds right after a Login/Link that just produced the "already linked elsewhere" signal** — there is no fallback path the way Google's force-login has one.
- **No "sign out" or "disconnect" API exists either.** `AppleLoginService.SignOut()` is pure C#-side state clearing (the cached id/email/identityToken triple); there's nothing to call natively, unlike `GoogleSignIn.DefaultInstance.SignOut()`/`Disconnect()`. Likewise, a stale `identityToken` (checked via the same `JwtUtil.IsStale` helper `GoogleLoginService` uses, decoding the `exp` claim with no signature check) has no retry dance to attempt — it's treated as a plain failure.
- **Email and full name are only ever returned by Apple on the FIRST authorization** for a given Apple ID + app pair. Every later sign-in returns neither field at all (the native plugin omits the JSON keys entirely rather than sending empty strings, so Newtonsoft deserializes them as `null` — an unambiguous "absent" signal). `AppleLoginService.GetAppleCredentials` builds the outgoing request body as `nativeResult.Email ?? _cachedAppleEmail ?? UserService.Instance?.GetAppleEmail()`, falling back first to this session's in-memory cache and then to whatever was persisted from a previous session — so the server always receives a known email when one exists anywhere, not just on the first call ever made. `UserService.SaveAppleAuthInfo` applies the same blank-means-keep-cached rule a second time when persisting, as defense-in-depth.
- **"Already linked elsewhere" uses one consistent contract for both ops**, unlike Google's historical 409-for-link/200-for-login split. Both `link_apple` and `login_apple_v2` signal this via HTTP 200 with `data.code == "APPLE_ACCOUNT_ALREADY_LINKED"` — chosen specifically to avoid `ServerApiCall.ParseResponseWithStatus`'s shared 409 branch, which hardcodes Google-specific error text and is used by several unrelated endpoints.

Same `SafeRunAsync` + Crashlytics reporting shape as `GoogleLoginService` (see `google_account_auth.md` and `Assets/docs/firebase_error_reporting.md`): any exception caught by `SafeRunAsync` is reported via `FirebaseReporter.ReportClientError()` tagged `AppleLoginService.<operation>`. Apple's one extra catch site is `GetAppleCredentials`' JSON parse of the native bridge's callback string, which has no Google equivalent (Google's SDK returns a typed `GoogleSignInUser`, not raw JSON) — reported as `AppleLoginService.GetAppleCredentials`.

---

## Native bridge

`AppleSignInPlugin.mm` exposes one `extern "C"` function, `_spiro_apple_sign_in(callback)`, wrapping `ASAuthorizationController`'s interactive request. The callback fires exactly once with a JSON string: `{"success", "userId", "email"?, "fullName"?, "identityToken", "authorizationCode"?, "errorCode"?}`. `AppleLoginService`'s nested `IosAppleSignInBridge` (compiled only under `UNITY_IOS && !UNITY_EDITOR`) consumes it via `[DllImport("__Internal")]` + `[MonoPInvokeCallback]` + a static `TaskCompletionSource<string>`, the same pattern `IosFitnessPlugin.cs` uses for HealthKit — no `UnitySendMessage` anywhere, consistent with this project's other hand-rolled `.mm` plugins. `_spiro_apple_sign_in` is awaited directly with **no timeout**. It used to be wrapped in a 15s `Task.WhenAny` guard, but that clock started the instant the system sheet appeared, so any user who spent longer than 15s in it (adding a new Apple ID, 2FA, the consent screen) was failed with "Sign-in timed out" and had valid credentials discarded — made worse by `AppleSignInPlugin.mm` calling `UnityPause(true)` before `performRequests`, which meant the timeout continuation couldn't run until Unity resumed, surfacing the error exactly as the user returned to the game from a *successful* sign-in. Awaiting directly can't hang: `ASAuthorizationController` always resolves through `didCompleteWithAuthorization` or `didCompleteWithError` (cancel included), and both invoke the callback. Note this also means `_isSigningIn` now stays `true` for the full lifetime of the sheet, so a second tap can't start a competing request that would race the shared static `TaskCompletionSource`.

In the Unity Editor, `GetAppleCredentials` returns a fake `(appleId, email, identityToken)` triple instantly (no native call at all) so a real server round-trip can still be exercised without a device — mirrors Google's editor fake exactly. The values come from `EditorService` (`Assets/_Project/Scripts/Shared/EditorService.cs`), backed by PlayerPrefs and editable via **Tools ▸ Login ▸ Edit Editor Test Accounts** (`Assets/_Project/Scripts/Editor/Login/EditorTestAccountWindow.cs`) — see `google_account_auth.md`'s "Editor testing" section for the shared-token detail. If any field is empty, `GetAppleCredentials` logs an error naming that menu path instead of silently returning blank credentials to the server.

---

## Account Deletion Flow

```
SettingSceneManager.OnDeleteAccount
  → ShowDeletionWarning → ProceedToDeletionConfirm
  → ShowConfirmDeletion → ExecuteAccountDeletion
       → branches on UserService.IsAppleLinked() vs IsGoogleLinked()
       → AuthManager.UnlinkApple (or UnlinkGoogle)
            → AppleLoginService.UnlinkAppleAsync
                 → UserService.GetAppleId() / GetAppleEmail() / GetAppleIdentityToken()  (no native round-trip)
                      → any missing → fail locally, no network call
                 → ServerApiCall.AppleApi("unlink", appleId, email, identityToken)
                 → UserService.ClearAppleAuthInfo()  (no native "sign out" call exists)
       → success → HandleDeletionResult(true) → ShowBeingDeletedNotification → AuthManager.Kick(isDeleted: true)
       → failure → HandleDeletionResult(false) → error notification
```

A user with both Google and Apple linked simultaneously is out of scope today — `ExecuteAccountDeletion` checks Apple first as an arbitrary (harmless) precedence if that ever happens.

---

## Server contract (client-side expectations)

`POST /api/link_apple`, `/login_apple_v2`, `/force_login_apple`, `/un_link_apple` — body `{ apple_id, email, identity_token, full_name }` (`email`/`full_name` may be absent on any call after the first for a given Apple ID — the server must not treat a missing value as invalid if it already has one on file for that `apple_id`). Headers identical to every other endpoint (`x-username`/`x-secret`/`x-signature`, HMAC over `deviceId+username+timestamp+body`) — unrelated to Apple's own token. Response `{ success, data: { guest_name?, client_secret?, user_name?, code? } }` on HTTP 200, or `{ success:false, error:{code,message} }` for hard failures. See `ServerApiCall.GetAppleOperationConfig` for exactly which secret (`clientSecret` vs `RegisterSecret`) signs each operation.
