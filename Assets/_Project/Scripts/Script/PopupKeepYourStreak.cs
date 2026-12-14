using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;
using Cysharp.Threading.Tasks;

public class PopupKeepYourStreak : MonoBehaviour
{
    [SerializeField] private Button btnTurnOn;
    [SerializeField] private Button btnNotNow;

    private void Start()
    {
        if (btnTurnOn != null)
            btnTurnOn.onClick.AddListener(OnTurnOnClicked);
            
        if (btnNotNow != null)
            btnNotNow.onClick.AddListener(OnNotNowClicked);
    }

    private void OnTurnOnClicked()
    {
        btnTurnOn.interactable = false;
        btnNotNow.interactable = false;
        
        PopupManager.Instance?.Hide(PopupManager.KeepYourStreak);
        PopupManager.Instance?.Show(PopupManager.NotificationPrePrompt, "ftue_notif_preprompt");
        Destroy(gameObject);
    }

    private void OnNotNowClicked()
    {
        AdvanceFlow();
    }

    private void AdvanceFlow()
    {
        PopupManager.Instance?.Hide(PopupManager.KeepYourStreak);
        NewTutorialManager.CurrentModule = NewTutorialModule.InventoryTutorial;
        NewTutorialManager.ContinueFTUEFlow();
        Destroy(gameObject);
    }
}
