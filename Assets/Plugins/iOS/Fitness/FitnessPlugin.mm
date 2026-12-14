// FitnessPlugin.mm — HealthKit Active Energy Burned bridge for Sport-mode calorie tracking.
//
// This is the iOS analog of FitnessBridge.kt (Android Health Connect): it has no foreground
// sensor of its own, queries HKQuantityTypeIdentifierActiveEnergyBurned over arbitrary wall-clock
// windows on demand, and supports a dev-only test-sample write so the read path is testable
// without a connected Apple Watch / fitness app actually writing energy data.
//
// Project-owned native HealthKit bridge — follows
// StepPlugin.mm's singleton-class + flat-C-bridge structure.

#import <HealthKit/HealthKit.h>
#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>

@interface SpiroFitness : NSObject
+ (instancetype)shared;
- (BOOL)isAvailable;
- (void)requestPermission:(BOOL)allowWrite callback:(void(*)(bool))callback;
- (void)requestSportPermission:(void(*)(bool))callback;
- (void)queryCaloriesFrom:(long long)startMs to:(long long)endMs callback:(void(*)(float))callback;
- (void)writeTestCaloriesFrom:(long long)startMs to:(long long)endMs kcal:(float)kcal callback:(void(*)(bool))callback;
@end

@implementation SpiroFitness {
    HKHealthStore *_store;
}

+ (instancetype)shared {
    static SpiroFitness *instance = nil;
    static dispatch_once_t token;
    dispatch_once(&token, ^{ instance = [[SpiroFitness alloc] init]; });
    return instance;
}

- (instancetype)init {
    self = [super init];
    if (self) {
        _store = [HKHealthStore isHealthDataAvailable] ? [[HKHealthStore alloc] init] : nil;
    }
    return self;
}

- (BOOL)isAvailable {
    return [HKHealthStore isHealthDataAvailable];
}

// Requests read authorization for Active Energy Burned, and — only when allowWrite is set —
// write/share authorization too, in the same call. Write is only ever needed for the dev-only
// WriteTestCalories cheat; allowWrite is false in store-release builds (see AppConfig.cs /
// AllowTestCaloriesWritePermission), so production users are never prompted for write access
// at all, and an empty shareTypes set means HealthKit doesn't surface it.
//
// The callback reports whether the REQUEST completed without a system error — NOT whether the
// user actually tapped Allow or Don't Allow. Apple deliberately never discloses grant/deny for
// read-only HealthKit types to the requesting app. A genuine denial surfaces correctly downstream
// anyway, as queryCaloriesFrom:to: simply returning 0 forever.
- (void)requestPermission:(BOOL)allowWrite callback:(void(*)(bool))callback {
    if (![self isAvailable]) {
        dispatch_async(dispatch_get_main_queue(), ^{ callback(false); });
        return;
    }

    HKQuantityType *energyType = [HKQuantityType quantityTypeForIdentifier:HKQuantityTypeIdentifierActiveEnergyBurned];
    NSSet *readTypes  = [NSSet setWithObject:energyType];
    NSSet *shareTypes = allowWrite ? [NSSet setWithObject:energyType] : [NSSet set];

    [_store requestAuthorizationToShareTypes:shareTypes readTypes:readTypes
                                   completion:^(BOOL success, NSError * _Nullable error) {
        dispatch_async(dispatch_get_main_queue(), ^{
            callback(success && error == nil);
        });
    }];
}

// Sport-mode-only request: energy read, no share/write types (Sport mode never needs write).
// Kept as a separate entry point from requestPermission:callback: above, mirroring Walk mode's
// calorie-only request. Same "request completed without error" semantics as requestPermission: —
// HealthKit never discloses read-type grant/deny to the requesting app.
- (void)requestSportPermission:(void(*)(bool))callback {
    if (![self isAvailable]) {
        dispatch_async(dispatch_get_main_queue(), ^{ callback(false); });
        return;
    }

    HKQuantityType *energyType = [HKQuantityType quantityTypeForIdentifier:HKQuantityTypeIdentifierActiveEnergyBurned];
    NSSet *readTypes = [NSSet setWithObjects:energyType, nil];

    [_store requestAuthorizationToShareTypes:[NSSet set] readTypes:readTypes
                                   completion:^(BOOL success, NSError * _Nullable error) {
        dispatch_async(dispatch_get_main_queue(), ^{
            callback(success && error == nil);
        });
    }];
}

- (void)queryCaloriesFrom:(long long)startMs to:(long long)endMs callback:(void(*)(float))callback {
    if (![self isAvailable]) {
        dispatch_async(dispatch_get_main_queue(), ^{ callback(0.0f); });
        return;
    }

    HKQuantityType *energyType = [HKQuantityType quantityTypeForIdentifier:HKQuantityTypeIdentifierActiveEnergyBurned];
    NSDate *start = [NSDate dateWithTimeIntervalSince1970:(NSTimeInterval)startMs / 1000.0];
    NSDate *end   = [NSDate dateWithTimeIntervalSince1970:(NSTimeInterval)endMs / 1000.0];

    NSPredicate *predicate = [HKQuery predicateForSamplesWithStartDate:start
                                                                endDate:end
                                                                options:HKQueryOptionStrictStartDate];

    HKStatisticsQuery *query = [[HKStatisticsQuery alloc] initWithQuantityType:energyType
                                                        quantitySamplePredicate:predicate
                                                                        options:HKStatisticsOptionCumulativeSum
                                                              completionHandler:^(HKStatisticsQuery * _Nonnull query,
                                                                                  HKStatistics * _Nullable result,
                                                                                  NSError * _Nullable error) {
        float kcal = 0.0f;
        if (!error && result) {
            HKQuantity *sum = [result sumQuantity];
            if (sum) kcal = (float)[sum doubleValueForUnit:[HKUnit kilocalorieUnit]];
        }
        dispatch_async(dispatch_get_main_queue(), ^{ callback(kcal); });
    }];

    [_store executeQuery:query];
}

- (void)writeTestCaloriesFrom:(long long)startMs to:(long long)endMs kcal:(float)kcal callback:(void(*)(bool))callback {
    if (![self isAvailable]) {
        dispatch_async(dispatch_get_main_queue(), ^{ callback(false); });
        return;
    }

    HKQuantityType *energyType = [HKQuantityType quantityTypeForIdentifier:HKQuantityTypeIdentifierActiveEnergyBurned];
    NSDate *start = [NSDate dateWithTimeIntervalSince1970:(NSTimeInterval)startMs / 1000.0];
    NSDate *end   = [NSDate dateWithTimeIntervalSince1970:(NSTimeInterval)endMs / 1000.0];

    HKQuantity *quantity = [HKQuantity quantityWithUnit:[HKUnit kilocalorieUnit] doubleValue:(double)kcal];
    // HKMetadataKeyWasUserEntered tags this as test data in Apple Health's own UI, the closest
    // HealthKit equivalent to Health Connect's Metadata.manualEntry() on the Android side.
    HKQuantitySample *sample = [HKQuantitySample quantitySampleWithType:energyType
                                                                quantity:quantity
                                                               startDate:start
                                                                 endDate:end
                                                                metadata:@{ HKMetadataKeyWasUserEntered: @YES }];

    [_store saveObject:sample withCompletion:^(BOOL success, NSError * _Nullable error) {
        dispatch_async(dispatch_get_main_queue(), ^{ callback(success && error == nil); });
    }];
}

@end

// ─── C bridge for Unity DllImport("__Internal") ──────────────────────────────

extern "C" {

bool _spiro_fitness_is_available() {
    return [[SpiroFitness shared] isAvailable];
}

void _spiro_fitness_request_permission(bool allowWrite, void(*callback)(bool)) {
    [[SpiroFitness shared] requestPermission:allowWrite callback:callback];
}

void _spiro_fitness_request_sport_permission(void(*callback)(bool)) {
    [[SpiroFitness shared] requestSportPermission:callback];
}

void _spiro_fitness_query_calories(long long startMs, long long endMs, void(*callback)(float)) {
    [[SpiroFitness shared] queryCaloriesFrom:startMs to:endMs callback:callback];
}

void _spiro_fitness_write_test_calories(long long startMs, long long endMs, float kcal, void(*callback)(bool)) {
    [[SpiroFitness shared] writeTestCaloriesFrom:startMs to:endMs kcal:kcal callback:callback];
}

void _spiro_fitness_open_settings() {
    dispatch_async(dispatch_get_main_queue(), ^{
        NSURL *url = [NSURL URLWithString:UIApplicationOpenSettingsURLString];
        if (url && [[UIApplication sharedApplication] canOpenURL:url]) {
            [[UIApplication sharedApplication] openURL:url options:@{} completionHandler:nil];
        }
    });
}

} // extern "C"
