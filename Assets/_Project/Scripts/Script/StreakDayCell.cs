using UnityEngine;
using TMPro;
using Spiro.Localization;

public class StreakDayCell : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI dayTxt;
    [SerializeField] private GameObject dayChecked;
    [SerializeField] private GameObject dayFreeze;
    [SerializeField] private GameObject dayRecovery;
    [SerializeField] private Animation streakCheck;

    private LocalizedText _dayTxtLocalized;
    private bool _localizedResolved;

    // Resolved lazily (rather than in Awake) so it works regardless of when the popup first
    // activates this cell — the day label is only ever set through SetDay().
    private LocalizedText DayTxtLocalized
    {
        get
        {
            if (!_localizedResolved)
            {
                _dayTxtLocalized = dayTxt != null ? dayTxt.GetComponent<LocalizedText>() : null;
                _localizedResolved = true;
            }
            return _dayTxtLocalized;
        }
    }

    /// <summary>
    /// Set this cell's localized day label and whether the day is checked (completed).
    /// <paramref name="dayKey"/> is a localization key (e.g. "mon", "tue", …).
    /// </summary>
    public void SetDay(string dayKey, bool isChecked = false, bool isFreeze = false, bool isRecovery = false)
    {
        if (dayTxt != null)
        {
            var localized = DayTxtLocalized;
            if (localized != null) localized.SetText(dayKey);
            else dayTxt.text = LocalizationService.Resolve(dayKey) ?? dayKey;
        }

        dayChecked.SetActive(isChecked);
        dayFreeze.SetActive(isFreeze);
        dayRecovery.SetActive(isRecovery);

        // A Checked day shows the completed check at rest (the animation's last frame). The newest
        // Checked day is the only one that should animate the check in; StreakPopupController rewinds
        // it to frame 0 via ResetCheckAnimation right after this and pops it with PlayCheckAnimation,
        // so snapping to the end here is correct for every other (older) Checked cell.
        if (isChecked) SetCheckAnimationToEnd();
    }

    /// <summary>
    /// Hold the check-in animation on its last frame (the fully-checked pose) without playing it, so
    /// an already-completed day shows the check statically. Counterpart to <see cref="ResetCheckAnimation"/>.
    /// </summary>
    public void SetCheckAnimationToEnd()
    {
        if (streakCheck == null || streakCheck.clip == null) return;
        var clipName = streakCheck.clip.name;
        streakCheck.Play(clipName);
        streakCheck[clipName].time = streakCheck[clipName].length;
        streakCheck.Sample();
        streakCheck.Stop();
    }

    /// <summary>
    /// Hold the check-in animation on its first frame (the hidden/at-rest pose) so the check can be
    /// popped in later via <see cref="PlayCheckAnimation"/>. Used by StreakPopupController for the
    /// newest Checked day so its check appears only after the count-up finishes.
    /// </summary>
    public void ResetCheckAnimation()
    {
        if (streakCheck == null || streakCheck.clip == null) return;
        var clipName = streakCheck.clip.name;
        streakCheck.Play(clipName);
        streakCheck[clipName].time = 0f;
        streakCheck.Sample();
        streakCheck.Stop();
    }

    /// <summary>
    /// Play the check-in animation from the start (see <see cref="ResetCheckAnimation"/>).
    /// </summary>
    public void PlayCheckAnimation()
    {
        if (streakCheck == null || streakCheck.clip == null) return;
        streakCheck.Play(streakCheck.clip.name);
    }
}