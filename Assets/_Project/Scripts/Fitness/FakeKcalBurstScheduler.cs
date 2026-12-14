using System;

/// <summary>
/// Reshapes the flat, per-tick <see cref="FitnessEstimateConfig.EstimateFallbackKcal"/> baseline
/// into irregular integer bursts so the UI's rounded kcal counter (see
/// MeditateController.OnCaloriesUpdatedHandler, "{kcal:N0}") advances the way a real sensor feed
/// would — hold for a few ticks, then jump — instead of a metronomic +1 every tick. Every fed-in
/// kcal is eventually released (nothing is dropped), so the long-run total and the reconciliation
/// math in FitnessManager.ApplyEstimateIncrement / RunReconciliationTick are unaffected — only the
/// visible cadence of the fake increments changes. See "Fake-kcal fallback for sensor-blind
/// sports" in docs/fitness_calories.md.
/// Foreground-use only: FitnessManager.ApplyBackgroundCatchUp applies its whole-window fallback
/// directly, without going through this scheduler.
/// </summary>
public class FakeKcalBurstScheduler
{
    private readonly Random _random = new();
    private float _buffer;
    private int _currentTarget;
    private int _holdTicks;
    private bool _hasTarget;
    private bool _firstRelease = true;

    /// <summary>Feeds this tick's steady baseline increment into the buffer and returns the
    /// amount to actually release now (0 while holding, otherwise an integer burst).</summary>
    public float Feed(float baselineIncrement)
    {
        _buffer += baselineIncrement;

        if (!_hasTarget)
        {
            // The very first release of a session fires on the first tick that can afford it,
            // rather than making the player wait through a full held cycle before anything
            // appears — see plan rationale in fitness_calories.md.
            _currentTarget = _firstRelease ? 1 : RollBurstSize();
            _hasTarget = true;
            _holdTicks = 0;
        }

        _holdTicks++;
        bool bufferReady = _buffer >= _currentTarget;
        bool holdCapped = _holdTicks >= FitnessEstimateConfig.FakeBurstMaxHoldTicks;
        if (!bufferReady && !holdCapped)
        {
            if (FitnessEstimateConfig.VerboseKcalLogging)
                LogManager.Log($"[KCAL] FakeKcalBurstScheduler.Feed: HOLD buffer={_buffer:F2}/target={_currentTarget} holdTicks={_holdTicks}/{FitnessEstimateConfig.FakeBurstMaxHoldTicks}");
            return 0f;
        }

        float release = holdCapped
            ? MathF.Min(_currentTarget, MathF.Floor(_buffer))
            : _currentTarget;
        if (release <= 0f)
        {
            if (FitnessEstimateConfig.VerboseKcalLogging)
                LogManager.Log($"[KCAL] FakeKcalBurstScheduler.Feed: HOLD (hold-capped but buffer={_buffer:F2} can't afford 1 kcal yet)");
            return 0f; // capped out before the buffer could afford even 1 kcal — keep holding
        }

        _buffer -= release;
        _hasTarget = false;
        _firstRelease = false;
        if (FitnessEstimateConfig.VerboseKcalLogging)
            LogManager.Log($"[KCAL] FakeKcalBurstScheduler.Feed: RELEASE burst={release} (holdCapped={holdCapped}) remainingBuffer={_buffer:F2}");
        return release;
    }

    /// <summary>Returns and clears any kcal still banked but not yet released — call once when
    /// a session ends so a partially-filled burst isn't silently lost from the final total.</summary>
    public float Flush()
    {
        float remaining = _buffer;
        _buffer = 0f;
        _hasTarget = false;
        _holdTicks = 0;
        if (FitnessEstimateConfig.VerboseKcalLogging && remaining > 0f)
            LogManager.Log($"[KCAL] FakeKcalBurstScheduler.Flush: releasing banked remainder={remaining:F2}");
        return remaining;
    }

    /// <summary>Clears all state for a fresh session.</summary>
    public void Reset()
    {
        _buffer = 0f;
        _hasTarget = false;
        _holdTicks = 0;
        _firstRelease = true;
    }

    private int RollBurstSize()
    {
        double roll = _random.NextDouble();
        if (roll < FitnessEstimateConfig.FakeBurstWeightOne)
            return 1;
        if (roll < FitnessEstimateConfig.FakeBurstWeightOne + FitnessEstimateConfig.FakeBurstWeightTwo)
            return 2;
        return 3;
    }
}
