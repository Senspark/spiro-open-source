using System;
using System.Collections;
using System.Collections.Generic;
using Spiro.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

/// <summary>
/// Single row in <see cref="MusicPopup"/>'s track list. One prefab, several mutually-exclusive
/// status visuals driven through <see cref="ShowStatus"/> — exactly one is ever active at a time:
///   - <see cref="DownloadStatus.Download"/>: download button (downloadable track, premium user).
///   - <see cref="DownloadStatus.Downloading"/>: <see cref="downloadIndicator"/> with a radial/linear
///     fill <see cref="downloadIcon"/> whose fillAmount tracks the simulated 0→99% shown in <see cref="downloadTxt"/>.
///   - <see cref="DownloadStatus.Failed"/>: <see cref="retryButton"/> to try the download again.
///   - <see cref="DownloadStatus.Done"/>: <see cref="downloadDone"/>, shown for
///     <see cref="DownloadDoneHold"/> then it flips to Ready.
///   - <see cref="DownloadStatus.Ready"/>: <see cref="readyIcon"/> (built-in / already-downloaded).
///   - <see cref="DownloadStatus.Locked"/>: <see cref="lockIcon"/> (premium-gated, not unlocked).
/// <see cref="selectedFrame"/> (current track) is independent of the status group.
/// <see cref="backgroundImage"/> always shows the artwork for the track's <see cref="AudioMode"/>
/// (from Resources/meditation/music), identical for every track in that mode.
/// </summary>
public class MusicTrackItem : MonoBehaviour
{
    [SerializeField] private Button rowButton;
    [SerializeField] private Image backgroundImage;
    [SerializeField] private GameObject selectedFrame;
    [SerializeField] private GameObject readyIcon;
    [SerializeField] private TextMeshProUGUI trackNameText;
    [SerializeField] private Button downloadButton;
    [SerializeField] private GameObject downloadIndicator;
    [SerializeField] private Image downloadIcon;   // radial/linear fill; fillAmount follows the % in downloadTxt
    [SerializeField] private TextMeshProUGUI downloadTxt;
    [SerializeField] private Button retryButton;
    [SerializeField] private GameObject downloadDone;
    [SerializeField] private GameObject lockIcon;

    // Status visuals shown one at a time. Which GameObjects/buttons each enables lives in ShowStatus.
    private enum DownloadStatus { None, Download, Downloading, Failed, Done, Ready, Locked }
    private DownloadStatus _status = DownloadStatus.None;

    // No real byte-level progress exists in the download stack, so the % is simulated: it climbs
    // 0→99 over this window (which matches MusicPopup.MinDownloadLoadingDuration) and holds at 99
    // until the real download finishes and the row flips to Done.
    private const float ProgressSimDuration = 2f;
    // How long downloadDone stays up after a successful download before switching to readyIcon.
    private const float DownloadDoneHold = 2f;

    // Marquee lives on the same GameObject as trackNameText (see TMPMarqueeScroller's own setup
    // doc). Only the selected/currently-playing row should auto-scroll its name.
    private TMPMarqueeScroller _trackNameScroller;

    // Mode artwork is identical for every track in that mode, so cache it per mode instead of
    // hitting Resources.Load for every row spawned in the same section.
    private static readonly Dictionary<AudioMode, Sprite> ModeSpriteCache = new();

    private Action _onSelect;
    private Action _onDownload;

    // Drives the simulated-progress / done→ready transitions; only one runs at a time.
    private Coroutine _statusRoutine;

    // Lock state: a premium-gated row the user hasn't unlocked. When locked the row shows lockIcon,
    // hides its playable/downloadable visuals, and a tap routes to the subscription popup instead of
    // selecting/downloading. Which rows are locked is decided by MusicPopup.
    private bool _isLocked;

    private void Awake()
    {
        if (rowButton) rowButton.onClick.AddListener(OnRowClicked);
        if (downloadButton) downloadButton.onClick.AddListener(OnDownloadClicked);
        if (retryButton) retryButton.onClick.AddListener(OnDownloadClicked);
        if (trackNameText) _trackNameScroller = trackNameText.GetComponent<TMPMarqueeScroller>();
    }

    private void OnDestroy()
    {
        if (rowButton) rowButton.onClick.RemoveListener(OnRowClicked);
        if (downloadButton) downloadButton.onClick.RemoveListener(OnDownloadClicked);
        if (retryButton) retryButton.onClick.RemoveListener(OnDownloadClicked);
    }

    private void OnRowClicked()
    {
        VibrationHelper.Vibrate();

        // Locked (premium) rows don't select/download — they send the user to the subscription
        // popup to unlock, matching the app-wide lock convention (ModeButton, PopupChooseMode, ...).
        if (_isLocked)
        {
            PopupManager.Instance?.ShowSubscription("music_track_premium");
            return;
        }

        _onSelect?.Invoke();
    }

    // Shared by the download button and the retry button — both (re)start the download.
    private void OnDownloadClicked()
    {
        VibrationHelper.Vibrate();
        _onDownload?.Invoke();
    }

    /// <summary>Built-in or already-downloaded track — tapping the row selects it.
    /// Pass <paramref name="justDownloaded"/> on the success path of a download so the row briefly shows the "done" visual before becoming ready.</summary>
    public void InitPlayable(string displayName, AudioMode mode, bool isSelected, Action onSelect, bool justDownloaded = false)
    {
        if (trackNameText) trackNameText.text = displayName;
        ApplyModeImage(mode);

        _isLocked = false;
        if (rowButton) rowButton.enabled = true;
        SetSelected(isSelected);

        _onSelect = onSelect;
        _onDownload = null;

        if (justDownloaded)
            StartStatusRoutine(DownloadDoneThenReady());   // done (2s) → ready
        else
            ShowStatus(DownloadStatus.Ready);
    }

    /// <summary>Not downloaded yet — shows a download button; tapping anywhere on the row also starts the download.</summary>
    public void InitDownloadable(string displayName, AudioMode mode, Action onDownload)
    {
        if (trackNameText) trackNameText.text = displayName;
        ApplyModeImage(mode);
        _isLocked = false;
        if (rowButton) rowButton.enabled = true;
        SetSelected(false);

        _onDownload = onDownload;
        _onSelect = onDownload;

        ShowStatus(DownloadStatus.Download);
    }

    /// <summary>
    /// Premium-gated row the user hasn't unlocked. Shows <see cref="lockIcon"/> and hides the
    /// playable/downloadable visuals; the row stays tappable but a tap routes to the subscription
    /// popup (see <see cref="OnRowClicked"/>) instead of selecting or downloading.
    /// </summary>
    public void InitLocked(string displayName, AudioMode mode)
    {
        if (trackNameText) trackNameText.text = displayName;
        ApplyModeImage(mode);

        _isLocked = true;
        if (rowButton) rowButton.enabled = true; // keep tappable so the lock tap is caught
        SetSelected(false);

        _onSelect = null;
        _onDownload = null;

        ShowStatus(DownloadStatus.Locked);
    }

    /// <summary>
    /// Starts/stops the downloading visual (indicator + simulated progress).
    /// <c>SetLoading(false)</c> only reverts a row that is still spinning (e.g. a cancelled download)
    /// back to its download button — it is a no-op once the row has reached a terminal state
    /// (Failed / Done / Ready), so it can't clobber the retry or done→ready visuals.
    /// <para><paramref name="startAtEnd"/>: resume an already-running download (the popup was reopened
    /// mid-download). The download stack has no real byte progress — the % is simulated — so there's
    /// nothing to resume to; show the indicator pinned at 99 instead of replaying the 0→99 climb.</para>
    /// </summary>
    public void SetLoading(bool loading, bool startAtEnd = false)
    {
        if (loading)
        {
            ShowStatus(DownloadStatus.Downloading);
            if (startAtEnd) SetProgress(99);                 // resumed: real progress unknown, pin at 99
            else StartStatusRoutine(SimulateProgress());
        }
        else if (_status == DownloadStatus.Downloading)
        {
            ShowStatus(_onDownload != null ? DownloadStatus.Download : DownloadStatus.Ready);
        }
    }

    /// <summary>Download failed — swap the spinner for the retry button (re-tapping it, or the row, restarts the download).</summary>
    public void SetDownloadFailed()
    {
        ShowStatus(DownloadStatus.Failed);
    }

    // Enables exactly the one visual for the given status and hides the rest; also resets the
    // progress fill/text when leaving the downloading state.
    private void ShowStatus(DownloadStatus status)
    {
        StopStatusRoutine();
        _status = status;

        if (downloadButton)    downloadButton.gameObject.SetActive(status == DownloadStatus.Download);
        if (downloadIndicator) downloadIndicator.SetActive(status == DownloadStatus.Downloading);
        if (retryButton)       retryButton.gameObject.SetActive(status == DownloadStatus.Failed);
        if (downloadDone)      downloadDone.SetActive(status == DownloadStatus.Done);
        if (readyIcon)         readyIcon.SetActive(status == DownloadStatus.Ready);
        if (lockIcon)          lockIcon.SetActive(status == DownloadStatus.Locked);

        if (status != DownloadStatus.Downloading) SetProgress(0);

        // While a download row isn't downloading, taps on it shouldn't start another one.
        if (rowButton && _onDownload != null)
            rowButton.enabled = status != DownloadStatus.Downloading;
    }

    // Climbs the progress 0→99 over ProgressSimDuration, then holds at 99 until the real
    // download completes (at which point InitPlayable(justDownloaded:true) takes over).
    private IEnumerator SimulateProgress()
    {
        float elapsed = 0f;
        SetProgress(0);
        while (elapsed < ProgressSimDuration)
        {
            elapsed += Time.deltaTime;
            int pct = Mathf.Clamp(Mathf.FloorToInt(elapsed / ProgressSimDuration * 99f), 0, 99);
            SetProgress(pct);
            yield return null;
        }
        SetProgress(99);
        _statusRoutine = null;
    }

    // Success path: show the "done" visual briefly, then settle on the ready icon.
    private IEnumerator DownloadDoneThenReady()
    {
        ShowStatusNoRoutineReset(DownloadStatus.Done);
        yield return new WaitForSeconds(DownloadDoneHold);
        ShowStatusNoRoutineReset(DownloadStatus.Ready);
        _statusRoutine = null;
    }

    // ShowStatus variant used from inside a running routine so it doesn't stop itself.
    private void ShowStatusNoRoutineReset(DownloadStatus status)
    {
        _status = status;
        if (downloadButton)    downloadButton.gameObject.SetActive(false);
        if (downloadIndicator) downloadIndicator.SetActive(false);
        if (retryButton)       retryButton.gameObject.SetActive(false);
        if (downloadDone)      downloadDone.SetActive(status == DownloadStatus.Done);
        if (readyIcon)         readyIcon.SetActive(status == DownloadStatus.Ready);
        if (lockIcon)          lockIcon.SetActive(false);
        SetProgress(0);
        if (rowButton && _onDownload != null) rowButton.enabled = true;
    }

    // Drives both the % text and the fill image together so the icon's fillAmount always matches
    // the value shown in downloadTxt.
    private void SetProgress(int pct)
    {
        if (downloadTxt) downloadTxt.text = $"{pct}%";
        if (downloadIcon) downloadIcon.fillAmount = pct / 100f;
    }

    private void StartStatusRoutine(IEnumerator routine)
    {
        StopStatusRoutine();
        if (isActiveAndEnabled) _statusRoutine = StartCoroutine(routine);
    }

    private void StopStatusRoutine()
    {
        if (_statusRoutine != null)
        {
            StopCoroutine(_statusRoutine);
            _statusRoutine = null;
        }
    }

    /// <summary>Shows the frame the caller assigned in the inspector while this is the currently active track,
    /// and only auto-scrolls the track name marquee for that same selected/playing row.</summary>
    public void SetSelected(bool selected)
    {
        if (selectedFrame) selectedFrame.SetActive(selected);
        _trackNameScroller?.SetScrollEnabled(selected);
    }

    // Built-in and downloaded tracks all share one image per mode, loaded from
    // Resources/meditation/music/<mode>_music. Modes without dedicated art (e.g. Manual) leave
    // whatever sprite is already on backgroundImage untouched.
    private void ApplyModeImage(AudioMode mode)
    {
        if (!backgroundImage) return;
        var sprite = LoadModeSprite(mode);
        if (sprite) backgroundImage.sprite = sprite;
    }

    private static Sprite LoadModeSprite(AudioMode mode)
    {
        if (ModeSpriteCache.TryGetValue(mode, out var cached)) return cached;

        string fileName = mode switch
        {
            AudioMode.Focus => "focus_music",
            AudioMode.Relax => "relax_music",
            AudioMode.Calm  => "calm_music",
            AudioMode.Sleep => "sleep_music",
            AudioMode.Move  => "walk_music",
            AudioMode.Sport => "sport_music",
            _               => null, // Manual: no dedicated artwork
        };

        var sprite = fileName != null ? Resources.Load<Sprite>($"meditation/music/{fileName}") : null;
        ModeSpriteCache[mode] = sprite;
        return sprite;
    }
}