using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class CheatChangeBackground : MonoBehaviour
{
    [SerializeField] private Button btnRarityLeft;
    [SerializeField] private Button btnRarityRight;
    [SerializeField] private Button btnValueLeft;
    [SerializeField] private Button btnValueRight;
    [SerializeField] private Button btnOK;
    [SerializeField] private TextMeshProUGUI lblRarity;
    [SerializeField] private TextMeshProUGUI lblValue;
    [SerializeField] private TextMeshProUGUI lblCurrentName;

    private Rarity currentRarity = Rarity.Rare;
    private int currentValue = 1;
    private BackgroundAnimation backgroundAnimation;

    private static readonly string[] RarityNames =
    {
        "common",
        "rare",
        "super_rare",
        "epic",
        "legend",
        "super_legend"
    };

    private const int RARITY_COUNT = 6;

    private void OnEnable()
    {
        if (btnRarityLeft) btnRarityLeft.onClick.AddListener(OnRarityLeftClick);
        if (btnRarityRight) btnRarityRight.onClick.AddListener(OnRarityRightClick);
        if (btnValueLeft) btnValueLeft.onClick.AddListener(OnValueLeftClick);
        if (btnValueRight) btnValueRight.onClick.AddListener(OnValueRightClick);
        if (btnOK) btnOK.onClick.AddListener(OnOKClick);

        // Cache BackgroundAnimation component
        backgroundAnimation = FindFirstObjectByType<BackgroundAnimation>();
        if (backgroundAnimation)
            LogManager.Log("BackgroundAnimation component found and cached");
        else
            LogManager.LogWarning("BackgroundAnimation component not found in scene");

        UpdateDisplay();
    }

    private void OnDisable()
    {
        if (btnRarityLeft) btnRarityLeft.onClick.RemoveListener(OnRarityLeftClick);
        if (btnRarityRight) btnRarityRight.onClick.RemoveListener(OnRarityRightClick);
        if (btnValueLeft) btnValueLeft.onClick.RemoveListener(OnValueLeftClick);
        if (btnValueRight) btnValueRight.onClick.RemoveListener(OnValueRightClick);
        if (btnOK) btnOK.onClick.RemoveListener(OnOKClick);
    }

    private void OnRarityLeftClick()
    {
        int idx = ((int)currentRarity - 1 + RARITY_COUNT) % RARITY_COUNT;
        currentRarity = (Rarity)idx;

        if (currentRarity == Rarity.Common)
            currentValue = 1;

        UpdateDisplay();
    }

    private void OnRarityRightClick()
    {
        int idx = ((int)currentRarity + 1) % RARITY_COUNT;
        currentRarity = (Rarity)idx;

        if (currentRarity == Rarity.Common)
            currentValue = 1;

        UpdateDisplay();
    }

    private void OnValueLeftClick()
    {
        if (currentRarity == Rarity.Common)
        {
            currentValue = 1;
        }
        else
        {
            currentValue = currentValue <= 1 ? 6 : currentValue - 1;
        }
        UpdateDisplay();
    }

    private void OnValueRightClick()
    {
        if (currentRarity == Rarity.Common)
        {
            currentValue = 1;
        }
        else
        {
            currentValue = currentValue >= 6 ? 1 : currentValue + 1;
        }
        UpdateDisplay();
    }

    private void OnOKClick()
    {
        if (btnOK) btnOK.interactable = false;

        string selectedName = $"{RarityNames[(int)currentRarity]}_{currentValue}";
        if (lblCurrentName) lblCurrentName.text = selectedName;

        string path = ConvertToPath(currentRarity, currentValue);

        bool isSuccess = ChangeBackgroundInScene(path);
        if (!isSuccess)
        {
            if (lblCurrentName) lblCurrentName.text = "Not found";
        }

        if (btnOK) btnOK.interactable = true;

        LogManager.Log($"Background changed to: {selectedName}, path: {path}");
    }

    private void UpdateDisplay()
    {
        if (lblRarity) lblRarity.text = RarityNames[(int)currentRarity];
        if (lblValue) lblValue.text = currentValue.ToString();
    }

    private string ConvertToPath(Rarity rarity, int value)
    {
        string rarityPrefix = rarity switch
        {
            Rarity.Common => "c",
            Rarity.Rare => "r",
            Rarity.SuperRare => "sr",
            Rarity.Epic => "e",
            Rarity.Legend => "l",
            Rarity.SuperLegend => "sl",
            _ => "c"
        };

        return $"{RarityNames[(int)rarity]}/{rarityPrefix}{value}";
    }

    private bool ChangeBackgroundInScene(string path)
    {
        if (backgroundAnimation)
        {
            LogManager.Log($"Called ChangeBackgroundByPath with path: {path}");
            backgroundAnimation.ChangeBackgroundByPath(path);
            return true;
        }

        LogManager.LogError("BackgroundAnimation component not available (not found during initialization)");
        return false;
    }
}
