using UnityEngine;
using UnityEngine.UI;
using Spiro.Shared;

public class PopupKeepYourProgress : MonoBehaviour
{
    [SerializeField] private Button btnLogin;
    [SerializeField] private Button btnNotNow;

    private void Start()
    {
        if (btnLogin != null)
            btnLogin.onClick.AddListener(OnLoginClicked);
            
        if (btnNotNow != null)
            btnNotNow.onClick.AddListener(OnNotNowClicked);
    }

    private void OnLoginClicked()
    {
        PopupManager.Instance?.Hide(PopupManager.KeepYourProgress);
        NewTutorialManager.MarkFlowCompleted(); // Done

        PopupManager.Instance.ShowChooseLogin(
            onAccountChosen: () => { },
            onGuestChosen: () => { },
            source: "ftue_keep_progress"
        );
        Destroy(gameObject);
    }

    private void OnNotNowClicked()
    {
        PopupManager.Instance?.Hide(PopupManager.KeepYourProgress);
        NewTutorialManager.MarkFlowCompleted(); // Done
        
        Destroy(gameObject);
    }
}
