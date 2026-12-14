using System;
using System.Collections.Generic;

/// <summary>
/// Sport-mode exercise type used to pick a MET (metabolic equivalent) band for the local
/// calorie estimate. Distinct from <c>ActivityManager.ActivityType</c>, which is an unrelated
/// app-mode enum (Meditation/Breathing/Sleep). Members are spelled to match SportPopup's prefab
/// button names / MeditationManager.sportMode strings exactly (see docs/sport_mode.md) —
/// including "Tennis" (the prefab's own spelling, not a typo introduced here).
/// </summary>
public enum SportActivityType
{
    Running, Cycling, Swim, Strength, Dance, Boxing, Tennis, Badminton,
    Soccer, Pickleball, Volleyball, Basketball, Skiing, Rowing, Climbing, Golf,
}

/// <summary>
/// Tunable constants and the pure formula behind <see cref="FitnessManager"/>'s local
/// calorie-burned estimate. The app doesn't collect real user body metrics yet, so a standard
/// default profile (height/weight/age/activity) is assumed — every constant here is a named,
/// independently adjustable knob so the formula can be refined later without touching
/// FitnessManager's state-machine code. See docs/fitness_calories.md for the full
/// rationale behind each input, including the full per-sport MET table and cadence bands.
/// </summary>
public static class FitnessEstimateConfig
{
    // ─── Default body-metric profile ────────────────────────────────────────────
    public const float DefaultHeightM = 1.6f;
    public const float DefaultWeightKg = 60f;
    public const int DefaultAgeYears = 30;
    public const SportActivityType DefaultActivity = SportActivityType.Running;

    // ─── Per-sport cadence bands (steps/min) + MET values ───────────────────────
    // stepsInWindow/windowSeconds → cadence (steps per minute) is the shared, sport-agnostic
    // intensity signal every sport's MET lookup is keyed on. This replaces the old
    // height/stride-derived "walking speed" signal, which only made sense for gait-dominant
    // sports — cadence is the literal thing the step sensor measures, with no gait assumption
    // baked in, so it stays meaningful for non-ambulatory sports too (Golf, Swim, Cycling, etc).
    //
    // Each sport gets its own 3 cadence thresholds (low/mid/high boundary, steps/min) and 4 MET
    // values (low/mid/high/very-high), reasoned from the 2011 Compendium of Physical Activities
    // and banded so a sport's realistic cadence range lands inside its OWN MET tier instead of
    // being crushed by thresholds tuned for a faster-cadence sport — e.g. Golf's low natural
    // cadence still lands in a MET band calibrated to golf (~4.3-6.0), not forced through
    // Running's much higher gates. See docs/fitness_calories.md for the full table.
    public const float RunCadenceLowSpm = 163.5f, RunCadenceMidSpm = 239.0f, RunCadenceHighSpm = 314.5f;
    public const float MetRunLow = 3.5f, MetRunMid = 8.3f, MetRunHigh = 9.8f, MetRunVeryHigh = 11.5f;

    public const float CyclingCadenceLowSpm = 30f, CyclingCadenceMidSpm = 70f, CyclingCadenceHighSpm = 110f;
    public const float MetCyclingLow = 4.0f, MetCyclingMid = 6.8f, MetCyclingHigh = 8.0f, MetCyclingVeryHigh = 10.0f;

    public const float SwimCadenceLowSpm = 10f, SwimCadenceMidSpm = 30f, SwimCadenceHighSpm = 60f;
    public const float MetSwimLow = 5.0f, MetSwimMid = 5.8f, MetSwimHigh = 8.3f, MetSwimVeryHigh = 9.8f;

    public const float StrengthCadenceLowSpm = 10f, StrengthCadenceMidSpm = 30f, StrengthCadenceHighSpm = 60f;
    public const float MetStrengthLow = 3.5f, MetStrengthMid = 5.0f, MetStrengthHigh = 6.0f, MetStrengthVeryHigh = 8.0f;

    public const float DanceCadenceLowSpm = 60f, DanceCadenceMidSpm = 120f, DanceCadenceHighSpm = 180f;
    public const float MetDanceLow = 3.0f, MetDanceMid = 4.8f, MetDanceHigh = 6.5f, MetDanceVeryHigh = 7.8f;

    public const float BoxingCadenceLowSpm = 50f, BoxingCadenceMidSpm = 100f, BoxingCadenceHighSpm = 160f;
    public const float MetBoxingLow = 5.5f, MetBoxingMid = 7.8f, MetBoxingHigh = 9.5f, MetBoxingVeryHigh = 12.8f;

    public const float TennisCadenceLowSpm = 80f, TennisCadenceMidSpm = 140f, TennisCadenceHighSpm = 200f;
    public const float MetTennisLow = 6.0f, MetTennisMid = 7.3f, MetTennisHigh = 8.0f, MetTennisVeryHigh = 9.5f;

    public const float BadmintonCadenceLowSpm = 70f, BadmintonCadenceMidSpm = 130f, BadmintonCadenceHighSpm = 190f;
    public const float MetBadmintonLow = 4.5f, MetBadmintonMid = 5.5f, MetBadmintonHigh = 7.0f, MetBadmintonVeryHigh = 8.0f;

    public const float SoccerCadenceLowSpm = 100f, SoccerCadenceMidSpm = 160f, SoccerCadenceHighSpm = 220f;
    public const float MetSoccerLow = 5.0f, MetSoccerMid = 7.0f, MetSoccerHigh = 9.0f, MetSoccerVeryHigh = 10.0f;

    public const float PickleballCadenceLowSpm = 60f, PickleballCadenceMidSpm = 110f, PickleballCadenceHighSpm = 160f;
    public const float MetPickleballLow = 4.0f, MetPickleballMid = 4.5f, MetPickleballHigh = 6.0f, MetPickleballVeryHigh = 7.0f;

    public const float VolleyballCadenceLowSpm = 60f, VolleyballCadenceMidSpm = 110f, VolleyballCadenceHighSpm = 170f;
    public const float MetVolleyballLow = 3.0f, MetVolleyballMid = 4.0f, MetVolleyballHigh = 6.0f, MetVolleyballVeryHigh = 8.0f;

    public const float BasketballCadenceLowSpm = 90f, BasketballCadenceMidSpm = 150f, BasketballCadenceHighSpm = 210f;
    public const float MetBasketballLow = 4.5f, MetBasketballMid = 6.0f, MetBasketballHigh = 8.0f, MetBasketballVeryHigh = 9.3f;

    public const float SkiingCadenceLowSpm = 30f, SkiingCadenceMidSpm = 70f, SkiingCadenceHighSpm = 110f;
    public const float MetSkiingLow = 5.3f, MetSkiingMid = 6.0f, MetSkiingHigh = 7.0f, MetSkiingVeryHigh = 8.0f;

    public const float RowingCadenceLowSpm = 20f, RowingCadenceMidSpm = 50f, RowingCadenceHighSpm = 90f;
    public const float MetRowingLow = 3.5f, MetRowingMid = 7.0f, MetRowingHigh = 8.5f, MetRowingVeryHigh = 12.0f;

    public const float ClimbingCadenceLowSpm = 40f, ClimbingCadenceMidSpm = 80f, ClimbingCadenceHighSpm = 130f;
    public const float MetClimbingLow = 5.0f, MetClimbingMid = 5.8f, MetClimbingHigh = 8.0f, MetClimbingVeryHigh = 11.0f;

    public const float GolfCadenceLowSpm = 20f, GolfCadenceMidSpm = 60f, GolfCadenceHighSpm = 90f;
    public const float MetGolfLow = 4.3f, MetGolfMid = 4.8f, MetGolfHigh = 5.5f, MetGolfVeryHigh = 6.0f;

    // ─── Age adjustment ──────────────────────────────────────────────────────────
    // Small, bounded correction centered on the reference age — metabolic rate is presumed
    // to decline slightly with age, but this must never dominate over steps/weight/activity.
    public const int AgeReferenceYears = 30;
    public const float AgeAdjustmentPerYear = 0.003f;
    public const float AgeFactorMin = 0.7f;
    public const float AgeFactorMax = 1.3f;

    // ─── Tick cadences ───────────────────────────────────────────────────────────
    public const float EstimateTickIntervalSeconds = 5f;
    public const float ReconciliationIntervalSeconds = 60f;

    // ─── Fake-kcal burst shaping ─────────────────────────────────────────────────
    // Reshapes EstimateFallbackKcal's flat per-tick baseline into irregular integer bursts
    // (see FakeKcalBurstScheduler) so the rounded UI counter doesn't advance by a
    // metronomic +1 on a fixed cadence. Burst size is mostly 1-2 kcal, rarely 3 —
    // weights must sum to <= 1.0 (the remainder is the "roll 3" chance).
    public const double FakeBurstWeightOne = 0.5;
    public const double FakeBurstWeightTwo = 0.4;
    // No FakeBurstWeightThree constant: it's implicitly 1.0 - (WeightOne + WeightTwo) = 0.1.

    // Hard cap on how many fallback ticks a burst may hold the buffer before releasing
    // whatever it has, so a sport with a very low fallback rate can't stall the counter
    // indefinitely. At EstimateTickIntervalSeconds = 5s, 8 ticks is ~40s.
    public const int FakeBurstMaxHoldTicks = 8;

    // ─── Diagnostic logging ──────────────────────────────────────────────────────
    // Independent on/off for the "[KCAL]" trace lines FitnessManager/FakeKcalBurstScheduler emit
    // (real vs fake estimate, Health Connect sync, burst timing). Every call site
    // still goes through LogManager.Log directly (no wrapper), so this only matters when
    // LogManager.IsEnabled is true; flip this to false before a release build to drop the extra
    // per-tick volume without touching LogManager itself.
    public static bool VerboseKcalLogging = true;

    private readonly struct SportMetProfile
    {
        public readonly float CadenceLowSpm, CadenceMidSpm, CadenceHighSpm;
        public readonly float MetLow, MetMid, MetHigh, MetVeryHigh;

        // True for every sport except Running and Soccer, where the phone is reliably on-body
        // and step cadence is a trustworthy signal — all other sports are allowed to use
        // EstimateFallbackKcal's no-step kcal baseline. See EstimateFallbackKcal for the gating
        // rules (permission is checked by the caller, not here).
        public readonly bool AllowKcalFallback;

        public SportMetProfile(float cadenceLowSpm, float cadenceMidSpm, float cadenceHighSpm,
            float metLow, float metMid, float metHigh, float metVeryHigh, bool allowKcalFallback)
        {
            CadenceLowSpm = cadenceLowSpm;
            CadenceMidSpm = cadenceMidSpm;
            CadenceHighSpm = cadenceHighSpm;
            MetLow = metLow;
            MetMid = metMid;
            MetHigh = metHigh;
            MetVeryHigh = metVeryHigh;
            AllowKcalFallback = allowKcalFallback;
        }
    }

    // The only place per-sport data is assembled — adding a 17th sport later means one const
    // block above + one entry here, GetMet's logic never changes.
    private static readonly Dictionary<SportActivityType, SportMetProfile> SportProfiles = new()
    {
        [SportActivityType.Running] = new SportMetProfile(RunCadenceLowSpm, RunCadenceMidSpm, RunCadenceHighSpm, MetRunLow, MetRunMid, MetRunHigh, MetRunVeryHigh, allowKcalFallback: false),
        [SportActivityType.Cycling] = new SportMetProfile(CyclingCadenceLowSpm, CyclingCadenceMidSpm, CyclingCadenceHighSpm, MetCyclingLow, MetCyclingMid, MetCyclingHigh, MetCyclingVeryHigh, allowKcalFallback: true),
        [SportActivityType.Swim] = new SportMetProfile(SwimCadenceLowSpm, SwimCadenceMidSpm, SwimCadenceHighSpm, MetSwimLow, MetSwimMid, MetSwimHigh, MetSwimVeryHigh, allowKcalFallback: true),
        [SportActivityType.Strength] = new SportMetProfile(StrengthCadenceLowSpm, StrengthCadenceMidSpm, StrengthCadenceHighSpm, MetStrengthLow, MetStrengthMid, MetStrengthHigh, MetStrengthVeryHigh, allowKcalFallback: true),
        [SportActivityType.Dance] = new SportMetProfile(DanceCadenceLowSpm, DanceCadenceMidSpm, DanceCadenceHighSpm, MetDanceLow, MetDanceMid, MetDanceHigh, MetDanceVeryHigh, allowKcalFallback: true),
        [SportActivityType.Boxing] = new SportMetProfile(BoxingCadenceLowSpm, BoxingCadenceMidSpm, BoxingCadenceHighSpm, MetBoxingLow, MetBoxingMid, MetBoxingHigh, MetBoxingVeryHigh, allowKcalFallback: true),
        [SportActivityType.Tennis] = new SportMetProfile(TennisCadenceLowSpm, TennisCadenceMidSpm, TennisCadenceHighSpm, MetTennisLow, MetTennisMid, MetTennisHigh, MetTennisVeryHigh, allowKcalFallback: true),
        [SportActivityType.Badminton] = new SportMetProfile(BadmintonCadenceLowSpm, BadmintonCadenceMidSpm, BadmintonCadenceHighSpm, MetBadmintonLow, MetBadmintonMid, MetBadmintonHigh, MetBadmintonVeryHigh, allowKcalFallback: true),
        [SportActivityType.Soccer] = new SportMetProfile(SoccerCadenceLowSpm, SoccerCadenceMidSpm, SoccerCadenceHighSpm, MetSoccerLow, MetSoccerMid, MetSoccerHigh, MetSoccerVeryHigh, allowKcalFallback: false),
        [SportActivityType.Pickleball] = new SportMetProfile(PickleballCadenceLowSpm, PickleballCadenceMidSpm, PickleballCadenceHighSpm, MetPickleballLow, MetPickleballMid, MetPickleballHigh, MetPickleballVeryHigh, allowKcalFallback: true),
        [SportActivityType.Volleyball] = new SportMetProfile(VolleyballCadenceLowSpm, VolleyballCadenceMidSpm, VolleyballCadenceHighSpm, MetVolleyballLow, MetVolleyballMid, MetVolleyballHigh, MetVolleyballVeryHigh, allowKcalFallback: true),
        [SportActivityType.Basketball] = new SportMetProfile(BasketballCadenceLowSpm, BasketballCadenceMidSpm, BasketballCadenceHighSpm, MetBasketballLow, MetBasketballMid, MetBasketballHigh, MetBasketballVeryHigh, allowKcalFallback: true),
        [SportActivityType.Skiing] = new SportMetProfile(SkiingCadenceLowSpm, SkiingCadenceMidSpm, SkiingCadenceHighSpm, MetSkiingLow, MetSkiingMid, MetSkiingHigh, MetSkiingVeryHigh, allowKcalFallback: true),
        [SportActivityType.Rowing] = new SportMetProfile(RowingCadenceLowSpm, RowingCadenceMidSpm, RowingCadenceHighSpm, MetRowingLow, MetRowingMid, MetRowingHigh, MetRowingVeryHigh, allowKcalFallback: true),
        [SportActivityType.Climbing] = new SportMetProfile(ClimbingCadenceLowSpm, ClimbingCadenceMidSpm, ClimbingCadenceHighSpm, MetClimbingLow, MetClimbingMid, MetClimbingHigh, MetClimbingVeryHigh, allowKcalFallback: true),
        [SportActivityType.Golf] = new SportMetProfile(GolfCadenceLowSpm, GolfCadenceMidSpm, GolfCadenceHighSpm, MetGolfLow, MetGolfMid, MetGolfHigh, MetGolfVeryHigh, allowKcalFallback: true),
    };

    /// <summary>
    /// Estimates kcal burned over a window from step count and elapsed time, using the
    /// default body-metric profile above. Pure function — no MonoBehaviour/session state.
    /// </summary>
    /// <param name="heightM">
    /// No longer used to select the MET band (cadence replaced the old stride-derived speed
    /// signal) — kept as a parameter for signature stability / possible future distance-based
    /// use, not currently read by this function's body.
    /// </param>
    public static float EstimateKcal(
        int stepsInWindow,
        double windowSeconds,
        float heightM = DefaultHeightM,
        float weightKg = DefaultWeightKg,
        int ageYears = DefaultAgeYears,
        SportActivityType activity = DefaultActivity)
    {
        if (stepsInWindow <= 0 || windowSeconds <= 0)
            return 0f;

        float cadenceSpm = (float)(stepsInWindow / (windowSeconds / 60.0));
        float met = GetMet(activity, cadenceSpm);

        float ageFactor = GetAgeFactor(ageYears);

        float durationHours = (float)(windowSeconds / 3600.0);
        return met * weightKg * durationHours * ageFactor;
    }

    /// <summary>
    /// Last-resort kcal baseline for a zero-step tick, used only by sports where the phone
    /// frequently registers no steps (<see cref="SportMetProfile.AllowKcalFallback"/> — every
    /// sport except Running and Soccer). Deliberately steady: no cadence signal exists on a
    /// zero-step tick, so this uses the sport's mid MET tier (MetMid) rather than guessing an
    /// intensity. Callers are responsible for the permission gate — this stays a pure function like
    /// <see cref="EstimateKcal"/> and does not know about FitnessManager.LastPermissionState;
    /// only call it when calorie permission is Granted.
    /// Returns 0 for windowSeconds &lt;= 0 or for sports with AllowKcalFallback == false.
    /// </summary>
    public static float EstimateFallbackKcal(
        double windowSeconds,
        float weightKg = DefaultWeightKg,
        int ageYears = DefaultAgeYears,
        SportActivityType activity = DefaultActivity)
    {
        if (windowSeconds <= 0)
            return 0f;

        var profile = SportProfiles.TryGetValue(activity, out var p) ? p : SportProfiles[DefaultActivity];
        if (!profile.AllowKcalFallback)
            return 0f;

        float ageFactor = GetAgeFactor(ageYears);
        float durationHours = (float)(windowSeconds / 3600.0);
        return profile.MetMid * weightKg * durationHours * ageFactor;
    }

    /// <summary>
    /// Diagnostic-only: renders the same intermediate values EstimateKcal(...) computes
    /// (cadence, MET, age factor) into a human-readable trace line for "[KCAL]" logging —
    /// never used by the estimate math itself, so it can't drift from EstimateKcal's actual
    /// formula (both call the same private GetMet/GetAgeFactor helpers).
    /// </summary>
    public static string DescribeEstimate(
        int stepsInWindow,
        double windowSeconds,
        float weightKg = DefaultWeightKg,
        int ageYears = DefaultAgeYears,
        SportActivityType activity = DefaultActivity)
    {
        if (stepsInWindow <= 0 || windowSeconds <= 0)
            return $"steps={stepsInWindow} windowSeconds={windowSeconds:F1} → kcal=0 (no steps/window)";

        float cadenceSpm = (float)(stepsInWindow / (windowSeconds / 60.0));
        float met = GetMet(activity, cadenceSpm);
        float ageFactor = GetAgeFactor(ageYears);

        float durationHours = (float)(windowSeconds / 3600.0);
        float kcal = met * weightKg * durationHours * ageFactor;
        return $"activity={activity} cadence={cadenceSpm:F1}spm met={met:F1} ageFactor={ageFactor:F2} → kcal={kcal:F2}";
    }

    /// <summary>
    /// Diagnostic-only: renders the same intermediate values EstimateFallbackKcal(...) computes
    /// into a human-readable trace line for "[KCAL]" logging — mirrors DescribeEstimate above,
    /// same no-drift guarantee via the shared private helpers.
    /// </summary>
    public static string DescribeFallback(
        double windowSeconds,
        float weightKg = DefaultWeightKg,
        int ageYears = DefaultAgeYears,
        SportActivityType activity = DefaultActivity)
    {
        if (windowSeconds <= 0)
            return $"windowSeconds={windowSeconds:F1} → baseline=0 (no window)";

        var profile = SportProfiles.TryGetValue(activity, out var p) ? p : SportProfiles[DefaultActivity];
        if (!profile.AllowKcalFallback)
            return $"activity={activity} allowFallback=false → baseline=0";

        float ageFactor = GetAgeFactor(ageYears);
        float durationHours = (float)(windowSeconds / 3600.0);
        float baseline = profile.MetMid * weightKg * durationHours * ageFactor;
        return $"activity={activity} metMid={profile.MetMid:F1} ageFactor={ageFactor:F2} allowFallback=true → baseline={baseline:F2}kcal";
    }

    /// <summary>
    /// Maps MeditationManager.sportMode's plain string (e.g. "Golf") to SportActivityType,
    /// falling back to DefaultActivity (Running) for null/empty/unrecognized values — matches
    /// SportPopup's own default so an unrecognized sport never silently zeroes out the estimate.
    /// </summary>
    public static SportActivityType ParseSportOrDefault(string sportName)
    {
        if (!string.IsNullOrEmpty(sportName)
            && Enum.TryParse(sportName, ignoreCase: true, out SportActivityType parsed))
            return parsed;
        return DefaultActivity;
    }

    private static float GetAgeFactor(int ageYears)
    {
        float ageFactor = 1.0f - (ageYears - AgeReferenceYears) * AgeAdjustmentPerYear;
        return Clamp(ageFactor, AgeFactorMin, AgeFactorMax);
    }

    private static float GetMet(SportActivityType activity, float cadenceSpm)
    {
        var profile = SportProfiles.TryGetValue(activity, out var p) ? p : SportProfiles[DefaultActivity];
        if (cadenceSpm < profile.CadenceLowSpm) return profile.MetLow;
        if (cadenceSpm < profile.CadenceMidSpm) return profile.MetMid;
        if (cadenceSpm < profile.CadenceHighSpm) return profile.MetHigh;
        return profile.MetVeryHigh;
    }

    private static float Clamp(float value, float min, float max) =>
        value < min ? min : (value > max ? max : value);
}
