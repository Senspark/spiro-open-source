using System;
using TMPro;
using UnityEngine;
using Spiro.Localization;
using UnityEngine.UI;
using Utilities;

public class DailyItemCell : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI numberText;
    [SerializeField] private GameObject complete;

    [SerializeField] private GameObject chestIcon;
    [SerializeField] private GameObject claimedIcon;
    [SerializeField] private GameObject lockedIcon;

    [SerializeField] private Button claimBtn;

    private int _step;
    private int _index;
    private bool _reached;
    private bool _isClaimed;
    private Action<int> _onClaim;

    private LocalizedText _numberLocalized;

    private void Awake()
    {
        if (claimBtn != null) claimBtn.onClick.AddListener(OnClaimClicked);
    }

    private void OnDestroy()
    {
        if (claimBtn != null) claimBtn.onClick.RemoveListener(OnClaimClicked);
    }

    public void SetCheckpoint(int value, string label)
    {
        _step = value;
        _numberLocalized = numberText != null ? numberText.GetComponent<LocalizedText>() : null;
        SetLocalizedText(numberText, _numberLocalized, $"{value}");
    }

    /// <summary>Wires this cell's own claim button to its owning scene manager. <paramref name="index"/>
    /// is this checkpoint's index within its track, passed back on claim so the manager knows which
    /// single checkpoint to grant.</summary>
    public void SetClaimHandler(int index, Action<int> onClaim)
    {
        _index = index;
        _onClaim = onClaim;
    }

    // Normalize to a localization key (lowercased, spaces → underscores) and route through the
    // LocalizedText component so the text is translated; falls back to a raw assignment otherwise.
    private static void SetLocalizedText(TMP_Text txt, LocalizedText localized, string text)
    {
        if (txt == null) return;
        var key = (text ?? "").ToLowerInvariant().Replace(" ", "_");
        if (localized != null) localized.SetText(key);
        else txt.text = key;
    }

    // Drives the three state icons:
    //  - claimedIcon: reward already claimed
    //  - chestIcon:   not yet claimed (shown whether or not the checkpoint is reached)
    //  - lockedIcon:  checkpoint not reached yet (overlaid on the chest)
    public void SetComplete(int curValue, bool isClaimed)
    {
        _reached = curValue >= _step;
        _isClaimed = isClaimed;
        complete.SetActive(_reached);

        if (claimedIcon != null) claimedIcon.SetActive(isClaimed);
        if (chestIcon != null) chestIcon.SetActive(!isClaimed);
        if (lockedIcon != null) lockedIcon.SetActive(!isClaimed && !_reached);
    }

    // Flips this one cell to the claimed visual after a successful claim. The underlying counter
    // (steps / star cores / kcal) is unchanged by claiming, so only the icon state moves — no need
    // to touch the reached/complete state.
    public void MarkClaimed()
    {
        _isClaimed = true;
        if (claimedIcon != null) claimedIcon.SetActive(true);
        if (chestIcon != null) chestIcon.SetActive(false);
        if (lockedIcon != null) lockedIcon.SetActive(false);
    }

    // Claim only this checkpoint. Already-claimed or not-yet-reached cells do nothing (so tapping a
    // locked/claimed chest is a no-op); otherwise vibrate, then hand off to the scene manager which
    // grants this single checkpoint and shows its reward.
    private void OnClaimClicked()
    {
        if (_isClaimed || !_reached) return;
        VibrationHelper.Vibrate();
        _onClaim?.Invoke(_index);
    }
}