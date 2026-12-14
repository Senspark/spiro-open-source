// StepPlugin.mm — CMPedometer-based step counter for Move mode meditation.
//
// Foreground: startPedometerUpdatesFromDate fires on every step via a handler callback,
//             incrementing _realtimeSteps. Unity reads this via _spiro_step_get_realtime_steps().
//
// Background: when app goes to background (while running), we record _backgroundStartTime.
//             On return to foreground, queryPedometerData(from:to:) retrieves the authoritative
//             HealthKit step count for that interval.
//
// Pause: _isPaused prevents recording _backgroundStartTime, so steps during a
//        user-paused background interval are correctly excluded.

#import <CoreMotion/CoreMotion.h>
#import <Foundation/Foundation.h>

@interface SpiroStep : NSObject
+ (instancetype)shared;
- (void)startRealtime;
- (void)stopRealtime;
- (int)getRealtimeSteps;
- (void)pause;
- (void)resume;
- (void)stop;
- (void)onBackground;
- (void)reconcileFrom:(long long)startMs to:(long long)endMs callback:(void(*)(int))callback;
- (void)requestPermission:(void(*)(bool))callback;
@end

@implementation SpiroStep {
    CMPedometer *_pedometer;
    BOOL         _isPaused;
    int          _realtimeSteps;
    NSDate      *_backgroundStartTime;
}

+ (instancetype)shared {
    static SpiroStep *instance = nil;
    static dispatch_once_t token;
    dispatch_once(&token, ^{ instance = [[SpiroStep alloc] init]; });
    return instance;
}

- (instancetype)init {
    self = [super init];
    if (self) {
        _pedometer           = nil;   // created lazily — see -pedometer
        _isPaused            = NO;
        _realtimeSteps       = 0;
        _backgroundStartTime = nil;
    }
    return self;
}

// CMPedometer is created lazily and ONLY from the two entry points that legitimately need
// motion data (requestPermission / startRealtime). Constructing it opens CoreMotion's
// step-count connection, which is what makes iOS show the "Motion & Fitness" prompt — so the
// stop/pause/reconcile paths must never be the thing that brings it into existence, or the app
// prompts for motion access without the user ever entering Walk/Sport mode.
- (CMPedometer *)pedometer {
    if (!_pedometer) _pedometer = [[CMPedometer alloc] init];
    return _pedometer;
}

// Start real-time CMPedometer updates. Resets step count to 0 for this session.
- (void)startRealtime {
    _realtimeSteps = 0;
    [self.pedometer startPedometerUpdatesFromDate:[NSDate date]
                                   withHandler:^(CMPedometerData *data, NSError *error) {
        if (data && !error) {
            self->_realtimeSteps = data.numberOfSteps.intValue;
        }
    }];
}

- (void)stopRealtime {
    if (_pedometer) [_pedometer stopPedometerUpdates];
    _realtimeSteps = 0;
}

- (int)getRealtimeSteps {
    return _realtimeSteps;
}

- (void)pause {
    _isPaused = YES;
}

- (void)resume {
    _isPaused = NO;
}

- (void)stop {
    _isPaused            = NO;
    _backgroundStartTime = nil;
    if (_pedometer) [_pedometer stopPedometerUpdates];
    _realtimeSteps = 0;
}

// Called when the app is backgrounded while the step session is Running.
// Records the time so reconcileFrom:to: knows what interval to query.
- (void)onBackground {
    if (!_isPaused) {
        _backgroundStartTime = [NSDate date];
    }
    // When paused: do not record start time — reconcile will return 0 and no steps are added.
}

// Check CoreMotion authorization and request it if undetermined (via CMPedometer prompt).
// Calls back on the main queue with true if authorized, false if denied/restricted.
- (void)requestPermission:(void(*)(bool))callback {
    CMAuthorizationStatus status = [CMMotionActivityManager authorizationStatus];
    if (status == CMAuthorizationStatusAuthorized) {
        dispatch_async(dispatch_get_main_queue(), ^{ callback(true); });
        return;
    }
    if (status == CMAuthorizationStatusDenied || status == CMAuthorizationStatusRestricted) {
        dispatch_async(dispatch_get_main_queue(), ^{ callback(false); });
        return;
    }
    // Authorized status is answered above without touching CMPedometer; only from here on
    // (NotDetermined) is the prompt actually wanted.
    // NotDetermined — trigger CMPedometer which presents the NSMotionUsageDescription dialog.
    CMPedometer *tmp = [[CMPedometer alloc] init];
    [tmp startPedometerUpdatesFromDate:[NSDate date] withHandler:^(CMPedometerData *data, NSError *error) {
        [tmp stopPedometerUpdates];
        bool granted = (error == nil);
        dispatch_async(dispatch_get_main_queue(), ^{ callback(granted); });
    }];
}

// Query HealthKit for steps in the background interval and call back with the count.
// The callback must be called exactly once; it is called on a background queue (safe for C#).
- (void)reconcileFrom:(long long)startMs to:(long long)endMs callback:(void(*)(int))callback {
    // No pedometer means no session ever started, so there is nothing to reconcile — and
    // querying here would create it (and prompt) behind the user's back.
    if (!_pedometer || !_backgroundStartTime) {
        callback(0);
        return;
    }

    NSDate *start            = _backgroundStartTime;
    NSDate *end              = [NSDate date];
    _backgroundStartTime     = nil;

    [_pedometer queryPedometerDataFromDate:start
                                    toDate:end
                               withHandler:^(CMPedometerData *data, NSError *error) {
        int steps = (data && !error) ? data.numberOfSteps.intValue : 0;
        callback(steps);
    }];
}

@end

// ─── C bridge for Unity DllImport("__Internal") ──────────────────────────────

extern "C" {

void _spiro_step_start_realtime() {
    [[SpiroStep shared] startRealtime];
}

void _spiro_step_stop_realtime() {
    [[SpiroStep shared] stopRealtime];
}

int _spiro_step_get_realtime_steps() {
    return [[SpiroStep shared] getRealtimeSteps];
}

void _spiro_step_pause() {
    [[SpiroStep shared] pause];
}

void _spiro_step_resume() {
    [[SpiroStep shared] resume];
}

void _spiro_step_stop() {
    [[SpiroStep shared] stop];
}

void _spiro_step_on_background() {
    [[SpiroStep shared] onBackground];
}

void _spiro_step_reconcile(long long startMs, long long endMs, void(*callback)(int)) {
    [[SpiroStep shared] reconcileFrom:startMs to:endMs callback:callback];
}

void _spiro_step_request_permission(void(*callback)(bool)) {
    [[SpiroStep shared] requestPermission:callback];
}

} // extern "C"
