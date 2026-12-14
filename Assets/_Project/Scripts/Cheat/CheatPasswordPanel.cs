using System;
using Spiro.Shared;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Spiro.Cheat
{
    /// <summary>
    /// Password gate shown by VersionTapReveal instead of opening the cheat panel directly
    /// when AppConfig.IsProd is true. Built programmatically — no prefab needed (mirrors
    /// AudioDownloadPanel / CheatPanelUI's error dialog).
    /// </summary>
    public class CheatPasswordPanel : MonoBehaviour
    {
        private Action _onCorrect;
        private Action _onWrong;

        private TMP_InputField _passwordField;

        /// <summary>Creates and shows the panel. Destroys itself after submit or cancel.</summary>
        public static void Show(Action onCorrect, Action onWrong)
        {
            var go = new GameObject("CheatPasswordPanel");
            var panel = go.AddComponent<CheatPasswordPanel>();
            panel._onCorrect = onCorrect;
            panel._onWrong = onWrong;
            panel.BuildUI();
        }

        private void Submit()
        {
            var expected = AppSecrets.CheatUnlockPassword;
            bool correct = !string.IsNullOrEmpty(expected) && _passwordField.text == expected;
            if (correct)
            {
                var onCorrect = _onCorrect;
                Destroy(gameObject);
                onCorrect?.Invoke();
            }
            else
            {
                var onWrong = _onWrong;
                Destroy(gameObject);
                onWrong?.Invoke();
            }
        }

        private void Cancel() => Destroy(gameObject);

        // ── UI construction ────────────────────────────────────────────────────

        private void BuildUI()
        {
            var canvasGO = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGO.transform.SetParent(transform, false);

            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 250; // above the cheat FAB/panel (sortingOrder 200)

            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);

            // Backdrop — swallows taps so nothing behind reacts.
            var backdropGO = new GameObject("Backdrop", typeof(RectTransform), typeof(Image), typeof(Button));
            backdropGO.transform.SetParent(canvasGO.transform, false);
            Stretch(backdropGO.GetComponent<RectTransform>());
            backdropGO.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.75f);
            //backdropGO.GetComponent<Button>().onClick.AddListener(Cancel);

            // Card
            var cardGO = new GameObject("Card",
                typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            cardGO.transform.SetParent(canvasGO.transform, false);
            var cardRT = cardGO.GetComponent<RectTransform>();
            cardRT.anchorMin = new Vector2(0.5f, 0.5f);
            cardRT.anchorMax = new Vector2(0.5f, 0.5f);
            cardRT.pivot = new Vector2(0.5f, 0.5f);
            cardRT.anchoredPosition = Vector2.zero;
            cardRT.sizeDelta = new Vector2(720f, 0f);
            cardGO.GetComponent<Image>().color = new Color(0.13f, 0.14f, 0.18f, 1f);

            var cardVLG = cardGO.GetComponent<VerticalLayoutGroup>();
            cardVLG.padding = new RectOffset(28, 28, 24, 24);
            cardVLG.spacing = 16f;
            cardVLG.childAlignment = TextAnchor.UpperCenter;
            cardVLG.childControlWidth = true;
            cardVLG.childForceExpandWidth = true;
            cardVLG.childControlHeight = true;
            cardVLG.childForceExpandHeight = false;

            var cardCSF = cardGO.GetComponent<ContentSizeFitter>();
            cardCSF.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            cardCSF.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

            // Title
            var titleGO = new GameObject("Title", typeof(RectTransform), typeof(TextMeshProUGUI));
            titleGO.transform.SetParent(cardGO.transform, false);
            var title = titleGO.GetComponent<TextMeshProUGUI>();
            title.text = "Enter Cheat Password";
            title.fontSize = 32f;
            title.fontStyle = FontStyles.Bold;
            title.color = Color.white;
            title.alignment = TextAlignmentOptions.Center;

            // Password field
            var fieldGO = new GameObject("PasswordField",
                typeof(RectTransform), typeof(Image), typeof(TMP_InputField), typeof(LayoutElement));
            fieldGO.transform.SetParent(cardGO.transform, false);
            fieldGO.GetComponent<Image>().color = new Color(0.08f, 0.09f, 0.12f, 1f);
            fieldGO.GetComponent<LayoutElement>().minHeight = 64f;

            var textGO = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            textGO.transform.SetParent(fieldGO.transform, false);
            var textRT = textGO.GetComponent<RectTransform>();
            textRT.anchorMin = Vector2.zero;
            textRT.anchorMax = Vector2.one;
            textRT.offsetMin = new Vector2(14f, 0f);
            textRT.offsetMax = new Vector2(-14f, 0f);
            var textTMP = textGO.GetComponent<TextMeshProUGUI>();
            textTMP.fontSize = 26f;
            textTMP.color = Color.white;
            textTMP.alignment = TextAlignmentOptions.MidlineLeft;

            var placeholderGO = new GameObject("Placeholder", typeof(RectTransform), typeof(TextMeshProUGUI));
            placeholderGO.transform.SetParent(fieldGO.transform, false);
            var placeholderRT = placeholderGO.GetComponent<RectTransform>();
            placeholderRT.anchorMin = Vector2.zero;
            placeholderRT.anchorMax = Vector2.one;
            placeholderRT.offsetMin = new Vector2(14f, 0f);
            placeholderRT.offsetMax = new Vector2(-14f, 0f);
            var placeholderTMP = placeholderGO.GetComponent<TextMeshProUGUI>();
            placeholderTMP.text = "Password";
            placeholderTMP.fontSize = 26f;
            placeholderTMP.fontStyle = FontStyles.Italic;
            placeholderTMP.color = new Color(1f, 1f, 1f, 0.35f);
            placeholderTMP.alignment = TextAlignmentOptions.MidlineLeft;

            _passwordField = fieldGO.GetComponent<TMP_InputField>();
            _passwordField.textComponent = textTMP;
            _passwordField.placeholder = placeholderTMP;
            _passwordField.contentType = TMP_InputField.ContentType.Password;
            _passwordField.lineType = TMP_InputField.LineType.SingleLine;
            _passwordField.onSubmit.AddListener(_ => Submit());

            // Buttons row
            var rowGO = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            rowGO.transform.SetParent(cardGO.transform, false);
            var rowHLG = rowGO.GetComponent<HorizontalLayoutGroup>();
            rowHLG.spacing = 16f;
            rowHLG.childAlignment = TextAnchor.MiddleCenter;
            rowHLG.childForceExpandWidth = false;
            rowGO.AddComponent<LayoutElement>().minHeight = 64f;

            CreateColorButton(rowGO.transform, "Cancel", new Color(0.35f, 0.36f, 0.40f), 200f, Cancel);
            CreateColorButton(rowGO.transform, "Confirm", new Color(0.25f, 0.75f, 0.35f), 200f, Submit);

            // Focus the field so the on-screen keyboard opens immediately.
            _passwordField.ActivateInputField();
        }

        private static void CreateColorButton(Transform parent, string label, Color color, float width, Action onClick)
        {
            var go = new GameObject("Btn", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = color;

            var le = go.AddComponent<LayoutElement>();
            le.minWidth = width;
            le.minHeight = 60f;

            go.GetComponent<Button>().onClick.AddListener(() => onClick?.Invoke());

            var textGO = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            textGO.transform.SetParent(go.transform, false);
            var rt = textGO.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var tmp = textGO.GetComponent<TextMeshProUGUI>();
            tmp.text = label;
            tmp.fontSize = 26f;
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.Center;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
