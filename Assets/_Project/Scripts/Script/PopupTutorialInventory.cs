using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;

public class PopupTutorialInventory : MonoBehaviour
{
    [SerializeField] private Button btnContinue;

    private void Start()
    {
        if (btnContinue != null)
            btnContinue.onClick.AddListener(OnContinueClicked);
    }

    private void OnContinueClicked()
    {
        PopupManager.Instance?.Hide(PopupManager.TutorialInventory);
        NewTutorialManager.CurrentModule = NewTutorialModule.LoginOffer;
        NewTutorialManager.ContinueFTUEFlow();
        Destroy(gameObject);
    }
}
