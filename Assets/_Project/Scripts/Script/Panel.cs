using System;
using UnityEngine;
using DG.Tweening;

public class Panel : MonoBehaviour
{
    [SerializeField] private CanvasGroup panelCanvas;
    [SerializeField] private Transform panelContent;

    public void ShowPanel()
    {
        panelCanvas.alpha = 0f;
        panelCanvas.DOFade(1f, 0.3f);
        if (panelContent != null)
        {
            panelContent.localScale = Vector3.one * 0.8f;
            panelContent.DOScale(Vector3.one, 0.3f).SetEase(Ease.OutBack);
        }
    }

    public void HidePanel(Action onComplete = null)
    {
        panelCanvas.DOFade(0f, 0.25f)
            .OnComplete(() =>
            {
                panelCanvas.gameObject.SetActive(false);
                onComplete?.Invoke();
            });
        panelContent?.DOScale(Vector3.one * 0.8f, 0.25f);
    }
}
