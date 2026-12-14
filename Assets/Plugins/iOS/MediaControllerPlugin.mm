#import <AVFoundation/AVFoundation.h>
#import <MediaPlayer/MediaPlayer.h>
#import <UIKit/UIKit.h>

extern void UnitySendMessage(const char*, const char*, const char*);

static const char* kControllerObject = "NativeMediaController";

// PlayMode values shared with C# (PlayMode enum) / Kotlin: Shuffle=0, NonRepeat=1,
// RepeatAll=2, RepeatOne=3. (Shuffle is the `default` branch, so it has no constant.)
static const int kPlayModeNonRepeat = 1;
static const int kPlayModeRepeatAll = 2;
static const int kPlayModeRepeatOne = 3;

static MPMediaItemArtwork *_cachedArtwork = nil;
static bool _isAudioPlaying = false;   // music play/pause state (user intent)
// Whether the current track should keep playing while backgrounded / screen-locked.
// Meditation music = true (the default). The home-menu loop (MainMusic) sets this false
// via _SetMusicKeepAliveInBackground so it pauses on lock and resumes on foreground.
static bool _musicKeepAliveInBackground = true;
// True while the app is in the background (set on resign-active/enter-background,
// cleared on become-active). Used to immediately pause home music if PlayRandom()
// is called from Unity Update() while backgrounded (Update() keeps running on iOS
// with iosUseCustomAppBackgroundBehavior, but OnApplicationPause does not fire).
static bool _isBackgrounded = false;
static id _resignObserver = nil;
static id _backgroundObserver = nil;
static id _foregroundObserver = nil;
static id _interruptionObserver = nil;

// Meditation background timer — incremented on each set/cancel to invalidate in-flight blocks.
static volatile NSInteger _meditationTimerGeneration = 0;

// ── Native music + SFX players ───────────────────────────────────────────────
// AVAudioPlayer keeps playing while backgrounded / screen-locked (UIBackgroundModes
// = audio + Playback category), unlike Unity's AudioSource which goes silent.
@class SpiroAudioDelegate;
static AVAudioPlayer *_musicPlayer = nil;
static AVAudioPlayer *_sfxPlayer   = nil;   // retained so the chime survives in background
static SpiroAudioDelegate *_delegate = nil;
static float _pendingMusicVolume = 1.0f;

// ── Native playlist (mirrors MediaControllerPlugin.kt) ───────────────────────
// Lets native advance/skip tracks in the background without waiting for Unity's
// (suspended) main thread.
static NSArray<NSString*> *_playlist = @[];
static NSArray<NSString*> *_playlistTitles = @[];
static int _currentIndex = 0;
static int _playMode = 0;
// When NO, next/previous track skipping is a premium feature the current user hasn't
// unlocked: the lock-screen skip buttons are hidden (command.enabled = NO) and the handlers
// no-op. Driven from Unity via _SetSkipEnabled (SubscriptionService.HasBenefit()).
static BOOL _skipEnabled = YES;
static NSString *_pendingPrevPath = @"";
static NSString *_pendingPrevTitle = @"";
static NSString *_pendingNextPath = @"";
static NSString *_pendingNextTitle = @"";

static MPMediaItemArtwork *GetAppIconArtwork() {
    if (_cachedArtwork) return _cachedArtwork;
    UIImage *icon = nil;
    NSDictionary *icons = [[NSBundle mainBundle] objectForInfoDictionaryKey:@"CFBundleIcons"];
    NSArray *files = icons[@"CFBundlePrimaryIcon"][@"CFBundleIconFiles"];
    if (files.count > 0) icon = [UIImage imageNamed:[files lastObject]];
    if (!icon) return nil;
    if (@available(iOS 10.0, *)) {
        _cachedArtwork = [[MPMediaItemArtwork alloc] initWithBoundsSize:icon.size
            requestHandler:^UIImage *(CGSize size) { return icon; }];
    } else {
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
        _cachedArtwork = [[MPMediaItemArtwork alloc] initWithImage:icon];
#pragma clang diagnostic pop
    }
    return _cachedArtwork;
}

// Unity initialises AVAudioSession with AVAudioSessionCategoryAmbient when
// muteOtherAudioSources=0, and resets to it again in applicationDidBecomeActive.
// Ambient does NOT allow background playback. We override to Playback here and
// in every foreground-restore notification so the category is always correct.
static void ApplyPlaybackCategory() {
    NSError *err = nil;
    [[AVAudioSession sharedInstance] setCategory:AVAudioSessionCategoryPlayback error:&err];
    [[AVAudioSession sharedInstance] setActive:YES error:&err];
}

// Forward declaration; defined at the bottom of the file so static helpers above can call it.
static void UpdateNowPlayingInternal(NSString *title, NSString *artist, double duration, double position, float rate);

static NSString *SafeStr(const char *s) { return s ? [NSString stringWithUTF8String:s] : @""; }

// Builds Now Playing metadata for a native (background) track change. Artist is reused
// from whatever C# last set; we only know title + duration natively.
static NSString *_cachedArtist = @"";

static void SetNowPlayingForTrack(NSString *title, double duration) {
    UpdateNowPlayingInternal(title, _cachedArtist, duration, 0.0, 1.0f);
}

// Recomputes _pendingPrev/Next from the stored playlist and play mode.
// Mirrors refreshAdjacentFromPlaylist() in MediaControllerPlugin.kt.
static void RefreshAdjacent() {
    NSUInteger size = _playlist.count;
    if (size == 0) {
        _pendingPrevPath = @""; _pendingPrevTitle = @"";
        _pendingNextPath = @""; _pendingNextTitle = @"";
        return;
    }
    int idx = _currentIndex;
    if (idx < 0) idx = 0;
    if (idx > (int)size - 1) idx = (int)size - 1;

    switch (_playMode) {
        case kPlayModeRepeatOne: // auto-advance loops same track; user skip blocked
            _pendingNextPath  = _playlist[idx];
            _pendingNextTitle = _playlistTitles[idx];
            _pendingPrevPath  = @"";
            _pendingPrevTitle = @"";
            break;
        case kPlayModeNonRepeat: // no wrap at either end
            _pendingPrevPath  = (idx > 0) ? _playlist[idx - 1] : @"";
            _pendingPrevTitle = (idx > 0) ? _playlistTitles[idx - 1] : @"";
            _pendingNextPath  = (idx < (int)size - 1) ? _playlist[idx + 1] : @"";
            _pendingNextTitle = (idx < (int)size - 1) ? _playlistTitles[idx + 1] : @"";
            break;
        case kPlayModeRepeatAll: { // wrap around
            int prevIdx = (idx <= 0) ? (int)size - 1 : idx - 1;
            _pendingPrevPath  = _playlist[prevIdx];
            _pendingPrevTitle = _playlistTitles[prevIdx];
            int nextIdx = (idx + 1) % (int)size;
            _pendingNextPath  = _playlist[nextIdx];
            _pendingNextTitle = _playlistTitles[nextIdx];
            break;
        }
        default: { // Shuffle: random next (≠ current), sequential prev
            int prevIdx = (idx <= 0) ? (int)size - 1 : idx - 1;
            _pendingPrevPath  = _playlist[prevIdx];
            _pendingPrevTitle = _playlistTitles[prevIdx];
            if (size > 1) {
                int r;
                do { r = arc4random_uniform((uint32_t)size); } while (r == idx);
                _pendingNextPath  = _playlist[r];
                _pendingNextTitle = _playlistTitles[r];
            } else {
                _pendingNextPath  = _playlist[0];
                _pendingNextTitle = _playlistTitles[0];
            }
            break;
        }
    }
}

// Starts playback of an absolute file path on the music player. Returns duration in
// seconds, or -1 on failure. Used by the initial C# play call and by native skip/advance.
static double PlayPathInternal(NSString *path) {
    ApplyPlaybackCategory();
    NSURL *url = [NSURL fileURLWithPath:path];
    NSError *err = nil;
    AVAudioPlayer *p = [[AVAudioPlayer alloc] initWithContentsOfURL:url error:&err];
    if (!p || err) {
        NSLog(@"[Audio] PlayPathInternal failed for %@: %@", path, err);
        return -1.0;
    }
    p.delegate = (id<AVAudioPlayerDelegate>)_delegate;
    p.numberOfLoops = 0;
    p.volume = _pendingMusicVolume;
    [p prepareToPlay];
    [p play];
    _musicPlayer = p;
    _isAudioPlaying = true;
    return p.duration;
}

// AVAudioPlayer delegate — handles natural track completion by advancing the playlist
// natively (works while backgrounded). Mirrors MusicPlayer.onCompletion → onTrackCompleted.
@interface SpiroAudioDelegate : NSObject <AVAudioPlayerDelegate>
@end

@implementation SpiroAudioDelegate
- (void)audioPlayerDidFinishPlaying:(AVAudioPlayer *)player successfully:(BOOL)flag {
    if (player == _sfxPlayer) {
        _sfxPlayer = nil;   // release the one-shot SFX player
        return;
    }
    if (player != _musicPlayer) return;

    NSUInteger size = _playlist.count;
    if (size == 0) {
        UnitySendMessage(kControllerObject, "OnNativeCompletion", "");
        return;
    }
    // NonRepeat: stop after the last track.
    if (_playMode == kPlayModeNonRepeat && _currentIndex >= (int)size - 1) {
        _isAudioPlaying = false;
        UnitySendMessage(kControllerObject, "OnNativeCompletion", "");
        return;
    }
    NSString *path = _pendingNextPath;
    NSString *title = _pendingNextTitle;
    if (path.length == 0) {
        _isAudioPlaying = false;
        UnitySendMessage(kControllerObject, "OnNativeCompletion", "");
        return;
    }
    double dur = PlayPathInternal(path);
    if (dur < 0) {
        UnitySendMessage(kControllerObject, "OnNativeError", "completion-advance-failed");
        return;
    }
    SetNowPlayingForTrack(title, dur);
    NSUInteger newIdx = [_playlist indexOfObject:path];
    if (newIdx != NSNotFound) _currentIndex = (int)newIdx;
    RefreshAdjacent();
    // Unity syncs its UI state on next foreground via this (deferred) message.
    UnitySendMessage(kControllerObject, "OnNativeSkippedTo", path.UTF8String);
}
@end

// Plays the pending next/prev track natively and notifies Unity. Returns YES if a track
// was started. Shared by the lock-screen next/prev remote commands.
static BOOL SkipToPath(NSString *path, NSString *title) {
    if (path.length == 0) return NO;
    double dur = PlayPathInternal(path);
    if (dur < 0) return NO;
    SetNowPlayingForTrack(title, dur);
    NSUInteger newIdx = [_playlist indexOfObject:path];
    if (newIdx != NSNotFound) _currentIndex = (int)newIdx;
    RefreshAdjacent();
    UnitySendMessage(kControllerObject, "OnNativeSkippedTo", path.UTF8String);
    return YES;
}

extern "C" {

    void _ActivateAudioSession() {
        ApplyPlaybackCategory();
    }

    void _InitAudioSession() {
        if (!_delegate) _delegate = [[SpiroAudioDelegate alloc] init];
        ApplyPlaybackCategory();

        // --- Resign-active / enter-background: re-apply Playback + re-activate the session
        // after Unity calls UnityPause(1) which calls setActive:NO, then resume the native
        // player.
        //
        // This MUST run synchronously inside the notification: when Unity deactivates the
        // audio session on backgrounding it stops _musicPlayer, and with no audio playing
        // iOS suspends the app's main run loop almost immediately — so a dispatch_after()
        // block would never fire (deadlock). Re-activating + resuming the player right here,
        // before the run loop idles, keeps audio (and therefore the background run loop)
        // alive across the transition. A short delayed retry is a safe backup because the
        // synchronous resume above keeps the run loop running.
        void (^reactivateBlock)(NSNotification *) = ^(NSNotification *note) {
            _isBackgrounded = true;
            if (!_isAudioPlaying) return;
            // Foreground-only track (home-menu music): pause it on background instead of
            // keeping it alive. _isAudioPlaying stays true so foregroundBlock resumes it
            // when the app becomes active again. With no audio playing, iOS suspends the
            // run loop — which is exactly what we want for the home screen.
            if (!_musicKeepAliveInBackground) {
                if (_musicPlayer && _musicPlayer.isPlaying) [_musicPlayer pause];
                // Notify C# so it sets _isInBackground = true and stops Update() from
                // calling PlayRandom() while the app is locked / backgrounded.
                UnitySendMessage(kControllerObject, "OnNativeHomeBackgrounded", "");
                return;
            }
            ApplyPlaybackCategory();
            if (_musicPlayer && !_musicPlayer.isPlaying) [_musicPlayer play];
            dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(0.3 * NSEC_PER_SEC)),
                           dispatch_get_main_queue(), ^{
                if (_isAudioPlaying && _musicKeepAliveInBackground) {
                    ApplyPlaybackCategory();
                    if (_musicPlayer && !_musicPlayer.isPlaying) [_musicPlayer play];
                }
            });
        };

        // --- Become-active: Unity may reset the category to Ambient; re-apply Playback.
        void (^foregroundBlock)(NSNotification *) = ^(NSNotification *note) {
            dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(0.05 * NSEC_PER_SEC)),
                           dispatch_get_main_queue(), ^{
                _isBackgrounded = false;
                [[AVAudioSession sharedInstance] setCategory:AVAudioSessionCategoryPlayback error:nil];
                if (_isAudioPlaying) {
                    [[AVAudioSession sharedInstance] setActive:YES error:nil];
                    if (_musicPlayer && !_musicPlayer.isPlaying) [_musicPlayer play];
                }
                // Notify C# so it clears _isInBackground and resumes Update()-driven
                // track advancement for home music.
                if (!_musicKeepAliveInBackground)
                    UnitySendMessage(kControllerObject, "OnNativeHomeForeground", "");
            });
        };

        NSNotificationCenter *nc = [NSNotificationCenter defaultCenter];
        if (_resignObserver)       { [nc removeObserver:_resignObserver];       _resignObserver       = nil; }
        if (_backgroundObserver)   { [nc removeObserver:_backgroundObserver];   _backgroundObserver   = nil; }
        if (_foregroundObserver)   { [nc removeObserver:_foregroundObserver];   _foregroundObserver   = nil; }
        if (_interruptionObserver) { [nc removeObserver:_interruptionObserver]; _interruptionObserver = nil; }

        _resignObserver = [nc addObserverForName:UIApplicationWillResignActiveNotification
                                          object:nil queue:nil usingBlock:reactivateBlock];
        _backgroundObserver = [nc addObserverForName:UIApplicationDidEnterBackgroundNotification
                                              object:nil queue:nil usingBlock:reactivateBlock];
        _foregroundObserver = [nc addObserverForName:UIApplicationDidBecomeActiveNotification
                                              object:nil queue:nil usingBlock:foregroundBlock];

        // Handle audio interruptions (phone call, Siri, etc.)
        _interruptionObserver = [nc addObserverForName:AVAudioSessionInterruptionNotification
                                                object:nil queue:nil
                                            usingBlock:^(NSNotification *note) {
            NSUInteger type = [note.userInfo[AVAudioSessionInterruptionTypeKey] unsignedIntegerValue];
            if (type == AVAudioSessionInterruptionTypeEnded && _isAudioPlaying) {
                ApplyPlaybackCategory();
                if (_musicPlayer && !_musicPlayer.isPlaying) [_musicPlayer play];
                UnitySendMessage(kControllerObject, "OnNativePlay", "");
            }
        }];
    }

    void _SetupRemoteCommands() {
        MPRemoteCommandCenter *center = [MPRemoteCommandCenter sharedCommandCenter];

        // Drive the native player directly so lock-screen controls work in the background
        // (UnitySendMessage is deferred while Unity is suspended). Unity gets a message too,
        // for deferred UI sync. Mirrors MediaControllerPlugin.kt's MediaSession.Callback.
        [center.playCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent *event) {
            if (_musicPlayer && !_musicPlayer.isPlaying) { ApplyPlaybackCategory(); [_musicPlayer play]; }
            _isAudioPlaying = true;
            UnitySendMessage(kControllerObject, "OnNativePlay", "");
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        [center.pauseCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent *event) {
            if (_musicPlayer && _musicPlayer.isPlaying) [_musicPlayer pause];
            _isAudioPlaying = false;
            UnitySendMessage(kControllerObject, "OnNativePause", "");
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        [center.nextTrackCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent *event) {
            if (!_skipEnabled) return MPRemoteCommandHandlerStatusSuccess; // premium feature — skip blocked
            if (_playMode == kPlayModeRepeatOne) return MPRemoteCommandHandlerStatusSuccess; // skip disabled
            if (!SkipToPath(_pendingNextPath, _pendingNextTitle))
                UnitySendMessage(kControllerObject, "OnNativeNext", "");
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        [center.previousTrackCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent *event) {
            if (!_skipEnabled) return MPRemoteCommandHandlerStatusSuccess; // premium feature — skip blocked
            if (_playMode == kPlayModeRepeatOne) return MPRemoteCommandHandlerStatusSuccess; // skip disabled
            if (!SkipToPath(_pendingPrevPath, _pendingPrevTitle))
                UnitySendMessage(kControllerObject, "OnNativePrev", "");
            return MPRemoteCommandHandlerStatusSuccess;
        }];

        // Reflect the current skip entitlement on the command buttons (hides them when NO).
        center.nextTrackCommand.enabled     = _skipEnabled;
        center.previousTrackCommand.enabled = _skipEnabled;

        // Bluetooth headphones and hardware media buttons use togglePlayPause.
        [center.togglePlayPauseCommand addTargetWithHandler:^MPRemoteCommandHandlerStatus(MPRemoteCommandEvent *event) {
            if (_musicPlayer) {
                if (_musicPlayer.isPlaying) { [_musicPlayer pause]; _isAudioPlaying = false; }
                else { ApplyPlaybackCategory(); [_musicPlayer play]; _isAudioPlaying = true; }
            }
            UnitySendMessage(kControllerObject, "OnNativeTogglePlayPause", "");
            return MPRemoteCommandHandlerStatusSuccess;
        }];
    }

    // ── Native music playback ────────────────────────────────────────────────

    double _PlayMusic(const char* path) {
        if (!_delegate) _delegate = [[SpiroAudioDelegate alloc] init];
        // Default to keep-alive (meditation). MainMusic overrides to false right after
        // this call via _SetMusicKeepAliveInBackground for the foreground-only home loop.
        _musicKeepAliveInBackground = true;
        return PlayPathInternal(SafeStr(path));
    }

    // false = the current track is foreground-only (pause on background, resume on foreground);
    // true = keep playing while backgrounded (meditation). See _musicKeepAliveInBackground.
    void _SetMusicKeepAliveInBackground(bool keepAlive) {
        _musicKeepAliveInBackground = keepAlive;
        // If called while already in background (e.g. Update() restarted a track via
        // PlayRandom()), pause immediately and notify C#.
        if (!keepAlive && _isBackgrounded) {
            if (_musicPlayer && _musicPlayer.isPlaying) [_musicPlayer pause];
            UnitySendMessage(kControllerObject, "OnNativeHomeBackgrounded", "");
        }
    }

    void _PauseMusic() {
        if (_musicPlayer && _musicPlayer.isPlaying) [_musicPlayer pause];
        _isAudioPlaying = false;
    }

    void _ResumeMusic() {
        if (_musicPlayer && !_musicPlayer.isPlaying) { ApplyPlaybackCategory(); [_musicPlayer play]; }
        _isAudioPlaying = true;
    }

    void _StopMusic() {
        if (_musicPlayer) { [_musicPlayer stop]; _musicPlayer = nil; }
        _isAudioPlaying = false;
    }

    void _SeekMusic(double seconds) {
        if (_musicPlayer) _musicPlayer.currentTime = seconds;
    }

    void _SetMusicVolume(float v) {
        _pendingMusicVolume = v;
        if (_musicPlayer) _musicPlayer.volume = v;
    }

    double _GetMusicPosition() {
        return _musicPlayer ? _musicPlayer.currentTime : 0.0;
    }

    double _GetMusicDuration() {
        return _musicPlayer ? _musicPlayer.duration : 0.0;
    }

    // Pipe-delimited paths/titles, current index, play mode — mirrors setPlaylist() in Kotlin.
    void _SetPlaylistIOS(const char* pathsPipe, const char* titlesPipe, int index, int mode) {
        NSString *p = SafeStr(pathsPipe);
        NSString *t = SafeStr(titlesPipe);
        _playlist       = (p.length == 0) ? @[] : [p componentsSeparatedByString:@"|"];
        _playlistTitles = (t.length == 0) ? @[] : [t componentsSeparatedByString:@"|"];
        _currentIndex   = index;
        _playMode       = mode;
        RefreshAdjacent();
    }

    // Toggles whether next/previous track skipping is available (premium feature). When NO,
    // the lock-screen skip buttons are hidden and the command handlers no-op.
    void _SetSkipEnabled(bool enabled) {
        _skipEnabled = enabled ? YES : NO;
        MPRemoteCommandCenter *center = [MPRemoteCommandCenter sharedCommandCenter];
        center.nextTrackCommand.enabled     = _skipEnabled;
        center.previousTrackCommand.enabled = _skipEnabled;
    }

    // ── One-shot SFX (session-complete chime, etc.) ───────────────────────────
    void _PlaySfx(const char* path, float volume) {
        if (!_delegate) _delegate = [[SpiroAudioDelegate alloc] init];
        ApplyPlaybackCategory();
        NSURL *url = [NSURL fileURLWithPath:SafeStr(path)];
        NSError *err = nil;
        AVAudioPlayer *p = [[AVAudioPlayer alloc] initWithContentsOfURL:url error:&err];
        if (!p || err) { NSLog(@"[Audio] _PlaySfx failed: %@", err); return; }
        p.delegate = (id<AVAudioPlayerDelegate>)_delegate;
        p.numberOfLoops = 0;
        p.volume = volume;
        [p prepareToPlay];
        [p play];
        _sfxPlayer = p;   // retained until audioPlayerDidFinishPlaying releases it
    }

    void _UpdateNowPlaying(const char* title, const char* artist, double duration, double position) {
        _cachedArtist = SafeStr(artist);
        UpdateNowPlayingInternal(SafeStr(title), _cachedArtist, duration, position, 1.0f);
    }

    // Updates playback rate AND elapsed time atomically so the lock screen always shows
    // the correct position after pause/resume (rate-only update would reset to position 0).
    void _SetPlaybackRateWithPosition(float rate, double position) {
        NSMutableDictionary *info = [[MPNowPlayingInfoCenter defaultCenter].nowPlayingInfo mutableCopy];
        if (!info) return;
        info[MPNowPlayingInfoPropertyPlaybackRate] = @(rate);
        info[MPNowPlayingInfoPropertyElapsedPlaybackTime] = @(position);
        [MPNowPlayingInfoCenter defaultCenter].nowPlayingInfo = info;
        _isAudioPlaying = (rate > 0.0f);
    }

    void _SetArtwork(const void* bytes, int length) {
        NSData *data = [NSData dataWithBytes:bytes length:(NSUInteger)length];
        UIImage *image = [UIImage imageWithData:data];
        if (!image) return;
        if (@available(iOS 10.0, *)) {
            _cachedArtwork = [[MPMediaItemArtwork alloc] initWithBoundsSize:image.size
                requestHandler:^UIImage *(CGSize size) { return image; }];
        } else {
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
            _cachedArtwork = [[MPMediaItemArtwork alloc] initWithImage:image];
#pragma clang diagnostic pop
        }
        // Re-apply custom artwork to existing now-playing info if already set.
        NSMutableDictionary *info = [[MPNowPlayingInfoCenter defaultCenter].nowPlayingInfo mutableCopy];
        if (info) {
            info[MPMediaItemPropertyArtwork] = _cachedArtwork;
            [MPNowPlayingInfoCenter defaultCenter].nowPlayingInfo = info;
        }
    }

    // Schedule a timer that fires even while the app is backgrounded (iOS keeps audio apps
    // alive). On expiry, stops the music, plays the completion chime natively (so it is heard
    // while locked), clears the lock-screen controls, then notifies Unity.
    void _SetMeditationTimer(double seconds, const char* sfxPath) {
        NSInteger gen = ++_meditationTimerGeneration;
        NSString *sfx = SafeStr(sfxPath);
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(seconds * NSEC_PER_SEC)),
                       dispatch_get_main_queue(), ^{
            if (gen != _meditationTimerGeneration) return;
            if (_musicPlayer) { [_musicPlayer stop]; _musicPlayer = nil; }
            _isAudioPlaying = false;
            if (sfx.length > 0) _PlaySfx(sfx.UTF8String, 1.0f);
            [MPNowPlayingInfoCenter defaultCenter].nowPlayingInfo = nil;
            UnitySendMessage(kControllerObject, "OnMeditationTimerExpired", "");
        });
    }

    void _CancelMeditationTimer() {
        _meditationTimerGeneration++;
    }

    void _CleanupRemoteCommands() {
        _isAudioPlaying = false;
        if (_musicPlayer) { [_musicPlayer stop]; _musicPlayer = nil; }
        MPRemoteCommandCenter *center = [MPRemoteCommandCenter sharedCommandCenter];
        [center.playCommand removeTarget:nil];
        [center.pauseCommand removeTarget:nil];
        [center.nextTrackCommand removeTarget:nil];
        [center.previousTrackCommand removeTarget:nil];
        [center.togglePlayPauseCommand removeTarget:nil];
        [MPNowPlayingInfoCenter defaultCenter].nowPlayingInfo = nil;
        // Do NOT remove the background/foreground observers here — they are registered by
        // _InitAudioSession() and must remain active so home music (MainMusic) can pause
        // when the screen is locked after meditation ends. _InitAudioSession() removes and
        // re-adds them when the next meditation session starts.
    }
}

// Defined after the extern "C" block so the static helpers above can call it.
static void UpdateNowPlayingInternal(NSString *title, NSString *artist, double duration, double position, float rate) {
    NSMutableDictionary *info = [NSMutableDictionary dictionary];
    info[MPMediaItemPropertyTitle]                    = title ?: @"";
    info[MPMediaItemPropertyArtist]                   = artist ?: @"";
    info[MPMediaItemPropertyPlaybackDuration]         = @(duration);
    info[MPNowPlayingInfoPropertyElapsedPlaybackTime] = @(position);
    info[MPNowPlayingInfoPropertyPlaybackRate]        = @(rate);
    MPMediaItemArtwork *artwork = GetAppIconArtwork();
    if (artwork) info[MPMediaItemPropertyArtwork] = artwork;
    [MPNowPlayingInfoCenter defaultCenter].nowPlayingInfo = info;
}
