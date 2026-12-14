# Android release hardening — R8 obfuscation + teardown watchdog

Two independent changes that both exist to satisfy Google Play policy thresholds. They share this
doc because they ship together and are verified in the same release build.

| Play Console complaint | Threshold | Lever |
|---|---|---|
| App optimization ▸ Obfuscation was **21%** | under 25% affects visibility / publishing | R8 minification (below) |
| User-perceived **ANR rate** over budget | 0.47% of DAU | `SpiroActivity` teardown watchdog (below) |

---

## 1. R8 obfuscation

### Settings (Player Settings ▸ Publishing Settings)

| Setting | Value | `ProjectSettings.asset` key |
|---|---|---|
| Minify ▸ Release | **on** | `AndroidMinifyRelease: 1` |
| Minify ▸ Debug | off | `AndroidMinifyDebug: 0` |
| Custom Proguard File | **on** | `useCustomProguardFile: 1` |

`useCustomProguardFile` makes Unity substitute the `**USER_PROGUARD**` token in
`Assets/Plugins/Android/mainTemplate.gradle` (on the `consumerProguardFiles 'proguard-unity.txt'`
line) with our rules file. **If that token is ever deleted from the custom template, the checkbox
silently does nothing.**

Because `AndroidMinifyDebug` is off, **a Development Build is never minified** — R8 problems can
only be found in a non-development release build.

### The rules file

`Assets/Plugins/Android/proguard-user.txt`, applied on top of Unity's generated
`proguard-unity.txt`. Its own header documents each rule; the principle behind all of them:

> R8 only sees compile-time references. Anything reached **by name** is invisible to it — C#
> `AndroidJavaClass`/`AndroidJavaObject`/`AndroidJavaProxy` strings, JNI `FindClass` from a plugin
> `.so`, and `Class.forName` inside a library that ships no consumer rules. All three fail
> **silently at build time** and throw `ClassNotFoundException` / `NoSuchMethodError` on device.

So: **a green build proves nothing.** Every keep rule has to be verified by running the feature.

Libraries that ship their own consumer rules inside the AAR need nothing from us (Firebase,
AppLovin, IronSource/LevelPlay, Unity Ads, AppsFlyer, GMA, play-services, androidx, billing,
kotlin). The ones that ship **none** — and
therefore must be listed by hand — are Google Sign-In, ByteBrew and Flurry-unity.

### When adding a dependency or a new C# → Java call

Add a keep rule if the class is reached by name. Two names are referenced from C# but deliberately
**not** kept, because their dependency is not currently in `mainTemplate.gradle` — add rules if
either is ever restored:

- `com.google.android.gms.games.snapshot.SnapshotMetadataChange$Builder` (play-services-games)
- `com.google.ads.mediation.inmobi.InMobiConsent` (InMobi adapter)

### Stack traces

- `-keepattributes SourceFile,LineNumberTable` + `-renamesourcefileattribute SourceFile` are what
  let **Play Console** deobfuscate vitals automatically — AGP embeds `mapping.txt` in the AAB.
- **Firebase Crashlytics is a separate pipeline** and the `com.google.firebase.crashlytics` Gradle
  plugin is *not* applied in `baseProjectTemplate.gradle`, so no mapping is uploaded to Crashlytics.
  Our own code is kept unobfuscated (`network.spiro.**`), so our frames stay
  readable; third-party frames will show as `a.b.c`. **Archive `mapping.txt` with every release
  build** until that plugin is added.

---

## 2. Teardown watchdog (`SpiroActivity.onDestroy`)

Unity's teardown can block the main thread. While it is blocked, everything else in the process
(Firebase scheduler, services, input dispatch) is blocked too, which is an ANR. The watchdog arms a
daemon thread at the top of `onDestroy` and hard-kills the process if teardown has not returned in
time.

Three details that must not be "simplified" away — the code comments carry the full reasoning:

1. **`Runtime.halt(0)`, never `System.exit()`/`exitProcess()`.** `exit()` runs every registered JVM
   shutdown hook on the calling thread first (Firebase, OkHttp and coroutines each register one); a
   hook that touches a lock the frozen main thread holds would block the watchdog itself, and then
   nothing gets killed at all. `halt()` skips hooks and cannot block.
2. **The `@Volatile _teardownFinished` re-check after waking.** `interrupt()` only throws if the
   thread is still parked in `sleep()`; without the re-check, a teardown that completed a
   millisecond too late would still be hard-killed.
3. **The 4s threshold.** Play counts only `Input dispatching timed out` towards the *user-perceived*
   ANR rate, and that timer fires 5s after an unconsumed tap. The original 8s killed the process
   *after* the ANR had already been recorded — it shortened the freeze without moving the metric.
   4s lands under the window. Service/broadcast ANRs (10–20s timers) are covered a fortiori.

Cutting to 4s is safe because state is already durable by then: `SaveManagerLifecycle`
`OnApplicationPause(true)` → `SaveManager.FlushImmediate()` (synchronous), plus Unity's PlayerPrefs
flush, both run at `onPause`, which Android always delivers before `onDestroy`. Halting mid-teardown
only loses the redundant `OnApplicationQuit` flush.

`onDestroy` is not reached on configuration changes — the merged manifest gives `SpiroActivity`
`configChanges=0x40003fff` and portrait-locked orientation — so the watchdog only ever arms on a
genuine exit. `MusicForegroundService` returns `START_NOT_STICKY`, so a halt causes no service
restart.

### Blind spot

`halt()` leaves no ANR trace and no crash record, so a process killed here is invisible in both
Crashlytics and Play vitals — you cannot tell how often it fires. To measure it, write a
SharedPreferences flag with `commit()` (not `apply()`) immediately before the halt and report it on
the next launch.

### This is a mitigation, not a diagnosis

Nothing in the repo establishes that stalled teardown is actually the top user-perceived ANR
cluster. Before spending more time here, read **Play Console ▸ Android vitals ▸ ANRs**, filtered to
*user-perceived*, and check the main-thread stack of the top clusters. In Unity games these more
often sit on cold start / `onResume` / returning from a fullscreen ad than on exit.

---

## Verification checklist for the next release build

- [ ] Build a **non-development** release build (development builds are not minified).
- [ ] Expect the first R8 run to fail with AGP's `Missing class ...` errors; paste the generated
      `missing_rules.txt` `-dontwarn` lines into `proguard-user.txt`.
- [ ] On device, exercise every by-name bridge: Google Sign-In (login / force-login / link /
      unlink), AppLovin ads incl. native ads, Health Connect + step counter, IAP, ByteBrew,
      the in-game debug console, media buttons.
- [ ] Archive `mapping.txt` alongside the AAB.
- [ ] After rollout, re-check Play Console ▸ App optimization ▸ Obfuscation (target: >25%) and
      Android vitals ▸ ANRs (user-perceived, target: <0.47%).
