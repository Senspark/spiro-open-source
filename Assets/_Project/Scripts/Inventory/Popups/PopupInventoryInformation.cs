using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Utilities;
using Spiro.Localization;

namespace Spiro.Inventory
{
	public class PopupInventoryInformation : MonoBehaviour
	{
		// ── Inspector fields (wired by PopupInventoryBuilder) ─────────────────
		[SerializeField] private GameObject  popupRoot;
		[SerializeField] private Button      overlayButton;      // tap-anywhere-to-close
		[SerializeField] private TMP_Text    titleText;          // shows the tab name (localized)
		[SerializeField] private Image       tabIcon;
		[SerializeField] private Image       content1Icon;
		[SerializeField] private TMP_Text    content1Label;
		[SerializeField] private TMP_Text    content1Value;
		[SerializeField] private Image       content2Icon;
		[SerializeField] private TMP_Text    content2Label;
		[SerializeField] private TMP_Text    content2Value;
		[SerializeField] private IconConfig  config;
		[SerializeField] private Sprite fishTankIcon;
		[SerializeField] private Sprite fishIcon;
		[SerializeField] private Sprite landscapeIcon;
		[SerializeField] private InformationPanel infoPanel;

		private Action _onClose;

		// Cached LocalizedText siblings for the label/value TMPs. The config's label/desc are authored
		// as English display text; we convert each to its localization key (lower + spaces→underscores)
		// and route it through SetText so the popup shows the active language and re-resolves on switch.
		private LocalizedText _titleLoc;
		private LocalizedText _content1LabelLoc;
		private LocalizedText _content1ValueLoc;
		private LocalizedText _content2LabelLoc;
		private LocalizedText _content2ValueLoc;

		void Awake()
		{
			overlayButton?.onClick.AddListener(HandleClose);

			_titleLoc = GetOrAddLocalized(titleText);
			_content1LabelLoc = GetOrAddLocalized(content1Label);
			_content1ValueLoc = GetOrAddLocalized(content1Value);
			_content2LabelLoc = GetOrAddLocalized(content2Label);
			_content2ValueLoc = GetOrAddLocalized(content2Value);
		}

		private static LocalizedText GetOrAddLocalized(TMP_Text tmp)
		{
			if (tmp == null) return null;
			var loc = tmp.GetComponent<LocalizedText>();
			if (loc == null) loc = tmp.gameObject.AddComponent<LocalizedText>();
			return loc;
		}

		// Converts authored display text to its localization key (lower-cased, spaces→underscores) and
		// resolves it via LocalizedText. Empty source (some tabs have no desc) just clears the label.
		private static void SetLocalized(TMP_Text tmp, LocalizedText loc, string source)
		{
			if (tmp == null) return;
			if (string.IsNullOrEmpty(source))
			{
				if (loc != null) loc.SetText("");
				else tmp.text = "";
				return;
			}

			string key = source.ToLowerInvariant().Replace(" ", "_");
			if (loc != null) loc.SetText(key);
			else tmp.text = source;
		}

		public void Show(AquariumTab tabKey, Action onClose = null)
		{
			_onClose = onClose;
			SetTitle(tabKey);
			switch (tabKey)
			{
				case AquariumTab.FishTank:
					tabIcon.sprite = fishTankIcon;
					SetContent1(IconTab.Capacity);
					SetContent2(IconTab.DecorSlot);
					break;
				case AquariumTab.Fish:
					tabIcon.sprite = fishIcon;
					SetContent1(IconTab.BonusRate);
					SetContent2(IconTab.DecorWeight);
					break;
				case AquariumTab.Landscape:
					tabIcon.sprite = landscapeIcon;
					SetContent1(IconTab.BonusRate);
					SetContent2(IconTab.DecorWeight);
					break;
			}
			if (popupRoot) popupRoot.SetActive(true);
			if (infoPanel != null) infoPanel.ShowPanel();
		}

		// Shows the tab name in the title, localized. The key mirrors the existing tab keys in the
		// localization JSON ("fishtank"/"fish"/"landscape"), so the title re-resolves on language switch.
		private void SetTitle(AquariumTab tabKey)
		{
			if (titleText == null) return;
			string key = tabKey switch
			{
				AquariumTab.FishTank  => "fishtank",
				AquariumTab.Fish      => "fish",
				AquariumTab.Landscape => "landscape",
				_ => ""
			};
			if (_titleLoc != null) _titleLoc.SetText(key);
			else titleText.text = key;
		}

		private void SetContent1(IconTab tab)
		{
			var content = config.Get(tab);
			SetLocalized(content1Label, _content1LabelLoc, content.label);
			SetLocalized(content1Value, _content1ValueLoc, content.desc);
			content1Icon.sprite = content.icon;
		}

		private void SetContent2(IconTab tab)
		{
			var content = config.Get(tab);
			SetLocalized(content2Label, _content2LabelLoc, content.label);
			SetLocalized(content2Value, _content2ValueLoc, content.desc);
			content2Icon.sprite = content.icon;
		}

		private void Hide()
		{
			if (infoPanel != null)
				infoPanel.HidePanel(() => { if (popupRoot) popupRoot.SetActive(false); });
			else if (popupRoot) popupRoot.SetActive(false);
		}

		private void HandleClose()
		{
			VibrationHelper.Vibrate();
			_onClose?.Invoke(); 
			Hide(); 
		}

	}
}
