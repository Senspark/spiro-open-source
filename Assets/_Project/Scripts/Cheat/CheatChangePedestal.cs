using UnityEngine;
using TMPro;

public class CheatChangePedestal : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI txtPedestalId;
    [SerializeField] private MeditateController meditateController;

    private Rarity currentRarity = Rarity.Common;
    private int currentValue;
    private int currentCount = 1;

    private void Awake()
    {
        EventManager.Instance.On<CheatPedestalData>(EventKey.CheatPedestal, InitCheatPedestal);
    }

    private void OnDestroy()
    {
        EventManager.Instance.Off<CheatPedestalData>(EventKey.CheatPedestal, InitCheatPedestal);
    }

    private void InitCheatPedestal(CheatPedestalData data)
    {
        currentRarity = data.rarity;
        currentValue = data.value;
        currentCount = data.count;
        UpdateDisplay();
    }

    public void OnBtnLeftClick()
    {
        if (currentCount == 1) return;

        if (currentValue == 0)
            currentValue = currentCount - 1;
        else
            currentValue--;

        PedestalManager.Instance.SpawnPedestal(currentRarity, currentValue);
        // TODO: meditateController.CheatSpawnLandscape()
        UpdateDisplay();
    }

    public void OnBtnRightClick()
    {
        if (currentCount == 1) return;

        if (currentValue == currentCount - 1)
            currentValue = 0;
        else
            currentValue++;

        PedestalManager.Instance.SpawnPedestal(currentRarity, currentValue);
        // TODO: meditateController.CheatSpawnLandscape()
        UpdateDisplay();
    }

    private void UpdateDisplay()
    {
        if (txtPedestalId) txtPedestalId.text = (currentValue + 1).ToString();
    }
}
