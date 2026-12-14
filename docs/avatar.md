# Avatar System

Customizable player avatar built from stacked sprite layers. Users pick a part
(body, emotion, hair, glasses, beard, hat, background), choose an option sprite
and/or a color, and the result is saved locally and pushed to the server.

## Parts

The `Part` enum (`PopupAvatar.cs`) lists the customizable slots:

`Body, Emotion, HairStyle, Glasses, Beard, Hat, Background`

Each part can have:
- **Options** – selectable sprites (e.g. different hairstyles). Configured in
  `AvatarConfig`.
- **Colors** – a palette of hex colors that tint the part.

`Background` has **both** an option sprite (`background` index) **and** a color
(`backgroundColor` tint). Its option thumbnails are wide landscape images, so the
picker spawns them in a **larger 2-column grid** (cell `450×280`) instead of the
normal square 3-column grid (cell `280×280`) — see
[Option grid layout](#option-grid-layout--applyoptiongridlayout). Background
options are premium-gated by `freeIds` like any other part.

## Data Model — `UserAvatarData`

A serializable struct (`UserAvatarData.cs`) holding the current selection:

- Option indices: `body, glasses, beard, emotion, hair, hat, background`
- Colors (hex strings): `clothesColor, skinColor, beardColor, hairColor,
  hatColor, glassesColor, backgroundColor`

Defaults live in `UserAvatarData.AvatarConstants`. `backgroundColor` defaults to
`#F2F2F2`.

### Server string format

`ParseFromServer()` decodes the dash-joined server string. Field order (index):

```
0 body · 1 glasses · 2 beard · 3 emotion · 4 hair · 5 hat ·
6 clothesColor · 7 skinColor · 8 beardColor · 9 hairColor · 10 hatColor ·
11 glassesColor · 12 backgroundColor · 13 eyeColor · 14 background
```

`background` (the background-image index) is appended **last (index 14)** to stay
backward-compatible: older server strings that omit it decode to `0` (`SafeInt`).
The server's `push_avatar` payload also carries a `background` field.

The same format string is referenced by `LeaderboardTypes.cs` for leaderboard
avatars.

## Config — `AvatarConfig` (ScriptableObject)

Maps each `Part` to an `AvatarData` entry containing its `colorSection` /
`optionSection` labels, tab icon, `colors[]`, `options[]` (selector sprites),
`displays[]` (rendered sprites) and `freeIds`. Look up via `GetColors(part)`,
`GetOptions(part)`, `GetDisplay(part, index)`, etc.

The asset lives at **`Resources/AvatarConfig.asset`** so both the popup (via a
serialized reference) and `AvatarManager` (via `Resources.Load`, mirroring
`AchievementManager`/`AchievementConfig`) can reach it.

### Premium-locked options — `freeIds` / `IsFreeOption`

`freeIds` is a dash-separated list of the option indices that are free for a part
(e.g. `"0-1-2"`); any option **not** listed is premium-locked. An empty/unset
`freeIds` means the part isn't gated at all (every option free). `IsFreeOption(part, index)`
encodes this.

- **In the picker** (`PopupAvatar.PopulateOptions`): an option is shown locked
  (locked icon; tap routes to the Subscription popup) only when the user has **no**
  subscription benefit **and** the option isn't free —
  `!SubscriptionService.HasBenefit() && !config.IsFreeOption(part, i)`. A premium
  user (`HasBenefit()`) sees everything unlocked.
- **On load** (`AvatarManager`, see below): stored/received option indices that are
  premium-locked for a non-benefit user are snapped back to the free default
  (index `0`), so a lapsed subscription can't leave a locked option equipped.

## Rendering — `AvatarRenderer`

Stacks child `Image` layers and tints each by its color. `SetAvatarData(data)`
assigns every layer's sprite + color, including the `background` layer: its sprite
comes from `GetDisplay(Part.Background, data.background)`. Its color depends on the
selected index:

- **index 0** (the default plain color-fill background) → tinted by
  `data.backgroundColor`.
- **index ≥ 1** (a real background image) → `Color.white`, so the image renders
  untinted and keeps its own colors.

(`AvatarConfig.GetDisplay` is bounds-safe and returns `null` for an out-of-range
index rather than throwing.)

`AutoRefreshOnAvatarChanged` (default true) subscribes to
`AvatarManager.OnAvatarChanged` and re-renders on save. The live-preview
renderer inside `PopupAvatar` sets this to `false` so it only reacts to direct
`SetAvatarData()` calls during editing.

## Editing UI — `PopupAvatar`

Flow per part tab (`SelectPartTab`):
1. Update selected tab highlight.
2. Populate the color palette (`PopulateColors`); selecting a color writes it
   back into `_current` via `SetSelectedColor` and refreshes the preview.
3. Populate options **only if the part has options** — `PopulateOptions` first
   calls `ApplyOptionGridLayout(part)` (below), then spawns a `PartOptionItem` per
   option. Parts with no configured options hide the option section.

Selecting a color for `Background` sets `_current.backgroundColor` and selecting a
background thumbnail sets `_current.background`; both refresh the preview
`AvatarRenderer` immediately.

On close, `AvatarManager.SetData(_current)` persists and pushes.

### Option grid layout — `ApplyOptionGridLayout`

The option `GridLayoutGroup` is reconfigured at runtime every time options are
populated, because the prefab only stores one set of values:

- **Background**: cell `450×280`, `FixedColumnCount` = **2** (wide landscape
  thumbnails).
- **All other parts**: cell `280×280`, `FixedColumnCount` = **3**.

Values are reapplied on every `PopulateOptions` call so leaving the Background tab
restores the normal grid. The dimensions are constants in `PopupAvatar`
(`BackgroundOptionCell/Columns`, `NormalOptionCell/Columns`). If you change the
prefab's cell size, update these constants to match.

The current username is shown in `nameText` (`RefreshName`, called on `OnEnable`).
The edit-name button (`editNameButton`) opens the shared change-username popup via
`PopupManager.ShowChangeUsername(RefreshName)` — the popup validates + submits the
new name itself (`ChangeUsernamePopup` → `ServerApiCall.ChangeName`) and invokes the
`onChanged` callback afterward so `PopupAvatar` re-reads and re-displays the name.

`RefreshName` also calls `PositionEditButton`, which keeps the `buttonEdit` rect
beside the name: it `ForceMeshUpdate`s the text, reads the rendered `textBounds`
right edge, and moves the button's world X to `rightEdge + editButtonGap +
half button width` (vertical position untouched). Reading the actual rendered
bounds makes it alignment-agnostic, so the button follows however long the
(truncated) name is. `editButtonGap` is a serialized field (default `24`).

### Option-thumbnail tinting — `GetOptionColor` / `PartOptionItem.SetColor`

Each option thumbnail in the picker is a `PartOptionItem`; its `SetColor(hex)`
tints the thumbnail sprite so the preview swatch reflects the currently selected
color. `PopupAvatar.GetOptionColor()` decides which parts get tinted:

- **Tinted** (returns the selected color): `Body`, `HairStyle`, `Glasses`,
  `Beard`, `Hat` — every option thumbnail.
- **Background**: only the **default option (index 0)** — the plain color-fill
  background — is tinted by the chosen background color; the real
  background-image thumbnails (index ≥ 1) keep their natural color.
  `GetOptionColor(optionIndex)` takes the index for this reason.
- **Not tinted** (returns `null`, thumbnails stay the default sprite color):
  `Emotion`.

When a color is picked, `SetSelectedColor` re-applies `GetOptionColor(i)` to every
`PartOptionItem` so the affected thumbnails re-tint live. A part only shows a color row —
and therefore only tints — if its `AvatarConfig` entry has a non-empty `colors[]`
palette.

**Background color also clears the background image:** when the user taps a
background color, the `OnSelectColor` callback additionally calls
`SetSelectedOption(0)`, snapping `_current.background` back to the default index
`0` so the chosen solid color shows through cleanly. This runs only on an actual
tap (not on tab-open init), so an already-equipped background isn't wiped when the
Background tab is first shown.

## Persistence & Server Sync — `AvatarManager`

Singleton (DontDestroyOnLoad). Stores avatar in `PlayerPrefs` via `SaveManager`
keys (`KEY_AVATAR_*`, including `KEY_AVATAR_BACKGROUND_COLOR`).

- `SetData(data)` → save to prefs, fire `OnAvatarChanged`, push to server.
- `PushToServerAsync()` → sends all option indices and colors (including
  `backgroundColor`) to the `push_avatar` endpoint. Skips silently if
  unauthenticated.
- `ApplyServerData(data)` → applies avatar pulled from the server (via
  `ServerBackup.LoadAvatarAsync` → `ParseFromServer`). Normally does **not**
  re-push, but if the sanitize below changed anything it pushes the corrected
  avatar back.

### Locked-option sanitize on load — `SanitizeLockedOptions`

Both load paths (`LoadFromPrefs` for internal data, `ApplyServerData` for server
data) run `SanitizeLockedOptions(ref data)` before saving: for each option-index
part (`Body, Emotion, HairStyle, Glasses, Beard, Hat, Background` — colors aren't
gated), if the stored index isn't free (`!IsFreeOption`) and the user has no
benefit, it's reset to `0`. When anything changed, the corrected avatar is
saved locally and pushed to the server (flagged pending so an unauthenticated
boot retries on login).

Benefit here is resolved by `HasSubscriptionBenefit()`, which prefers
`SubscriptionService` but **falls back to the persisted `UserService` flags**
(`GetHasActiveSubs`/`GetIsPremium`). This matters because the internal load runs
at boot *before* `SubscriptionService` exists — treating a premium user as free
there would wrongly wipe their options and push that loss to the server.

## Key Files

| File | Role |
|---|---|
| `Home/PopupAvatar.cs` | Editing UI, part/color/option selection |
| `Script/PartOptionItem.cs` | Option thumbnail cell + `SetColor` tinting |
| `Home/AvatarRenderer.cs` | Renders stacked sprite layers |
| `Home/UserAvatarData.cs` | Data struct, defaults, server parse |
| `Home/AvatarManager.cs` | Persistence + server push/pull |
| `Script/AvatarConfig.cs` | Per-part sprites, colors, labels, `freeIds`/`IsFreeOption` |
| `Resources/AvatarConfig.asset` | The config asset (in Resources so `AvatarManager` can `Resources.Load` it) |
| `Shared/SaveManager.cs` | PlayerPrefs keys |