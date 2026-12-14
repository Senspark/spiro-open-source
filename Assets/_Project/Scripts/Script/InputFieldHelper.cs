using TMPro;
using UnityEngine;

namespace Utilities
{
    public static class InputFieldHelper
    {
        // Caret floor values so a focused field always shows a blinking cursor.
        private const int CaretWidth = 2;
        private const float CaretBlinkRate = 0.85f; // seconds per blink cycle (TMP default)

        /// <summary>
        /// Guarantees a visible, blinking caret while <paramref name="input"/> is focused. Prefab values
        /// (and TMP defaults) can leave the caret zero-width, non-blinking, or zero-alpha — invisible on
        /// device in particular, where the native mobile input overlay otherwise suppresses the in-field
        /// caret entirely (it only draws in the Editor). Applies the same fixes the username field uses:
        ///   - raise caretWidth / caretBlinkRate to a floor (keeps any larger designer value),
        ///   - hide the mobile input so TMP renders + blinks the caret inline,
        ///   - give the caret an opaque colour matching the text so it reads naturally.
        /// </summary>
        public static void ConfigureVisibleCaret(TMP_InputField input)
        {
            if (input == null) return;

            input.caretWidth = Mathf.Max(input.caretWidth, CaretWidth);
            input.caretBlinkRate = input.caretBlinkRate > 0f ? input.caretBlinkRate : CaretBlinkRate;
            input.shouldHideMobileInput = true;

            input.customCaretColor = true;
            Color caretColor = input.textComponent != null ? input.textComponent.color : Color.black;
            caretColor.a = 1f;
            input.caretColor = caretColor;
        }
    }
}