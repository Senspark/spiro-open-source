using UnityEngine;
using UnityEngine.UI;
using TMPro;
using DG.Tweening;
using Spiro.Localization;

public class PopupDrop : MonoBehaviour
{
    [SerializeField] private RectTransform popupNode;
    [SerializeField] private TextMeshProUGUI popupLabel;

    private LocalizedText _popupLabelLocalized;
    private float originalY;
    private Coroutine autoHideCoroutine;

    private void Awake()
    {
        _popupLabelLocalized = popupLabel != null ? popupLabel.GetComponent<LocalizedText>() : null;

        // Capture the resting position once, up front. HidePopup moves the node during animation, so
        // re-reading it later (as ShowPopup used to) would corrupt it to 0 on the 2nd+ message and the
        // slide-up animation would target the wrong Y.
        if (popupNode) originalY = popupNode.anchoredPosition.y;

        EventManager.Instance.On<string>(EventKey.ShowPopupFull, ShowPopupFull);
        EventManager.Instance.On(EventKey.HidePopupFull, HidePopupFull);
    }

    private void OnDisable()
    {
        if (popupNode) DOTween.Kill(popupNode);
        if (autoHideCoroutine != null)
        {
            StopCoroutine(autoHideCoroutine);
            autoHideCoroutine = null;
        }
        popupNode.gameObject.SetActive(false);
        var canvasGroup = popupNode.GetComponent<CanvasGroup>();
        if (!canvasGroup) canvasGroup = popupNode.gameObject.AddComponent<CanvasGroup>();
        canvasGroup.alpha = 0f;
    }

    private void OnDestroy()
    {
        EventManager.Instance.Off<string>(EventKey.ShowPopupFull, ShowPopupFull);
        EventManager.Instance.Off(EventKey.HidePopupFull, HidePopupFull);
    }

    private void ShowPopupFull(string content)
    {
        transform.SetAsLastSibling();
        if (_popupLabelLocalized != null) _popupLabelLocalized.SetText(content);
        else if (popupLabel) popupLabel.text = content;

        // PopupBG auto-sizes to the label via VerticalLayoutGroup + ContentSizeFitter. Rebuild the
        // layout immediately so the BG height matches the new text on this frame — otherwise it would
        // keep the previous message's height until Unity's next layout pass, showing a stale-sized
        // background during the first frame of the slide-in.
        RefreshLayout();

        ShowPopup();
    }

    private void RefreshLayout()
    {
        if (popupLabel) popupLabel.ForceMeshUpdate();
        if (popupNode) LayoutRebuilder.ForceRebuildLayoutImmediate(popupNode);
    }
    
    private void HidePopupFull()
    {
        HidePopup(true);
    }

    private void ShowPopup()
    {
        if (!popupNode) return;

        // Hide previous popup immediately
        HidePopup(true);

        float startY = originalY - 100f;

        popupNode.anchoredPosition = new Vector2(popupNode.anchoredPosition.x, startY);
        var cg = popupNode.GetComponent<CanvasGroup>();
        if (!cg) cg = popupNode.gameObject.AddComponent<CanvasGroup>();
        cg.alpha = 0f;
        popupNode.gameObject.SetActive(true);

        DOTween.Kill(popupNode);

        // Fade in — targeted to popupNode so DOTween.Kill(popupNode) on the next message tears it down
        // too (otherwise a still-running fade keeps writing cg.alpha and fights the restarted one).
        DOTween.To(() => cg.alpha, x => cg.alpha = x, 1f, 0.5f).SetTarget(popupNode);

        // Move up with bounce
        var seq = DOTween.Sequence();
        seq.Append(popupNode.DOAnchorPosY(originalY + 20f, 0.5f).SetEase(Ease.OutCubic));
        seq.Append(popupNode.DOAnchorPosY(originalY, 0.1f).SetEase(Ease.InCubic));

        // Auto hide after a delay that scales with how many lines the label wraps to:
        // 1 line → 2s, 2 lines → 3s, 3 lines → 4s, and +1s per extra line beyond that.
        if (autoHideCoroutine != null)
            StopCoroutine(autoHideCoroutine);
        autoHideCoroutine = StartCoroutine(AutoHideAfterDelay(GetAutoHideDelay()));
    }

    private float GetAutoHideDelay()
    {
        int lineCount = 1;
        if (popupLabel)
        {
            // Force a mesh update so lineCount reflects the freshly-set text after wrapping.
            popupLabel.ForceMeshUpdate();
            lineCount = Mathf.Max(1, popupLabel.textInfo.lineCount);
        }

        return 1f + lineCount;
    }

    private System.Collections.IEnumerator AutoHideAfterDelay(float delay)
    {
        yield return new WaitForSeconds(delay);
        HidePopup(false);
    }

    private void HidePopup(bool immediate)
    {
        if (!popupNode || !popupNode.gameObject.activeSelf) return;

        DOTween.Kill(popupNode);

        if (autoHideCoroutine != null)
        {
            StopCoroutine(autoHideCoroutine);
            autoHideCoroutine = null;
        }
        
        var canvasGroup = popupNode.GetComponent<CanvasGroup>();
        if (!canvasGroup) canvasGroup = popupNode.gameObject.AddComponent<CanvasGroup>();

        if (immediate)
        {
            popupNode.gameObject.SetActive(false);
            popupNode.anchoredPosition = new Vector2(popupNode.anchoredPosition.x, originalY);
            canvasGroup.alpha = 0f;
            return;
        }

        DOTween.To(() => canvasGroup.alpha, x => canvasGroup.alpha = x, 0f, 0.2f)
            .SetTarget(popupNode)
            .OnComplete(() =>
            {
                popupNode.gameObject.SetActive(false);
                popupNode.anchoredPosition = new Vector2(popupNode.anchoredPosition.x, originalY);
                canvasGroup.alpha = 0f;
            });
    }
}
