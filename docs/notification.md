# Notification System

## Overview

Scheduled push notifications implemented in `NotificationManager.cs`. Three groups fire at different times to remind users to meditate:

| Group | Count | Time window |
|-------|-------|-------------|
| Group 1 | 10 (one per day, next 10 days) | 6:30–9:00 AM |
| Group 2 | 1 (next day, only when streak > 2) | 6:00–8:30 PM |
| Group 3 | 20 (10 midday + 10 evening, next 10 days) | 12:00–2:00 PM / 5:00–6:30 PM |

## Architecture

```
NotificationManager (singleton)
  ├── com.unity.mobile.notifications (AndroidNotificationCenter / iOSNotificationCenter)
  ├── NotificationStreakTrigger
  ├── NotificationDecorTrigger
  ├── NotificationLeaderboardTrigger
  └── NotificationRewardTrigger
```

## Boot Flow

`LoadingSceneManager` calls `NotificationManager.Initialize()` once at startup:
1. Initializes the `com.unity.mobile.notifications` center (and Android notification channel)
2. Reads `SettingsSaveData.notification` — if off, cancels everything and returns
3. Calls `SetupNotifications()` to schedule fixed-time events when permission is granted

## Permission Flow (Android)

Android only shows the native permission dialog **once**. After the first denial, calling `AskPermission()` again causes the native `PermissionHelper` to force-open the system Settings screen — bad UX.

The fix (in `SetupNotifications()`):
1. Check `CanShowNotification()` — if already granted, proceed.
2. Check `SaveManager.KEY_NOTIF_PERMISSION_ASKED` (int, 0/1).
   - If `0` (never asked): call `AskPermission()`, then save `1` on denial or clear the key on grant.
   - If `1` (already denied once): skip `AskPermission()` entirely → return `false` silently.

This means the native dialog appears at most once. If the user later grants permission via system Settings, `CanShowNotification()` returns `true` and the flag is irrelevant.

## Settings Toggle

`SettingSceneManager.OnNotificationToggle(bool)` calls:
- `NotificationManager.SetupAll()` — re-runs permission check + scheduling when turned ON
- `NotificationManager.DisableNotifications()` — cancels all and clears saved IDs when turned OFF

## Key Storage (`SaveManager` keys)

| Key | Type | Purpose |
|-----|------|---------|
| `KEY_SETTING_NOTIFICATION` | int (0/1) | User's notification on/off toggle |
| `KEY_NOTIF_PERMISSION_ASKED` | int (0/1) | Whether the native permission dialog has been shown once |
| `KEY_NOTIF_GROUP1_IDS` | JSON dict | Group 1 scheduled notification IDs |
| `KEY_NOTIF_GROUP2_ID` | string | Group 2 notification ID |
| `KEY_NOTIF_GROUP3_IDS` | JSON dict | Group 3 scheduled notification IDs |
| `KEY_NOTIF_GROUP1_TEST` | JSON dict | Group 1 debug timestamps |
| `KEY_NOTIF_GROUP2_TEST` | string | Group 2 debug timestamp |
| `KEY_NOTIF_GROUP3_TEST` | JSON dict | Group 3 debug timestamps |
| `KEY_NOTIF_CHEAT_NOW` | string | Cheat: immediate test notification timestamp |
| `KEY_NOTIF_CHEAT_AFTER` | string | Cheat: delayed test notification descriptor |

## Cheat Panel

`CheatManagerApp` exposes three methods for testing without affecting the real groups:
- `CheatSendNow()` — fires notification in 1 second (ID 9001)
- `CheatScheduleAfter(seconds)` — fires after N seconds (ID 9002)
- `CheatCancelAll()` — cancels cheat IDs only

## Meditation Integration

Call `NotificationManager.NotifyMeditationComplete()` after a session ends. `GroupNotify2` subscribes to this event and schedules an evening reminder for the next day when `streak > 2`.
