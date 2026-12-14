using System.Collections.Generic;
using DG.Tweening;
using Spine.Unity;
using UnityEngine;
using TMPro;
using Spiro.Localization;
using Spiro.Shared;
using Spiro.Meditation;
using UnityEngine.UI;
using Utilities;

public class StreakPopupController : MonoBehaviour
{
    [SerializeField] private StreakRewardController streakReward;
    [SerializeField] private RewardPopupController rewardPopup;
    [SerializeField] private SkeletonGraphic skeleton;
    [SerializeField] private TextMeshProUGUI streakCountCur;
    [SerializeField] private TextMeshProUGUI streakCountPrev;
    [SerializeField] private Animation maskCount;
    [SerializeField] private TextMeshProUGUI streakLabel;
    [SerializeField] private TextMeshProUGUI quote;
    [SerializeField] private StreakDayCell[] streakDays;
    [SerializeField] private CanvasGroup canvas;
    [SerializeField] private RectTransform flame;
    [SerializeField] private RectTransform startPos;
    [SerializeField] private RectTransform endPos;
    [SerializeField] private Button continueBtn;

    [SerializeField] private float moveDuration = 0.5f;

    private readonly string[] streak1Quotes = new[]
    {
        "great_start",
        "nice_start_keep_it_going",
        "day_one_done_great_job",
        "you_started_something_good",
        "first_step_unlocked",
        "you_did_it_today",
        "a_strong_beginning",
        "that_is_a_great_first_day",
        "you_showed_up_awesome",
        "day_one_complete"
    };

    private readonly string[] streak2Quotes = new[]
    {
        "you_are_on_a_roll",
        "streak_growing_nicely",
        "look_who_came_back",
        "another_day_nicely_done",
        "keep_that_streak_alive",
        "you_are_doing_great",
        "consistency_looks_good_on_you",
        "still_going_strong",
        "that_streak_suits_you",
        "you_came_back_again",
        "progress_unlocked",
        "nice_commitment_today",
        "one_more_day_checked",
        "you_did_not_miss_today",
        "streak_secured_well_done",
        "keep_the_momentum_going",
        "showing_up_again_nice",
        "you_are_building_something_great",
        "another_win_for_you",
        "see_you_again_tomorrow"
    };

    private readonly string[] days = { "sun", "mon", "tue", "wed", "thu", "fri", "sat" };

    private LocalizedText _streakLabelLocalized;
    private LocalizedText _quoteLocalized;

    // True when this popup was handed off from the freeze popup (playIgnite == false). In that case
    // Continue first plays the flame's one-shot Unignited animation before advancing.
    private bool _shownFromFreeze;

    private void Awake()
    {
        _streakLabelLocalized = streakLabel != null ? streakLabel.GetComponent<LocalizedText>() : null;
        _quoteLocalized = quote != null ? quote.GetComponent<LocalizedText>() : null;
    }

    private void OnEnable()
    {
        // Reset the state the dismiss animation mutates so re-opening the popup starts clean:
        // fully-opaque canvas, an interactable Continue button, and the flame back at its start.
        ResetDismissState();
    }

    private void OnDisable()
    {
        // Kill any in-flight dismiss tweens and restore the opaque canvas so the next open isn't
        // left mid-fade.
        if (canvas != null) { canvas.DOKill(); canvas.alpha = 1f; }
        if (flame != null) flame.DOKill();
    }

    // Restore the pieces the freeze-dismiss animation changes to their at-rest values.
    private void ResetDismissState()
    {
        if (canvas != null) { canvas.DOKill(); canvas.alpha = 1f; }
        if (continueBtn != null) continueBtn.interactable = true;
        if (flame != null)
        {
            flame.DOKill();
            flame.gameObject.SetActive(true);
            if (startPos != null) flame.localPosition = startPos.localPosition;
        }
    }

    // playIgnite: play the one-shot Ignited animation before the Idle loop. The freeze popup hands off
    // to this popup after its own flame animation, so it passes false — the flame is already lit and we
    // only want the Idle loop.
    public void ShowStreakPopup(bool playIgnite = true)
    {
        _shownFromFreeze = !playIgnite;

        // Hide any meditation-flow popups that may still be open behind the daily reward popup.
        if (PopupManager.Instance != null)
        {
            PopupManager.Instance.HideSportPopup();
            PopupManager.Instance.HideManualPopup();
            PopupManager.Instance.HideMusicPopup();
            PopupManager.Instance.HideEffect();
        }

        // Dismiss any DropPopup toast still on screen. The session-end path already emits this once
        // (MeditateController.IncrementMeditateDoneCount), but a toast can still be triggered after
        // that — the reward flow awaits the calorie query before getting here — so it would otherwise
        // linger on top of this popup.
        EventManager.Instance.Emit(EventKey.HidePopupFull);

        gameObject.SetActive(true);
        // Explicit reset in case the popup was already active (OnEnable wouldn't re-fire then).
        ResetDismissState();

        int streak = MeditationManager.Instance.streak;

        // Display flame animation. When handed off from the freeze popup the flame is already lit, so
        // skip the one-shot Ignited and run the Idle loop directly.
        if (playIgnite)
        {
            skeleton.AnimationState.Data.SetMix("03-Burn", "05-Ignited", 0.25f);
            skeleton.AnimationState.SetAnimation(0, "05-Ignited", false);
            skeleton.AnimationState.AddAnimation(0, "03-Burn", true, 0f);
        }
        else
        {
            // Handed off from freeze: the flame is already lit, so run 03-Burn directly. The previous
            // dismiss ended on the one-shot 06-Unignited, which leaves the flame's bones scaled down.
            // Clear the track and reset to the setup pose first so 03-Burn starts fresh from the full
            // pose with no incoming mix — otherwise Spine blends from that small leftover pose into
            // 03-Burn and the flame visibly "scales up". (RectTransform scale is untouched; this is a
            // skeleton-pose blend, not a transform scale.)
            skeleton.AnimationState.ClearTracks();
            skeleton.Skeleton.SetToSetupPose();
            skeleton.AnimationState.SetAnimation(0, "03-Burn", true);

            // Bake the 03-Burn pose and rebuild the mesh right now. OnDisable cleared the mesh when the
            // flame was hidden, and the SkeletonGraphic won't apply the new pose until its own
            // Update/LateUpdate at end of frame — so without this the first rendered frame flickers the
            // stale (small) 06-Unignited mesh. Update(0) applies the pose; LateUpdate() rebuilds the mesh.
            skeleton.Update(0f);
            skeleton.LateUpdate();
        }

        if (streakCountCur) streakCountCur.text = streak.ToString();

        // Animate the count-up: show the previous number (streak - 1) behind the mask. Reset the mask to
        // its start pose now by sampling StreakCount at time 0 (StreakCountEnd is the revealed
        // pose), so a re-open begins clean, then after a 1s beat play StreakCount to wipe and
        // reveal the new streak count.
        if (streakCountPrev) streakCountPrev.text = (streak - 1).ToString();
        if (maskCount)
        {
            maskCount.Play("StreakCount");
            maskCount["StreakCount"].time = 0f;
            maskCount.Sample();
            maskCount.Stop();
            DOVirtual.DelayedCall(1f, () => { if (maskCount) maskCount.Play("StreakCount"); });
        }

        if (streakLabel)
        {
            var streakLabelKey = "day_streak";
            if (_streakLabelLocalized != null) _streakLabelLocalized.SetText(streakLabelKey);
            else streakLabel.text = LocalizationService.Resolve(streakLabelKey) ?? streakLabelKey;
        }

        if (quote)
        {
            var quoteKey = streak == 1
                ? streak1Quotes[Random.Range(0, streak1Quotes.Length)]
                : streak2Quotes[Random.Range(0, streak2Quotes.Length)];
            if (_quoteLocalized != null) _quoteLocalized.SetText(quoteKey, TextCaseOption.UpperFirst);
            else quote.text = LocalizationService.Resolve(quoteKey, TextCaseOption.UpperFirst) ?? quoteKey;
        }

        int todayIndex = (int)(System.DateTime.Now + StreakManager.DebugTimeOffset).DayOfWeek; // 0 = SUN ... 6 = SAT

        // Per-day status (UnChecked/Checked/Freeze/Recovery) for the latest 7 days, oldest → newest.
        // Freeze/Recovery days occupy a slot but don't add to the streak count, so the array — not
        // `streak` — decides which cells are filled and how. e.g. streak 3 can be [1,1,1,0,0,0,0]
        // (3 checked) or [1,1,2,2,1,0,0] (checked/freeze mix that still spans 5 days).
        int[] dayStatus = StreakManager.Instance != null
            ? StreakManager.Instance.GetDaysStatus()
            : BuildCheckedDays(streak);

        // How many Checked days the window actually shows. `streak` counts every day of the current
        // run (freeze/recovery preserve it without being Checked), so when `streak` exceeds the
        // Checked cells here, part of the run is older than this 7-day window — the window can't hold
        // it, so we fall back to a fixed Mon→Sun calendar week. When they match, the whole run fits
        // and we anchor today at its last filled cell.
        int checkedCount = CheckedCount(dayStatus);
        
        int daysSinceLast = 0;
        if (StreakManager.Instance != null)
        {
            var lastDate = StreakManager.Instance.GetMeditationLastDate();
            if (!string.IsNullOrEmpty(lastDate))
            {
                daysSinceLast = StreakManager.DaysPassed(lastDate, StreakManager.TodayUtc());
            }
        }

        // Display index of the newest Checked cell (today's just-completed day). Tracked as the cells
        // are filled below so we can pop its check-in animation after the count-up.
        int lastCheckedCell = -1;

        if (streak <= checkedCount)
        {
            // Today sits at the LAST filled (non-UnChecked) cell — because freeze/recovery days take a
            // slot without advancing the streak, that can be further right than (streak - 1). Labels
            // are walked backward from today so cell 0 is the oldest day of the window; each cell's
            // status comes straight from dayStatus[i]. (((x % 7) + 7) % 7) keeps the index positive.
            int lastFilled = LastFilledIndex(dayStatus);
            if (lastFilled < 0) lastFilled = Mathf.Clamp(streak - 1, 0, days.Length - 1);
            
            int startDayIndex = todayIndex - daysSinceLast - lastFilled;
            for (int i = 0; i < days.Length; i++)
            {
                int dayIndex = (((startDayIndex + i) % 7) + 7) % 7;
                var status = StatusAt(dayStatus, i);
                SetDayCell(i, days[dayIndex], status);
                if (status == StreakDayStatus.Checked) lastCheckedCell = i;
            }
        }
        else
        {
            // Streak overflows the 7-day window: show a fixed Mon->Sun calendar week. Columns are
            // Monday (col 0) .. Sunday (col 6); todayCol maps today's DayOfWeek onto that Monday-first
            // index. This week's days up to and including today take the most recent dayStatus entries
            // (the last one is today, one step back per earlier column); days after today are UnChecked.
            int todayCol = (todayIndex + 6) % 7; // Sun(0)->6, Mon(1)->0, ... Sat(6)->5
            for (int i = 0; i < days.Length; i++)
            {
                int weekday = (i + 1) % 7; // col 0 = Mon(1) .. col 5 = Sat(6) .. col 6 = Sun(0)
                StreakDayStatus status = i <= todayCol
                    ? StatusAt(dayStatus, dayStatus.Length - 1 - (todayCol - i))
                    : StreakDayStatus.UnChecked;
                SetDayCell(i, days[weekday], status);
                if (status == StreakDayStatus.Checked) lastCheckedCell = i;
            }
        }

        // Newest Checked day (today): hold its check-in animation on the first frame now so the check
        // stays hidden, then pop it in right after the count-up (StreakCount) finishes. The count-up
        // itself starts after a 1s beat (see the maskCount block above), so we wait 1s + its length.
        if (lastCheckedCell >= 0 && streakDays != null
            && lastCheckedCell < streakDays.Length && streakDays[lastCheckedCell] != null)
        {
            var checkedCell = streakDays[lastCheckedCell];
            checkedCell.ResetCheckAnimation();

            float countLength = maskCount != null && maskCount["StreakCount"] != null
                ? maskCount["StreakCount"].length
                : 0f;
            DOVirtual.DelayedCall(1f + countLength, () =>
            {
                if (checkedCell != null) checkedCell.PlayCheckAnimation();
            });
        }

        // NOTE: the weekly "perfect week" MasterOfConsistency award is no longer granted here. It is
        // now evaluated at check-time in StreakManager.IncreaseStreak (7 consecutive Checked days,
        // anchored on firstDayChecked), so it fires the moment the 7th day is completed rather than on
        // a Sunday popup open. See docs/streak.md § Weekly perfect-week award.

        AnalyticsManager.Instance?.LogEvent(AnalyticEvent.ViewStreak, new Dictionary<string, object>
        {
            { "streak_count", streak }
        });
    }

    private void SetDayCell(int index, string dayKey, StreakDayStatus status)
    {
        if (streakDays == null || index >= streakDays.Length || streakDays[index] == null) return;
        streakDays[index].SetDay(dayKey,
            isChecked:  status == StreakDayStatus.Checked,
            isFreeze:   status == StreakDayStatus.Freeze,
            isRecovery: status == StreakDayStatus.Recovery);
    }

    // Status value at `index`, cast to the enum; UnChecked when out of range.
    private static StreakDayStatus StatusAt(int[] status, int index)
    {
        if (status == null || index < 0 || index >= status.Length) return StreakDayStatus.UnChecked;
        return (StreakDayStatus)status[index];
    }

    // Count of Checked days in the window (excludes UnChecked/Freeze/Recovery).
    private static int CheckedCount(int[] status)
    {
        int count = 0;
        if (status != null)
            for (int i = 0; i < status.Length; i++)
                if (status[i] == (int)StreakDayStatus.Checked) count++;
        return count;
    }

    // Index of the most recent non-UnChecked day (where "today" sits), or -1 if none are filled.
    private static int LastFilledIndex(int[] status)
    {
        int last = -1;
        if (status != null)
            for (int i = 0; i < status.Length; i++)
                if (status[i] != (int)StreakDayStatus.UnChecked) last = i;
        return last;
    }

    // Fallback when StreakManager is unavailable: first `streak` days Checked, the rest UnChecked.
    private static int[] BuildCheckedDays(int streak)
    {
        var days = new int[StreakManager.DaysHistoryLength];
        for (int i = 0; i < days.Length; i++)
            days[i] = i < streak ? (int)StreakDayStatus.Checked : (int)StreakDayStatus.UnChecked;
        return days;
    }

    public void OnContinueBtnClicked()
    {
        VibrationHelper.Vibrate();

        // When handed off from the freeze popup, play the dismiss animation before advancing: fade the
        // popup out, fly the flame from start to end while the one-shot Unignited animation plays, then
        // wait 1s and show the next popup. The button stays disabled the whole time (re-enabled on the
        // next open via OnEnable) to avoid spam-clicking.
        if (_shownFromFreeze)
        {
            if (continueBtn) continueBtn.interactable = false;

            // 1) Fade the whole popup out.
            if (canvas != null) canvas.DOFade(0f, moveDuration);

            // 2) Move the flame from start to end alongside the Unignited animation.
            if (flame != null && endPos != null)
                flame.DOLocalMove(endPos.localPosition, moveDuration);

            skeleton.AnimationState.Data.SetMix("03-Burn", "06-Unignited", 0.25f);
            var entry = skeleton.AnimationState.SetAnimation(0, "06-Unignited", false);
            VibrationHelper.VibrateForSeconds(2f);

            // 3) After the Unignited animation finishes, hide the flame, then wait 1s before showing
            // the next popup. (The next open resets the skeleton to its setup pose before playing
            // 03-Burn — see ShowStreakPopup — so there's no need to bake a pose here.)
            entry.Complete += _ =>
            {
                if (flame != null) flame.gameObject.SetActive(false);
                DOVirtual.DelayedCall(1f, ProceedToNextPopup);
            };
            return;
        }

        ProceedToNextPopup();
    }

    private void ProceedToNextPopup()
    {
        int streak = MeditationManager.Instance.streak;
        TutorialStepAnalytics.TrackInteraction("StreakPanelContinue", new Dictionary<string, object>
        {
            { "streak", streak },
        }); // no-op outside the tutorial
        if (streak % 5 == 0)
        {
            AnalyticsManager.Instance?.LogEvent(AnalyticEvent.StreakMilestone, new Dictionary<string, object>
            {
                { "streak_count", streak }
            });
            streakReward.ShowStreakReward();
        }
        else
            rewardPopup.ShowRewardPopup();

        gameObject.SetActive(false);
    }
}
