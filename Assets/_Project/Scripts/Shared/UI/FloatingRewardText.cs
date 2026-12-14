using Cysharp.Threading.Tasks;
using DG.Tweening;
using TMPro;
using UnityEngine;

namespace Spiro.Shared.UI
{
    /// <summary>
    /// The "+12" that pops off a counter when the player earns something, floats up and fades.
    ///
    /// Built in code from the anchor label's own TMP settings rather than from a prefab, so any
    /// tab can use it without an artist wiring one up first — the popup inherits the font, size
    /// and colour of the counter it belongs to.
    /// </summary>
    public static class FloatingRewardText
    {
        private const float RiseDistance = 70f;
        private const float RiseDuration = 0.9f;
        private const float FadeDuration = 0.35f;
        private const float PopDuration = 0.25f;
        private const float PopScale = 1.25f;

        /// <summary>
        /// Spawn a floating label above <paramref name="anchor"/>.
        /// Does nothing when there is no canvas or no usable font — the effect is decoration,
        /// never a reason to fail the flow that earned the reward.
        /// </summary>
        /// <param name="anchor">UI element the text pops off (usually the currency counter).</param>
        /// <param name="text">Already-formatted content, e.g. "+12".</param>
        /// <param name="styleSource">Label to copy font/size/colour from. Defaults to the TMP_Text
        /// on <paramref name="anchor"/>, then to TMP's project default font.</param>
        /// <param name="color">Overrides the colour taken from <paramref name="styleSource"/>.</param>
        /// <param name="delay">Held before the popup appears — used to let flying reward icons land first.</param>
        public static void Spawn(RectTransform anchor, string text, TMP_Text styleSource = null,
            Color? color = null, float delay = 0f)
        {
            if (anchor == null || string.IsNullOrEmpty(text)) return;

            SpawnAfterLayoutAsync(anchor, text, styleSource, color, delay).Forget();
        }

        // The anchor's position is only read once this frame's canvas layout pass has run. A counter
        // activated together with its screen (the Home HUD right after the tutorial) sits in a layout
        // group that has not laid it out yet, so during OnEnable its transform still reports the
        // pre-layout spot and the popup would appear away from the counter.
        private static async UniTaskVoid SpawnAfterLayoutAsync(RectTransform anchor, string text,
            TMP_Text styleSource, Color? color, float delay)
        {
            await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);

            // The screen may have been torn down or hidden again in the meantime.
            if (anchor == null || !anchor.gameObject.activeInHierarchy) return;

            var canvas = anchor.GetComponentInParent<Canvas>();
            if (canvas == null) return;

            var style = styleSource != null ? styleSource : anchor.GetComponentInChildren<TMP_Text>();
            var font = style != null ? style.font : TMP_Settings.defaultFontAsset;
            if (font == null) return;

            var parent = (RectTransform)canvas.rootCanvas.transform;
            var label = Create(parent, text, style, font, color);
            var rect = label.rectTransform;
            rect.anchoredPosition = ToLocal(parent, anchor);

            Animate(label, rect, anchor, delay);
        }

        private static TMP_Text Create(RectTransform parent, string text, TMP_Text style,
            TMP_FontAsset font, Color? color)
        {
            var go = new GameObject("FloatingRewardText", typeof(RectTransform));
            go.transform.SetParent(parent, worldPositionStays: false);
            go.transform.SetAsLastSibling();

            var label = go.AddComponent<TextMeshProUGUI>();
            label.font = font;
            label.text = text;
            label.raycastTarget = false;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.fontSize = style != null ? style.fontSize : 36f;
            label.fontStyle = style != null ? style.fontStyle : FontStyles.Bold;
            label.color = color ?? (style != null ? style.color : Color.white);
            if (style != null) label.fontSharedMaterial = style.fontSharedMaterial;

            var rect = label.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(240f, 80f);
            rect.localScale = Vector3.zero;
            return label;
        }

        private static void Animate(TMP_Text label, RectTransform rect, RectTransform anchor, float delay)
        {
            var startY = rect.anchoredPosition.y;

            var seq = DOTween.Sequence()
                .AppendInterval(delay)
                .Append(rect.DOScale(PopScale, PopDuration).SetEase(Ease.OutBack))
                .Append(rect.DOScale(1f, PopDuration * 0.5f))
                .Join(rect.DOAnchorPosY(startY + RiseDistance, RiseDuration).SetEase(Ease.OutCubic))
                .Insert(delay + PopDuration + RiseDuration - FadeDuration, label.DOFade(0f, FadeDuration))
                .SetLink(label.gameObject)
                .OnComplete(() => Object.Destroy(label.gameObject));

            // The label lives on the root canvas so it draws above everything — which also means it
            // outlives its counter's screen. If that screen goes away mid-pop (a tab switch the
            // moment the reward burst ends), the label must go with it or it floats over the next
            // screen as if that one had earned something.
            seq.OnUpdate(() =>
            {
                if (anchor != null && anchor.gameObject.activeInHierarchy) return;

                seq.Kill();
                Object.Destroy(label.gameObject);
            });
        }

        // Where `source` sits inside `parent`'s rect, in parent-local coordinates.
        private static Vector2 ToLocal(RectTransform parent, RectTransform source)
        {
            var screen = RectTransformUtility.WorldToScreenPoint(CanvasCamera(source), source.position);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, CanvasCamera(parent), out var local);
            return local;
        }

        // The camera a RectTransform's canvas renders with, or null for a Screen Space - Overlay canvas.
        private static Camera CanvasCamera(RectTransform rt)
        {
            var canvas = rt.GetComponentInParent<Canvas>();
            return canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        }
    }
}
