using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Localization;
using Spiro.Shared;
using Utilities;

namespace Spiro.Shop
{
    public class PopupBuySummary : MonoBehaviour
    {
        [Header("Frame")]
        [SerializeField] private GameObject    popupRoot;
        [SerializeField] private RectTransform popupFrame;

        // Frame height presets keyed by the number of items in the summary.
        private const float FRAME_HEIGHT_1_ITEM   = 600f;
        private const float FRAME_HEIGHT_2_ITEMS  = 850;
        private const float FRAME_HEIGHT_3_ITEMS  = 1100f;
        private const float FRAME_HEIGHT_4_OR_MORE = 1400f;

        [Header("Header")]
        [SerializeField] private Button   closeButton;
        [SerializeField] private TMP_Text titleText;

        [Header("Scroll List")]
        [SerializeField] private ScrollRect scrollRect;
        [SerializeField] private Transform  itemListContainer;
        [SerializeField] private GameObject itemCardPrefab;

        [Header("Buttons")]
        [SerializeField] private Button okButton;

        // ── Callback ───
        private Action _onClose;
        private List<ShopItemResult> _items;
        private LocalizedText _titleLocalized;

        private void Awake()
        {
            _titleLocalized = titleText != null ? titleText.GetComponent<LocalizedText>() : null;

            closeButton.onClick.AddListener(HandleClose);
            okButton.onClick.AddListener(HandleClose);
        }

        public void Show(string title, List<ShopItemResult> items, Action onClose)
        {
            _onClose = onClose;
            _items   = items;
            if (_titleLocalized != null) _titleLocalized.SetText(title);
            else titleText.text = LocalizationService.Resolve(title) ?? title;

            ResizeFrame(items != null ? items.Count : 0);
            PopulateList(items);
            popupRoot.SetActive(true);
        }

        private void Hide()
        {
            popupRoot.SetActive(false);
        }

        // Grow/shrink the popup frame so its height matches how many items are shown.
        private void ResizeFrame(int itemCount)
        {
            if (popupFrame == null) return;

            var height = FRAME_HEIGHT_4_OR_MORE;
            if (itemCount <= 1)      height = FRAME_HEIGHT_1_ITEM;
            else if (itemCount == 2) height = FRAME_HEIGHT_2_ITEMS;
            else if (itemCount == 3) height = FRAME_HEIGHT_3_ITEMS;

            var size = popupFrame.sizeDelta;
            size.y = height;
            popupFrame.sizeDelta = size;
        }

        private void HandleClose()
        {
            VibrationHelper.Vibrate();
            _onClose?.Invoke();
            Hide();
        }

        private void PopulateList(List<ShopItemResult> items)
        {
            scrollRect.verticalNormalizedPosition = 1f;
            foreach (Transform child in itemListContainer)
                Destroy(child.gameObject);

            if (items == null) return;

            foreach (var item in items)
            {
                var go   = Instantiate(itemCardPrefab, itemListContainer);
                var card = go.GetComponent<SummaryItemCard>();
                card?.SetData(item);
            }
        }
    }
}

