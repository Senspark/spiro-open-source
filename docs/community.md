# Community (profiles, friend suggestions, follow)

## Overview

"Community" lets users view each other's profiles and follow/unfollow one another. Everything
is keyed by **`guest_name`** — the server-side identity that every account has (see
`UserService`), not the editable display name `user_name`.

Server endpoints (all `POST`, all signed with the current user's `client_secret` like every
other authenticated call — see `ServerApiCall.GetHeaders`):

| Endpoint | Client method | Body | Response `data` |
|---|---|---|---|
| `/api/community/friend_profile` | `ServerApiCall.GetUserProfile(guestName)` | `{target_guest_name}` | `UserProfileResult` |
| `/api/community/find_friend` | `ServerApiCall.FindFriend()` | `{}` | `FindFriendResult` |
| `/api/community/add_friend` | `ServerApiCall.FollowUser(guestName, FollowAction.Follow)` | `{target_guest_name}` | `FollowResult` |
| `/api/community/remove_friend` | `ServerApiCall.FollowUser(guestName, FollowAction.Unfollow)` | `{target_guest_name}` | `FollowResult` |
| `/api/community/follow_data` | `ServerApiCall.GetFollowData(myProfile, targetGuestName, followingCursor, followerCursor)` | `FollowDataRequest` | `FollowDataResult` |

DTOs live next to the other server DTOs at the top of `Shared/ServerApiCall.cs` (Newtonsoft,
`[JsonProperty]` snake_case → PascalCase).

## ProfileScene: own vs. someone else's profile

`ProfileScene.prefab` / `Home/PopupProfile.cs` is a single prefab with two modes, chosen on
every `OnEnable` from `GameNavigationService.ProfileSceneTargetGuestName`:

```csharp
GameNavigationService.Instance.GoToOwnProfile();          // target = null
GameNavigationService.Instance.GoToUserProfile(guestName); // target = guestName
```

This is the same "set state, then NavigateTo" pattern as `GoToDecorLandscape`. All existing
entry points (`ButtonHandler.NavigateToProfileScene`, `PopupAvatar.HandleClose`) go through
`GoToOwnProfile()`.

### Back navigation: the community back stack

`ScenePrefabNavigator` only remembers one previous scene, and the community screens can chain
indefinitely (`Profile(A) → FollowScene(A) → Profile(B) → FollowScene(B) → …`), so
`GameNavigationService` keeps its own back stack for the community scenes —
`ProfileScene`, `FindFriendScene`, `FindFriendSeeAllScene`, `FollowScene`, `AchievementScene`
(`Shared/NavigationStack.cs`, pure C#, `NavigationStackTests` in EditMode):

- Every forward call — `GoToUserProfile`, `GoToFindFriend`, `GoToFindFriendSeeAll`,
  `GoToFollowList`, `GoToAchievementScene` — first **pushes the screen it is leaving** together with a closure that
  restores that screen's nav state (`ProfileSceneTargetGuestName`; `FollowSceneProfile` +
  `FollowSceneTab`; nothing for FindFriendScene or FindFriendSeeAllScene — the see-all list is a
  single global that the screen edits in place, so a snapshot would undo those edits), then sets the new
  state and navigates. Leaving from a non-community scene (Home, a tab…) pushes nothing — that
  is the flow's root.
- `GoBackInStack()` pops one entry, runs its restore closure and `LoadScene`s it. With an empty
  stack it goes Home.
- `GoToOwnProfile()` clears the stack (it is the root: back from your own profile is Home), and
  so does any `OnSceneChanged` to a non-community scene (Home, a tab, gameplay, AvatarScene…), so re-entering later never pops a stale screen.
- Depth is capped at `NavigationStack.MaxDepth` (32) by dropping the oldest entry.
- **The stack restores *which* user/tab/list to show, not the loaded data.** ProfileScene and
  FollowScene re-fetch (`friend_profile`, `follow_data`) on every re-enable, so a screen you
  return to is always fresh (a follow/unfollow made deeper in the chain is reflected) at the
  cost of one request and a brief placeholder. FindFriend / FindFriendSeeAll re-render from
  their cache. Scroll position is not restored.
- FollowScene calls `GameNavigationService.SetFollowSceneTab` on every tab switch, so the
  snapshot taken when leaving (tap a row → their profile) carries the tab the player was on,
  not the one the screen was opened with.

Back buttons all route through `GoBackInStack`:

| Screen | Back button |
|---|---|
| ProfileScene | `PopupProfile.ApplyBackButton` forces `ButtonHandler.NavigateBackInStack` on every `Refresh` (prefab value irrelevant) |
| AchievementScene | `AchievementSceneManager.backButton` forced to `NavigateBackInStack` on every enable — returns to the profile (own or someone else's) it was opened from |
| FindFriendScene / FindFriendSeeAllScene / FollowScene | `ButtonHandler` in the prefab — use `NavigateBackInStack`. The scene-named `NavigateBackToProfileScene` / `NavigateBackToFindFriendScene` / `NavigateBackToFindFriendSeeAllScene` do the same pop and only add a warning when the stack top is not that scene (kept for prefabs that already serialise them; enum positions are serialised, never reorder) |

Example: `Home → Profile(own) → FollowScene(own) → Profile(A) → FollowScene(A) → Profile(B)`, then
back ×5 returns through `FollowScene(A)`, `Profile(A)`, `FollowScene(own)`, `Profile(own)` and
finally Home — each screen on the exact user / tab / list it was left on.

FindFriend re-renders from its static cache on re-enable (no extra server call).

| | Own profile | Other user |
|---|---|---|
| Data source | live singletons (`AvatarManager`, `UserService`, `MeditationManager`, `AchievementManager`) for avatar/name/stats/achievements, plus `GetUserProfile(ownGuestName)` for follow counts | `GetUserProfile()` fetched inside `PopupProfile` on every enable |
| Name | `UserService.GetUserName()` | `profile.UserName` |
| Avatar | `AvatarManager` | `profile.Avatar` via `UserAvatarData.ParseFromServer` (`SetAvatarFromServer`); default avatar while loading / if empty |
| Stats | as before | `profile.Overview`; `"-"` placeholders while loading / if missing |
| Achievements | `AchievementManager`, interactive (claim) | `profile.Achievement` via `ViewedAchievements`, **read-only** (info popup opens, no claim / "new" badge); section hidden while loading. Achievements button opens AchievementScene on the same data. See `docs/achievement.md` → "Viewing another user's achievements" |
| Session count | `profile.Session` (`RefreshOwnServerStats`) | `profile.Session` (`RefreshFollowInfo`) |
| Follower / Following counts | `"-"` until `friend_profile` (own `guest_name`) responds, then `profile.Follower` / `profile.Following` (`RefreshOwnServerStats`) | `profile.Follower` / `profile.Following` |
| Follower preview (`followerList` avatars + `nameOfFollowList`) | first `followerList.Count` followers from `follow_data`, both modes — see below | same |
| VIP badge (`vipObj`) | `SubscriptionService.HasBenefit()` on every `Refresh`, kept live via `SubscriptionService.OnSubscriptionChanged` while the scene is open | hidden while loading, then `profile.HaveBenefit` (`have_benefit`, `false` when not sent) |
| Edit avatar (`AvatarButton` + `EditIcon`) | enabled | `ButtonHandler.enabled = false`, icon hidden |
| Follow-side buttons | Add Friend only | Follow if `!IsFollowing`, Unfollow if `IsFollowing`; all hidden while loading |
| `EventKey.RefreshAchievement` | re-renders | ignored |

Fetching happens in `PopupProfile` rather than at the tap site so every entry point is a
one-liner and counts are fresh after back-navigation. Both modes go through
`FetchAndShowUserProfileAsync(viewedGuestName)` — `null` means own profile and the current
user's `guest_name` is sent as `target_guest_name`. The async fetch guards
`!isActiveAndEnabled || _viewedGuestName != viewedGuestName` so a late response for a user the
player has already left never overwrites the screen. On the own profile only the follow counts
and session count are taken from the response.

**Follower preview.** Once `friend_profile` lands (either mode), `PopupProfile` fires a second
request, `FollowDataLoader.LoadAsync(targetGuestName)` (`follow_data`, first page), and
`ShowFollowerPreview` fills the first `followerList.Count` (3 in the prefab) `AvatarRenderer`
slots from `Follower` in server order plus `nameOfFollowList` = `LocalizationService.Format(
"names_is_following", "A, B, C")` → "A, B, C is following" (names joined with `", "`,
`user_name` falling back to `guest_name`, truncated with `Helpers.TruncateName`; the key lives
in all 12 language JSONs + `Test/localization.csv`). With 0 < n < 3 followers the surplus slots are hidden; with zero
followers the wrapper `followerObject` (slots + text) is hidden, and it is hidden again at the
start of every `Refresh` until the response arrives. The same `_viewedGuestName` guard drops a late response. There is
deliberately **no cache**: Profile → Follower count → FollowScene costs two `follow_data`
requests a few seconds apart, accepted so every open reflects the latest server state.
`FollowDataLoader` (`Shared/FollowDataLoader.cs`) is stateless — it only derives
`my_profile` from `guestName == UserService.GetGuestName()` and calls
`ServerApiCall.GetFollowData`, so PopupProfile and FollowerScene share that detection.

**Pending decision (`TODO(profile-error)`):** what to show when `GetUserProfile` fails — inline
error state vs. toast + `NavigateBack`. Until decided, the loading placeholders stay and the
error is only logged.

## Friend suggestions (`find_friend`)

- Body is always the literal `"{}"`; the caller is identified by headers.
- Returns up to 50 users (`FindFriendResult.FindFriendMaxUsers`, informational only) in
  **server ranking order**. There is no pagination — "load more" means calling again and
  replacing the list. The client must never re-sort; the server may change the ranking without
  a client update.
- `Users` is normalised to a non-null list, so an empty list is the empty state (UI must show
  one — never a blank screen).
- Each entry is a `FindFriendUser` (`user_name`, `guest_name`, `avatar`, `mutual_friends`,
  `is_following`, `is_follow_me`) — a slimmer DTO than `friend_profile`'s `UserProfileResult`
  (no follow counts or `session`), but it does carry `avatar` so rows render without a
  second request.

### Client cache (`FindFriendCache`)

`Home/FindFriend/FindFriendCache.cs` (static, pure C#, `FindFriendCacheTests` in EditMode) is
the **single owner** of the last successful `FindFriendResult`, shared by FindFriendScene and
FindFriendSeeAllScene:

| Member | Used by |
|---|---|
| `Set(result)` | `PopupFindFriend.LoadSuggestionsAsync` after a successful `find_friend` (copies `Users`, normalised non-null) |
| `HasResult` / `Users` / `Result` | both screens on `OnEnable` |
| `SetFollowing(guestName, bool)` | `FriendItem` (follow / unfollow confirmed), `FindFriendSeeAll.OnRowFollowConfirmed` and `FollowerItem.ToggleFollowAsync` (follow / unfollow confirmed on FollowerScene, so a failed-fetch fallback render on FindFriendScene — and the see-all list before its own refetch answers — doesn't keep suggesting a user followed there) — returns the new user object; no-op when the user is not cached |
| `SetFollowing(guestName, bool)` (optimistic) | `PopupProfile.ToggleFollowAsync` — written before the `FollowUser` request so FindFriendScene drops (or, on unfollow, restores) that user even if the player goes back before the server answers; rolled back to the pre-tap confirmed state if the request fails, even after leaving the profile. No-op when the user is not cached |
| `Remove(guestName)` | `FindFriendSeeAll.DismissUser` (row's Remove button) |
| `CloneWithFollowing(user, bool)` | the row-level optimistic copy in `FriendSeeAllItem` |
| `Clear()` | nothing yet — see below |

Every edit builds a new `FindFriendResult` / list; nothing already handed out is mutated.
FindFriendScene **owns fetching**: `PopupFindFriend.OnEnable` calls `ServerApiCall.FindFriend()`
on every visit (opened from PopupProfile's Add Friend, or returned to through the community back
stack) and writes the result to `FindFriendCache`, so the list is always fresh — e.g. after every
suggestion was removed / followed on the see-all screen, coming back refills instead of showing a
blank list. FindFriendSeeAllScene also fetches on its own `OnEnable`; both just render the shared
cache otherwise. On a **failed** fetch the last cached list is rendered (via `RenderSuggestions`)
so the screen is never blank when a result exists; with nothing cached the slots stay hidden and
the error is logged (`TODO(findfriend-error)` — same pending decision as `TODO(profile-error)`).
The cache is in-memory only, never expires on its own, and is **not invalidated on logout yet** —
it lives until the process ends (`Clear()` exists for when a logout hook is wired).

On every `OnEnable` the optional `scrollRect` is stopped and reset to the top-left
(`normalizedPosition = (0, 1)`), and all `listFriendItems` slots are deactivated first; the first N users are
then bound via `FriendItem.Bind(FindFriendUser)`, which re-activates the slot it fills. The
optional `emptyState` object is shown when `Users` is empty.
`FriendItem` shows `user_name` (falling back to `guest_name`) and the `mutual_friends_count`
localized string, and renders `avatar` the same way `PopupProfile` does (default look when
the server returns null). Tapping the avatar (`btnAvatar`) calls
`GameNavigationService.GoToUserProfile(user.guest_name)`, which opens `ProfileScene` on that
user (ignored when no user is bound or `guest_name` is empty).

`FriendItem` has one way to leave the list — `btnDelete` → `PopupFindFriend.OnRemoveFriendItem`
→ `DismissItem` (hide the row, push it to the bottom of the hierarchy and of `listFriendItems`
so the others close the gap) — and an in-place **Follow ⇄ Following** toggle that keeps the row:

- `btnDelete` → `PopupFindFriend.OnRemoveFriendItem` — purely local, nothing is sent.
- `btnFollow` / `btnFollowing` → `FriendItem.ToggleFollowAsync(Follow | Unfollow)` →
  `ServerApiCall.FollowUser(guest_name, action)`; on success the new state is written to
  `FindFriendCache.SetFollowing` (and the bound `User` via `CloneWithFollowing`, so the see-all
  list and a later re-render here stay in sync) and `RefreshFollowState` swaps the two buttons:
  `btnFollow` shows when not following, `btnFollowing` when following. The row is **not** dropped
  or refilled — a followed user stays visible as Following, and tapping Following unfollows and
  flips back to Follow. Like the see-all row this is **not optimistic** (the buttons only swap
  once the server confirms); both buttons are disabled (`interactable = false`) while the request
  is in flight and re-enabled afterwards (`SetFollowInFlight` guards against a second tap). On
  failure the state is left unchanged and the error is only logged (`TODO(follow-error)`). A late
  response is ignored if the row was hidden or re-bound to a different user meanwhile (`Bind` also
  resets the in-flight flag and seeds the button state from `user.is_following`).

The delete path doesn't touch the static cache, so re-opening the screen renders the dismissed
user again until the process restarts — see the cache note above. The follow state *is* written
to the cache, and `RenderSuggestions` / `PickNextSuggestion` skip already-following users, so a
user followed here is filtered out of the next fetch's render rather than re-shown.

### "See all" (`FindFriendSeeAllScene` / `FindFriendSeeAll`)

`btnSeeAll` on FindFriendScene calls `GameNavigationService.GoToFindFriendSeeAll()`, which
navigates to `FindFriendSeeAllScene` (prefab `Prefabs/Scene/FindFriendSeeAll`, TabBar hidden);
there is no nav state to hand over — both screens read `FindFriendCache`. The tap is ignored
(with a warning) while the first fetch is still in flight or failed. `FindFriendSeeAll.OnEnable`
re-reads the cache every time, so coming back from a profile shows the same (edited) list, and
scrolls back to the top immediately (`ScrollToTop`), before the fetch answers. The
scene's back button is a `ButtonHandler` that pops the community back stack (`NavigateBackInStack`, or the legacy `NavigateBackToFindFriendScene`). Each row's
`btnProfile` calls `GameNavigationService.GoToUserProfile(user.guest_name)` (reading the user
bound at tap time, since rows are recycled); ProfileScene's back button then returns here.

Each row shows `followState` / `unfollowState` from the user's `is_following`. `btnAddFriend`
→ `ToggleFollowAsync(Follow)` → `ServerApiCall.FollowUser(guest_name, Follow)`; `btnUnfriend`
→ `ToggleFollowAsync(Unfollow)` → `remove_friend`. Like `FriendItem` (and unlike
`PopupProfile` / `FollowerItem`) neither is **optimistic**: both buttons are disabled while a
request is in flight and the states only flip once the server confirms; on failure nothing
changes and the error is only logged (`TODO(follow-error)`). A late response is ignored if the
row was recycled to another user. On success the row calls
`FindFriendSeeAll.OnRowFollowConfirmed(updated)`, which writes the state to
`FindFriendCache.SetFollowing` and re-reads `_users` from the cache, so leaving for a profile
and coming back (or popping the back stack) renders the edited list.

**Followed users stay in the list.** The row is not removed on follow — it keeps showing the
`unfollowState` (Unfriend) in place, and tapping `btnUnfriend` flips it straight back to
`followState`. `OnRowFollowConfirmed` only updates the cache and re-reads `_users`, so the list
length is unchanged. A followed user drops out only on the next refetch (`OnEnable`), when the
server stops returning it as a suggestion.

`btnRemoveFriend` (`OnRemoveFriendClicked`) is not wired yet — there is no backend for it.

The list is **virtualised** — no request, no re-sort, and no 50 GameObjects:

- `FindFriendSeeAll.SpawnFriendItem(FindFriendResult)` spawns only
  `RecycledListMath.PoolSize` rows: `ceil(viewport / rowStep) + 2` buffer rows, capped at 15,
  never more than `Users.Count`. The pool only grows; surplus rows are deactivated.
- `content` is sized as if all rows existed (`RecycledListMath.ContentHeight`) and rows are
  positioned by hand at `-index * rowStep` (`rowStep = itemHeight + spacing`; `itemHeight = 0`
  means "read the prefab's RectTransform"). `content` must have no LayoutGroup /
  ContentSizeFitter — any present are disabled in `Awake`, and design-time children are hidden.
- On `ScrollRect.onValueChanged`, `RefreshVisibleRows` computes the window
  `[RecycledListMath.FirstIndex, +poolSize)`; user index `i` always lives in pool slot
  `i % poolSize`, so scrolling one row re-binds exactly one `FriendSeeAllItem` (`Init(user)` +
  move it to index `i`'s slot). `RecycledListMathTests` (EditMode) covers the maths.
- `FriendSeeAllItem.Init` must overwrite every visual, including resetting the avatar to
  `UserAvatarData.Default()` when the new user has none, because rows are reused.

### Localization keys

Static copy on FindFriendScene / ProfileScene follow side uses these keys (all 12 languages in
`Resources/Localization/*.json` + `Test/localization.csv`); set them as `localizationKey` on the
matching `LocalizedText` in the prefab:

| Key | en | Where |
|---|---|---|
| `find_friends` | Find Friends | FindFriendScene title |
| `friend_suggestions` | Friend Suggestions | suggestions header |
| `choose_from_phonebook` | Choose from phonebook | `btnPhoneBook` |
| `search_by_name` | Search by name | `btnSearchByName` |
| `share_invite_link` | Share invite link | `btnShareInviteLink` |
| `see_all` | See All | `btnSeeAll` |
| `no_friend_suggestions` | No suggestions right now | `emptyState` |
| `add_friends` | Add Friends | ProfileScene `btnAddFriend` |
| `follow` / `unfollow` | Follow / Unfollow | `btnFollow` / `btnUnFollow` |
| `following` / `follower` | Following / Follower | count labels |
| `mutual_friends_count` | {0} mutual friend(s) | `FriendItem` (via `FormatPlural`) |

## Weekly progress graph (`WeeklyProgressGraph`)

"Weekly Progress Zenpoint" line graph on ProfileScene, in the Content vertical layout right below
`FollowButton`. `Home/WeeklyProgressGraph.cs` is self-contained and **not referenced by
`PopupProfile`**: delete the object from the prefab and the profile still works; re-add it
(Tools ▸ Profile ▸ Add Weekly Progress Graph To ProfileScene, or an empty object + the component)
and it works again.

- On every `OnEnable` it reads `GameNavigationService.ProfileSceneTargetGuestName`. `null` (own
  profile) → stays hidden, no request.
- Otherwise it fires two requests in parallel: `GetUserProfile` (`friend_profile.weekly_progress`,
  the viewed user's 7 days) and `GetMyDailyZenpoint` (`/community/my_daily_zenpoint`, the player's 7
  days). The viewed profile is therefore fetched twice per open (once by `PopupProfile`).
- Shown when **either** side has data: the viewed user's 7-day total > 0 **or** the player's > 0.
  Hidden only when both totals are 0, when `friend_profile` fails, or on `OnDisable`. If the viewed
  user earned nothing, their line is drawn flat at 0 next to the player's. If only
  `my_daily_zenpoint` fails, the graph shows the viewed user alone (no "You" line/row).
- Day columns use the viewed user's dates; when `weekly_progress` is missing/empty they fall back to
  the player's dates. The other series is aligned by date (`WeeklyProgressMath.AlignTo`, 0 for a
  missing day).
- Layout: 4 grid rows × 7 day columns. Y labels bottom → top: `0`, two evenly spaced values rounded
  to 5 (1 below 15), highest value of both series (`WeeklyProgressMath.AxisLabels`). Each grid line
  and its label sit at `label / max` (`WeeklyProgressMath.AxisRowY`), the same scale as the points, so
  the middle rows can be slightly uneven but a point equal to a label lands on its line. X labels are the
  weekdays of the server's UTC dates (last column = today), via the `mon`…`sun` keys. Own series
  `#D9D9D9`, viewed user `#00FA7D`.
- Legend totals: the sum of each series' plotted 7-day values (`WeeklyProgressMath.Sum` of the
  aligned values), not the users' all-time Zen Point. Each
  total is right-aligned in a fixed `LegendTotalWidth` slot with the coin at a fixed x after it (no
  layout group), so both rows' coins line up vertically whatever the digit count.
- The whole UI is built in code (`UILineGraphic` for the lines, generated circle / rounded-panel
  sprites). Optional inspector overrides: `panelSprite`, `coinSprite` (coin next to the totals,
  hidden when null), `font` (defaults to a sibling TMP font), colors, `preferredHeight`.
- Localization: `weekly_progress_zenpoint` (title), `you`, `mon`…`sun`.

## Follow / unfollow

`FollowUser` never sends two `add_friend`/`remove_friend` requests for the same target in
parallel, because the server may apply parallel requests out of order (tap follow → unfollow
quickly, end up followed). `Shared/FollowRequestCoordinator.cs` enforces this:

- One in-flight request per `guest_name`; different targets run in parallel.
- Taps while a request is running only overwrite the target's *desired* state. When the
  in-flight request completes, **at most one** follow-up is sent, and only if the desired state
  differs from what was last sent (`RapidFollowUnfollow_*` tests).
- Every caller's task completes when the chain settles, with the result of the last request.
  A failure stops the chain and is delivered to all waiters so the UI can roll back.
- Both endpoints are idempotent, so re-sending the current state is harmless.
- `FollowResult.IsFollowing` only echoes the action (add → `true`, remove → `false`); it is
  **not** re-read from the database — treat it as "request succeeded", not as fresh truth.
- Following yourself is rejected locally with `ErrorCodes.InvalidRequestData` before any
  network call; the profile UI already hides Follow/Unfollow on the own profile.
- Single-threaded by design (Unity main thread + `SynchronizationContext`), no locks — same
  assumption as `ServerApiCall._registerTask`.

`INVALID_REQUEST_DATA` (HTTP 400) is surfaced as `ErrorCodes.InvalidRequestData` by
`ParseResponseWithStatus` so callers can treat it separately from generic network errors. The
exact error-body shape is assumed to match `USERNAME_EXISTS` (`{"error":{"code","message"}}`) —
`TODO(backend)` to confirm.

`PopupProfile.ToggleFollowAsync` is the reference UI pattern: it builds a new
`UserProfileResult` with `IsFollowing` flipped and `Follower ±1` (`CloneWithFollowing`, the
source object is never mutated), renders it immediately, then `await`s `FollowUser`. On success
it promotes the rendered state to `_confirmedProfile`; on failure it rolls back to
`_confirmedProfile`. `INVALID_REQUEST_DATA` is logged separately from network errors
(`TODO(profile-ui)` to surface it). A guard on `_viewedGuestName` ignores late responses for a
profile the player already left.

Tests: `Editor/Tests/FollowRequestCoordinatorTests.cs` (EditMode, Window ▸ General ▸ Test
Runner). They clear `SynchronizationContext.Current` in `SetUp` so continuations run inline
and the assertions are deterministic.

## Following / follower lists (`follow_data`)

`FollowerScene` (prefab `Prefabs/Scene/FollowScene`, scene name `FollowScene`, TabBar hidden) is
the consumer. It is opened from ProfileScene: `btnFollowing` / `btnFollower` →
`PopupProfile.OnFollowListClicked(tab)` → `GameNavigationService.GoToFollowList(profile, tab)`,
which stores `FollowSceneProfile` / `FollowSceneTab` (kept, not consumed) and navigates. The
profile handed over is `_ownProfile` (own friend_profile response) or `_viewedProfile`; the tap is
ignored with a warning until that response has landed. `FollowerScene.OnEnable` reads the nav
state and calls `Init(profile, tab)`, which resets to that tab and always fires
`FollowDataLoader.LoadAsync(guestName)` (no `isActiveAndEnabled` gate — Init only runs from
OnEnable). If no `FollowSceneProfile` is set, OnEnable logs a warning and shows nothing. Own
profile (`my_profile = true`) is detected inside `FollowDataLoader`. A `_loadVersion` counter
drops late responses after the screen closed or Init ran again; the result is kept in
`_followData`.

Tabs: `btnFollowing` / `btnFollower` → `OnTabClicked`, which swaps `Button.image.sprite`
(`blueBtnSprite` active, `grayBtnSprite` inactive) and re-spawns from the matching list of
`_followData` (empty while the fetch is in flight). `SpawnFollowerItem(users)` spawns directly —
one `FollowerItem` per user under `content`, rows reused across tab switches and surplus rows
deactivated (no virtualisation: only the first page is shown, load-more is not wired).
`FollowerItem.Init(user, tab, owner)` shows name / `mutual_friends_count` / avatar (reset to
default when none), and picks the row's right-hand side from `tab`: the Following tab shows
`followingObj` (the Follow / Unfollow button group, `btnFollow` / `btnUnfollow` toggled on
`IsFollowing`), the Follower tab shows `followerObj` (the arrow into the profile) instead.
`btnAvatar` → `GoToUserProfile`.

Follow / unfollow on a row (`FollowerItem.ToggleFollowAsync`) follows the same optimistic
pattern as `PopupProfile`: flip the buttons at once, `ServerApiCall.FollowUser` settles it, and a
failure rolls back to the row's `_confirmedProfile`. Two list-specific rules: the response is
applied only if the row still shows the user it was sent for (rows are re-bound on tab switch),
and on success the row calls `FollowerScene.OnRowFollowConfirmed(updated)`, which rebuilds
`_followData` with that user swapped in both lists so re-spawning after a tab switch shows the
confirmed state rather than the stale first-page snapshot.

- `ServerApiCall.GetFollowData(myProfile, targetGuestName = null, followingCursor = null, followerCursor = null)`
  → `ApiResponse<FollowDataResult>`. `myProfile = true` targets the caller (headers) and
  `target_guest_name` is sent as `null`; `myProfile = false` requires `targetGuestName` and is
  rejected locally with `INVALID_REQUEST_DATA` when empty (no request sent).
- Body is `FollowDataRequest` (`my_profile`, `target_guest_name`, `following_cursor`,
  `follower_cursor`); `null` fields are sent as JSON `null`.
- `FollowDataResult` carries one page of **both** lists: `Following` / `Follower`
  (`List<UserProfileResult>` — same DTO as `friend_profile`, fields the endpoint doesn't send
  stay default), `FollowingTotal` / `FollowerTotal`, `HasMoreFollowing` / `HasMoreFollower`,
  `NextFollowingCursor` / `NextFollowerCursor`.
- Cursors are **opaque strings** — never parsed or built client-side. First page = `null`;
  load more = pass back the `Next*Cursor` from the previous result, per list (they page
  independently). A `null` next cursor stays `null` (see `FollowDataModelsTests`).
- Both lists are normalised to non-null (`NormaliseFollowData`), matching `FindFriend()`.
- Errors follow the shared convention: server 400 `INVALID_REQUEST_DATA` → `ApiResponse.Fail`
  with that code and the server message; network/parse failures → `UnknownError` /
  `InvalidResponse`; nothing throws.
- Pagination policy (when to load more, caching, tab state) is deliberately **not** in this
  layer — the future FollowerScene owns it.

## Open questions for backend / QA

- `is_follow_me` semantics vs `is_following` (value was cut off in the API doc).
- Is `guest_name` always present in `find_friend` results, or only for guest accounts?
- Exact JSON of the `INVALID_REQUEST_DATA` error body.
- Should the `find_friend` list be re-fetched after a follow/unfollow, or updated in place?
  (Client currently caches it for the whole session and never re-fetches.)
- `friend_profile` is now called with the caller's own `guest_name` for the own profile's
  follower / following counts — confirm the server accepts that (and what `is_following` /
  `mutual_friends` mean for self).
- `friend_profile.achievement.personalBests` has no `league`, so another user's
  `SeasonRankRecord` always shows the Bronze icon.
