using System;
using System.Globalization;
using Spiro.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Spiro.Quest
{
    public enum MonthlyBadgeVisualState
    {
        Unlocked,  // Đã mở khóa -> hiện activeSprite
        Inactive,  // Tháng đã qua/hiện tại chưa mở khóa -> hiện inactiveSprite
        Locked     // Chưa tới tháng đó -> hiện lockSprite (badge_lock)
    }

    /// <summary>
    /// Component hiển thị huy hiệu Monthly Challenge Badge dạng UI thuần (không có nút bấm).
    /// Có 2 ảnh active (FrameActive) và inactive (FrameInActive) riêng biệt.
    /// Có text hiển thị tên tháng (BadgeName / titleTxt).
    /// Dùng MonthlyChallengeBadgeConfig để cấu hình danh sách ảnh theo từng tháng.
    /// </summary>
    public class MonthlyBadgeItemCell : MonoBehaviour
    {
        [Header("Badge Visuals")]
        [SerializeField] private Image activeImage;
        [SerializeField] private Image inactiveImage;

        [Header("Configuration")]
        [SerializeField] private MonthlyChallengeBadgeConfig config;

        [Header("Optional Elements")]
        [SerializeField] private GameObject newBadge;
        [SerializeField] private TextMeshProUGUI titleTxt;
        [SerializeField] private TextMeshProUGUI countTxt;
        [SerializeField] private TextMeshProUGUI infoTxt;
        [SerializeField] private GameObject item;

        [SerializeField] private bool showTitle = true;

        private MonthlyBadgeType _badgeType;
        private bool _isUnlocked;
        private MonthlyBadgeVisualState _visualState = MonthlyBadgeVisualState.Inactive;

        public MonthlyBadgeType BadgeType => _badgeType;
        public bool IsUnlocked => _isUnlocked;
        public MonthlyBadgeVisualState VisualState => _visualState;
        public bool ShowTitle
        {
            get => showTitle;
            set
            {
                showTitle = value;
                if (titleTxt == null)
                {
                    var t = transform.Find("BadgeName");
                    if (t != null) titleTxt = t.GetComponent<TextMeshProUGUI>();
                    if (titleTxt == null) titleTxt = GetComponentInChildren<TextMeshProUGUI>(true);
                }
                if (titleTxt != null)
                {
                    titleTxt.gameObject.SetActive(value);
                    if (value) UpdateTitleText();
                }
            }
        }
        public MonthlyChallengeBadgeConfig Config
        {
            get => config;
            set => config = value;
        }

        private void Awake()
        {
            if (activeImage == null)
            {
                var t = transform.Find("FrameActive");
                if (t != null) activeImage = t.GetComponent<Image>();
            }

            if (inactiveImage == null)
            {
                var t = transform.Find("FrameInActive");
                if (t != null) inactiveImage = t.GetComponent<Image>();
            }

            if (titleTxt == null)
            {
                var t = transform.Find("BadgeName");
                if (t != null) titleTxt = t.GetComponent<TextMeshProUGUI>();
                if (titleTxt == null) titleTxt = GetComponentInChildren<TextMeshProUGUI>(true);
            }

            if (config == null)
                config = Resources.Load<MonthlyChallengeBadgeConfig>("MonthlyChallengeBadgeConfig");
        }

        private void OnEnable()
        {
            LocalizationService.OnLanguageChanged += HandleLanguageChanged;
        }

        private void OnDisable()
        {
            LocalizationService.OnLanguageChanged -= HandleLanguageChanged;
        }

        private void HandleLanguageChanged()
        {
            UpdateTitleText();
        }

        /// <summary>
        /// Set dữ liệu theo MonthlyBadgeVisualState (Unlocked, Inactive, Locked).
        /// </summary>
        public void SetData(MonthlyBadgeType type, MonthlyBadgeVisualState state)
        {
            _badgeType = type;
            _isUnlocked = state == MonthlyBadgeVisualState.Unlocked;
            _visualState = state;

            if (item != null) item.SetActive(true);

            var entry = config != null ? config.GetBadge(type) : null;
            ApplyVisuals(entry, state, showNew: false);
        }

        /// <summary>
        /// Set dữ liệu theo số tháng (1..12) và MonthlyBadgeVisualState.
        /// </summary>
        public void SetData(int month, MonthlyBadgeVisualState state)
        {
            var type = (MonthlyBadgeType)Mathf.Clamp(month, 1, 12);
            SetData(type, state);
        }

        /// <summary>
        /// Set dữ liệu theo MonthlyBadgeType (tháng 1..12).
        /// </summary>
        public void SetData(
            MonthlyBadgeType type,
            bool isUnlocked,
            Action<MonthlyBadgeType, MonthlyChallengeBadgeEntry> openInfo = null,
            bool isReadOnly = true)
        {
            var state = isUnlocked ? MonthlyBadgeVisualState.Unlocked : MonthlyBadgeVisualState.Inactive;
            SetData(type, state);
        }

        /// <summary>
        /// Set dữ liệu theo số tháng (1..12).
        /// </summary>
        public void SetData(
            int month,
            bool isUnlocked,
            Action<int, MonthlyChallengeBadgeEntry> openInfo = null,
            bool isReadOnly = true)
        {
            var type = (MonthlyBadgeType)Mathf.Clamp(month, 1, 12);
            var state = isUnlocked ? MonthlyBadgeVisualState.Unlocked : MonthlyBadgeVisualState.Inactive;
            SetData(type, state);
        }

        /// <summary>
        /// Set dữ liệu qua MonthlyBadgeData object (tương tự như RewardData trong RewardItemCell).
        /// </summary>
        public void SetData(
            MonthlyBadgeData data,
            MonthlyChallengeBadgeEntry entry = null,
            Action<MonthlyBadgeData, MonthlyChallengeBadgeEntry> openInfo = null,
            bool isReadOnly = true)
        {
            if (data == null)
            {
                if (item != null) item.SetActive(false);
                else gameObject.SetActive(false);
                return;
            }

            if (item != null) item.SetActive(true);
            _badgeType = data.type != 0 ? data.type : (MonthlyBadgeType)Mathf.Clamp(data.month, 1, 12);
            _isUnlocked = data.isUnlocked;

            var state = data.isUnlocked ? MonthlyBadgeVisualState.Unlocked : MonthlyBadgeVisualState.Inactive;
            _visualState = state;

            var badgeEntry = entry ?? (config != null ? config.GetBadge(_badgeType) : null);
            ApplyVisuals(badgeEntry, state, data.isNew);
        }

        /// <summary>
        /// Hiển thị cell ở trạng thái khóa với tên tháng tùy chọn (month = 0 để ẩn tên tháng).
        /// </summary>
        public void SetLocked(int month, Sprite customLockSprite = null)
        {
            _badgeType = (MonthlyBadgeType)Mathf.Clamp(month, 0, 12);
            _isUnlocked = false;
            _visualState = MonthlyBadgeVisualState.Locked;

            if (item != null) item.SetActive(true);

            Sprite lockSprite = customLockSprite;
            if (lockSprite == null && config != null)
                lockSprite = config.LockedBadgeSprite;
            if (lockSprite == null)
                lockSprite = Resources.Load<Sprite>("assets/export/Refactor/MonthlyChallengeBadge/badge_lock");
            if (lockSprite == null)
                lockSprite = Resources.Load<Sprite>("assets/export/Refactor/Daily/lock_blue");

            if (inactiveImage != null)
            {
                inactiveImage.gameObject.SetActive(true);
                if (lockSprite != null)
                    inactiveImage.sprite = lockSprite;
            }
            else if (activeImage != null && lockSprite != null)
            {
                activeImage.gameObject.SetActive(true);
                activeImage.sprite = lockSprite;
            }

            if (activeImage != null && inactiveImage != null && activeImage != inactiveImage)
                activeImage.gameObject.SetActive(false);

            if (newBadge != null)
                newBadge.SetActive(false);

            UpdateTitleText();
        }

        /// <summary>
        /// Hiển thị cell ở trạng thái khóa không kèm tên tháng (dùng cho slot trống trong ProfileScene).
        /// </summary>
        public void SetLocked(Sprite customLockSprite = null)
        {
            SetLocked(0, customLockSprite);
        }

        private void ApplyVisuals(MonthlyChallengeBadgeEntry entry, MonthlyBadgeVisualState state, bool showNew)
        {
            switch (state)
            {
                case MonthlyBadgeVisualState.Unlocked:
                    if (activeImage != null)
                    {
                        activeImage.gameObject.SetActive(true);
                        if (entry != null && entry.activeSprite != null)
                            activeImage.sprite = entry.activeSprite;
                    }
                    if (inactiveImage != null && inactiveImage != activeImage)
                        inactiveImage.gameObject.SetActive(false);
                    break;

                case MonthlyBadgeVisualState.Inactive:
                    if (inactiveImage != null)
                    {
                        inactiveImage.gameObject.SetActive(true);
                        if (entry != null && entry.inactiveSprite != null)
                            inactiveImage.sprite = entry.inactiveSprite;
                    }
                    if (activeImage != null && activeImage != inactiveImage)
                        activeImage.gameObject.SetActive(false);
                    break;

                case MonthlyBadgeVisualState.Locked:
                    Sprite lockSprite = config != null ? config.LockedBadgeSprite : null;
                    if (lockSprite == null)
                        lockSprite = Resources.Load<Sprite>("assets/export/Refactor/MonthlyChallengeBadge/badge_lock");
                    if (lockSprite == null)
                        lockSprite = Resources.Load<Sprite>("assets/export/Refactor/Daily/lock_blue");

                    if (inactiveImage != null)
                    {
                        inactiveImage.gameObject.SetActive(true);
                        if (lockSprite != null)
                            inactiveImage.sprite = lockSprite;
                    }
                    else if (activeImage != null && lockSprite != null)
                    {
                        activeImage.gameObject.SetActive(true);
                        activeImage.sprite = lockSprite;
                    }
                    if (activeImage != null && inactiveImage != null && activeImage != inactiveImage)
                        activeImage.gameObject.SetActive(false);
                    break;
            }

            if (newBadge != null)
                newBadge.SetActive(showNew);

            UpdateTitleText();
        }

        private void UpdateTitleText()
        {
            if (titleTxt == null) return;
            if (!showTitle)
            {
                titleTxt.gameObject.SetActive(false);
                return;
            }

            titleTxt.gameObject.SetActive(true);
            if (_badgeType == 0)
            {
                titleTxt.text = "";
                return;
            }

            if (LocalizationService.CurrentFont != null)
                titleTxt.font = LocalizationService.CurrentFont;

            titleTxt.text = GetMonthName(_badgeType);
        }

        private static string GetMonthName(MonthlyBadgeType type)
        {
            if (type == 0) return "";
            try
            {
                string lang = LocalizationService.CurrentLanguage;
                CultureInfo culture = lang switch
                {
                    "vi" => new CultureInfo("vi-VN"),
                    "ja" => new CultureInfo("ja-JP"),
                    "ko" => new CultureInfo("ko-KR"),
                    "zh" => new CultureInfo("zh-CN"),
                    "fr" => new CultureInfo("fr-FR"),
                    "de" => new CultureInfo("de-DE"),
                    "es" => new CultureInfo("es-ES"),
                    "pt" => new CultureInfo("pt-PT"),
                    "ru" => new CultureInfo("ru-RU"),
                    "hi" => new CultureInfo("hi-IN"),
                    "tr" => new CultureInfo("tr-TR"),
                    _ => CultureInfo.InvariantCulture
                };

                string name = new DateTime(2026, (int)type, 1).ToString("MMMM", culture);
                if (!string.IsNullOrEmpty(name))
                    return char.ToUpper(name[0]) + name.Substring(1);
                return name;
            }
            catch
            {
                return type.ToString();
            }
        }
    }

    /// <summary>
    /// Dữ liệu huy hiệu tháng cho cell (tương tự RewardData).
    /// </summary>
    [Serializable]
    public class MonthlyBadgeData
    {
        public MonthlyBadgeType type;
        public int month;
        public int year;
        public bool isUnlocked;
        public bool isNew;
        public int currentPoints;
        public int targetPoints;

        public MonthlyBadgeData() {}

        public MonthlyBadgeData(MonthlyBadgeType type, bool isUnlocked, bool isNew = false)
        {
            this.type = type;
            this.month = (int)type;
            this.isUnlocked = isUnlocked;
            this.isNew = isNew;
        }

        public MonthlyBadgeData(int month, bool isUnlocked, bool isNew = false)
        {
            this.month = month;
            this.type = (MonthlyBadgeType)Mathf.Clamp(month, 1, 12);
            this.isUnlocked = isUnlocked;
            this.isNew = isNew;
        }
    }
}
