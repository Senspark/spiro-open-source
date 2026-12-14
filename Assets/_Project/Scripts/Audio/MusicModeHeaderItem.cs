using System;
using System.Collections;
using Spiro.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

/// <summary>
/// Section header row in <see cref="MusicPopup"/>'s track list (e.g. "Focus", "Relax"). Optionally
/// shows a "download all" button that downloads every not-yet-downloaded track in its section.
/// While the batch runs it swaps the button for <see cref="downloadIndicator"/>, whose
/// <see cref="downloadIcon"/> fill + <see cref="downloadTxt"/> show a
/// <c>{downloaded}/{total}</c> counter (total = the available tracks the batch covers — the caller
/// never includes premium-locked tracks for a free user). When the batch finishes it flashes
/// <see cref="downloadDone"/> for <see cref="DownloadDoneHold"/>s, then hides it.
/// Unlike <see cref="MusicTrackItem"/> there's no delete button and no tap-anywhere-to-start: only
/// the button itself starts the download.
/// </summary>
public class MusicModeHeaderItem : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI headerText;
    [SerializeField] private Button downloadAllButton;
    [SerializeField] private GameObject downloadIndicator;
    [SerializeField] private Image downloadIcon;   // radial/linear fill; fillAmount follows downloaded/total
    [SerializeField] private TextMeshProUGUI downloadTxt;
    [SerializeField] private GameObject downloadDone;

    // How long downloadDone stays up after a finished batch before it's hidden.
    private const float DownloadDoneHold = 2f;

    private LocalizedText _localized;
    private Action _onDownloadAll;
    private bool _visible;
    private bool _isDownloading;
    private Coroutine _doneRoutine;

    private void Awake()
    {
        _localized = headerText != null ? headerText.GetComponent<LocalizedText>() : null;
        if (downloadAllButton) downloadAllButton.onClick.AddListener(OnDownloadAllClicked);
    }

    private void OnDestroy()
    {
        if (downloadAllButton) downloadAllButton.onClick.RemoveListener(OnDownloadAllClicked);
    }

    private void OnDownloadAllClicked()
    {
        VibrationHelper.Vibrate();
        _onDownloadAll?.Invoke();
    }

    /// <summary>Sets the header label from a real localization key (e.g. "focus", "relax").</summary>
    public void SetLabelKey(string localizationKey)
    {
        if (_localized != null) _localized.SetText(localizationKey);
        else if (headerText) headerText.text = localizationKey;
    }

    /// <summary>Shows/hides the "download all" button for this section (idle state) and sets its
    /// handler. Pass <paramref name="visible"/> false (with a null handler) when the section has
    /// nothing left to download — free users, built-in-only sections, or a premium section that's
    /// fully downloaded.</summary>
    public void SetDownloadAll(bool visible, Action onDownloadAll)
    {
        _visible = visible;
        _onDownloadAll = onDownloadAll;
        ShowIdle();
    }

    /// <summary>Enters the downloading state: hides the button and shows the indicator at 0/<paramref name="total"/>.</summary>
    public void BeginDownloadAll(int total)
    {
        StopDoneRoutine();
        _isDownloading = true;
        if (downloadAllButton) downloadAllButton.gameObject.SetActive(false);
        if (downloadDone) downloadDone.SetActive(false);
        if (downloadIndicator) downloadIndicator.SetActive(true);
        SetProgress(0, total);
    }

    /// <summary>Updates the downloading indicator to <paramref name="downloaded"/>/<paramref name="total"/>.</summary>
    public void SetDownloadProgress(int downloaded, int total)
    {
        if (!_isDownloading) return;
        SetProgress(downloaded, total);
    }

    /// <summary>Batch finished: hide the indicator, flash the "done" visual for
    /// <see cref="DownloadDoneHold"/>s, then hide it and invoke <paramref name="onDoneHidden"/> so
    /// the caller can re-evaluate the idle button (e.g. restore it if some tracks failed and still
    /// show retry).</summary>
    public void CompleteDownloadAll(Action onDoneHidden = null)
    {
        _isDownloading = false;
        if (downloadIndicator) downloadIndicator.SetActive(false);
        if (downloadAllButton) downloadAllButton.gameObject.SetActive(false);
        StartDoneRoutine(onDoneHidden);
    }

    // Idle: show the button if visible; no indicator, no done tick.
    private void ShowIdle()
    {
        StopDoneRoutine();
        _isDownloading = false;
        if (downloadIndicator) downloadIndicator.SetActive(false);
        if (downloadDone) downloadDone.SetActive(false);
        if (downloadAllButton) downloadAllButton.gameObject.SetActive(_visible);
    }

    // Drives both the counter text and the fill image together so the icon's fillAmount always
    // matches the value shown in downloadTxt.
    private void SetProgress(int downloaded, int total)
    {
        if (downloadTxt) downloadTxt.text = $"{downloaded}/{total}";
        if (downloadIcon) downloadIcon.fillAmount = total > 0 ? (float)downloaded / total : 0f;
    }

    private void StartDoneRoutine(Action onDoneHidden)
    {
        StopDoneRoutine();
        if (downloadDone) downloadDone.SetActive(true);
        if (isActiveAndEnabled)
        {
            _doneRoutine = StartCoroutine(DoneThenHide(onDoneHidden));
        }
        else
        {
            // Can't run a coroutine while inactive — skip straight to the hidden/idle result.
            if (downloadDone) downloadDone.SetActive(false);
            onDoneHidden?.Invoke();
        }
    }

    private IEnumerator DoneThenHide(Action onDoneHidden)
    {
        yield return new WaitForSeconds(DownloadDoneHold);
        if (downloadDone) downloadDone.SetActive(false);
        _doneRoutine = null;
        onDoneHidden?.Invoke();
    }

    private void StopDoneRoutine()
    {
        if (_doneRoutine != null)
        {
            StopCoroutine(_doneRoutine);
            _doneRoutine = null;
        }
    }
}