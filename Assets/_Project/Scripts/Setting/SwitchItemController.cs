using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;
using Spiro.Localization;
using Utilities;

/// <summary>
/// Manages the visual state of a single toggle switch item (Music / Sound / Notification).
///
/// React source mapping
/// ────────────────────
/// Each switch renders as:
///   <ImageBackground source={isOn ? button_switch_on : button_switch_off}>
///     <Image source={button_switch_way}
///            style={isOn ? {right:-5} : {left:-5}} />      ← handle position
///     <UiText style={{color: isOn ? '#19620e' : '#73383f',
///                    left/right: 20}}>ON / OFF</UiText>
///   </ImageBackground>
///
/// Attach this component to each switch-item root GameObject (MusicSwitch, etc.).
/// The builder wires up all Inspector fields; SettingSceneManager calls SetState().
/// SetState() plays a smooth slide animation.
/// SetStateImmediate() snaps without animation (used by InitToggles on first load).
/// </summary>
public class SwitchItemController : MonoBehaviour
{
    // ── Inspector references (set by SettingSceneBuilder) ──────────────────────
    [Header("Sub-elements")]
    public Image            bgImage;
    public RectTransform    handleRect;
    public TextMeshProUGUI  statusText;

    [Header("Sprites")]
    public Sprite spriteOn;
    public Sprite spriteOff;

    // ── Handle X positions (anchor fixed at left-centre of SwitchBg, pivot centre) ─
    // Unity canvas reference resolution: 1080 wide → scale ≈ ×2.88 from React dp.
    // React: ON  → right:-5  → dp centre = (width - halfHandle + 5) = 95-21+5 = 79 → s(79)=228
    // React: OFF → left:-5   → dp centre = (halfHandle - 5)         = 21-5   = 16 → s(16)=46
    private const float HandleOnX  = 193f;   // s(79) scaled to Unity 1080-ref px
    private const float HandleOffX = 35f;    // s(16) scaled to Unity 1080-ref px

    // ── Status-text X positions (anchor centre of SwitchBg; pivot centre) ──────────
    // React: ON  x offset ≈ -s(3) = -9     OFF x offset ≈ +s(3) = +9
    private const float TextOnX  = -30f;   // -s(3) scaled — ON text sits left of centre
    private const float TextOffX = 30f;   // OFF text pushed noticeably right of centre

    // ── Animation ─────────────────────────────────────────────────────────────
    private const float AnimDuration = 0.18f;   // seconds for the full slide
    private Coroutine   _anim;

    // ── Text colours ──────────────────────────────────────────────────────────
    private static readonly Color ColorOn  = HexColor("19620e");   // dark green
    private static readonly Color ColorOff = HexColor("73383f");   // dark red

    private LocalizedText _statusTextLocalized;
    private bool _statusTextLocalizedResolved;

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>
    /// Animate all visual sub-elements to reflect <paramref name="isOn"/>.
    /// Handle slides smoothly; text + sprite swap at the animation midpoint.
    /// Called by SettingSceneManager on every toggle change.
    /// </summary>
    public void SetState(bool isOn)
    {
        VibrationHelper.Vibrate();
        if (_anim != null) StopCoroutine(_anim);
        _anim = StartCoroutine(AnimateSwitch(isOn));
    }

    /// <summary>
    /// Snap all visuals instantly with no animation.
    /// Used by SettingSceneManager.InitToggles() so the initial state
    /// appears immediately without sliding on scene load.
    /// </summary>
    public void SetStateImmediate(bool isOn)
    {
        if (_anim != null) { StopCoroutine(_anim); _anim = null; }

        if (bgImage    != null) bgImage.sprite = isOn ? spriteOn : spriteOff;
        if (handleRect != null) handleRect.anchoredPosition = new Vector2(isOn ? HandleOnX : HandleOffX, 0f);
        if (statusText != null)
        {
            SetStatusText(isOn);
            statusText.color = isOn ? ColorOn : ColorOff;
            statusText.rectTransform.anchoredPosition = new Vector2(isOn ? TextOnX : TextOffX, 0f);
        }
    }

    // ── Animation coroutine ───────────────────────────────────────────────────

    private IEnumerator AnimateSwitch(bool isOn)
    {
        float startX   = handleRect != null ? handleRect.anchoredPosition.x : (isOn ? HandleOffX : HandleOnX);
        float targetX  = isOn ? HandleOnX : HandleOffX;

        float startTX  = statusText != null ? statusText.rectTransform.anchoredPosition.x : (isOn ? TextOffX : TextOnX);
        float targetTX = isOn ? TextOnX : TextOffX;

        bool midpointFired = false;
        float elapsed = 0f;

        while (elapsed < AnimDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / AnimDuration);

            // Smooth-step easing
            float ease = t * t * (3f - 2f * t);

            // Slide handle
            if (handleRect != null)
                handleRect.anchoredPosition = new Vector2(Mathf.LerpUnclamped(startX, targetX, ease), 0f);

            // Slide status text
            if (statusText != null)
                statusText.rectTransform.anchoredPosition =
                    new Vector2(Mathf.LerpUnclamped(startTX, targetTX, ease), 0f);

            // At 50 % of the animation swap sprite + text label + colour
            if (!midpointFired && t >= 0.5f)
            {
                midpointFired = true;
                if (bgImage    != null) bgImage.sprite = isOn ? spriteOn : spriteOff;
                if (statusText != null)
                {
                    SetStatusText(isOn);
                    statusText.color = isOn ? ColorOn : ColorOff;
                }
            }

            yield return null;
        }

        // Snap to exact final values
        if (handleRect != null) handleRect.anchoredPosition = new Vector2(targetX, 0f);
        if (statusText != null)
        {
            statusText.rectTransform.anchoredPosition = new Vector2(targetTX, 0f);
            SetStatusText(isOn);
            statusText.color = isOn ? ColorOn : ColorOff;
        }
        if (bgImage != null) bgImage.sprite = isOn ? spriteOn : spriteOff;

        _anim = null;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private void SetStatusText(bool isOn)
    {
        if (!_statusTextLocalizedResolved)
        {
            _statusTextLocalized = statusText != null ? statusText.GetComponent<LocalizedText>() : null;
            _statusTextLocalizedResolved = true;
        }

        var text = isOn ? "ON" : "OFF";
        if (_statusTextLocalized != null) _statusTextLocalized.SetText(isOn ? "on" : "off");
        else if (statusText != null) statusText.text = text;
    }

    private static Color HexColor(string hex)
    {
        ColorUtility.TryParseHtmlString("#" + hex, out Color c);
        return c;
    }
}

