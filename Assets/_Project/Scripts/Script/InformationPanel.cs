using System;
using UnityEngine;
using DG.Tweening;

public class InformationPanel : MonoBehaviour
{
    [SerializeField] private CanvasGroup panelCanvas;
    [SerializeField] private Transform[] panelContents;

    private float revealStagger = 0.2f; // delay between each item popping in

    public void ShowPanel()
    {
        panelCanvas.gameObject.SetActive(true);
        panelCanvas.alpha = 0f;
        panelCanvas.DOFade(1f, 0.3f);

        if (panelContents == null) return;

        // Hide every item first, then pop each one in (0.8 → 1) one after another.
        foreach (var content in panelContents)
            if (content != null) content.gameObject.SetActive(false);

        var seq = DOTween.Sequence();
        for (var i = 0; i < panelContents.Length; i++)
        {
            var content = panelContents[i];
            if (content == null) continue;

            content.localScale = Vector3.one * 0.8f;
            seq.InsertCallback(i * revealStagger, () =>
            {
                content.gameObject.SetActive(true);
                content.DOScale(Vector3.one, 0.3f).SetEase(Ease.OutBack);
            });
        }
        seq.SetLink(gameObject);
    }

    public void HidePanel(Action onComplete = null)
    {
        panelCanvas.DOFade(0f, 0.25f)
            .OnComplete(() =>
            {
                panelCanvas.gameObject.SetActive(false);
                onComplete?.Invoke();
            });

        if (panelContents == null) return;
        foreach (var content in panelContents)
            if (content != null) content.DOScale(Vector3.one * 0.8f, 0.25f);
    }
}