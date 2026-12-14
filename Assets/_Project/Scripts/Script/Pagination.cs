using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class Pagination : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI _pageText;
    [SerializeField] private Button _prevButton;
    [SerializeField] private Button _nextButton;
    [SerializeField] private GameObject _nextButtonRedDot;
    
    public void Init(Action onPrev, Action onNext)
    {
        _prevButton.onClick.AddListener(() => onPrev());
        _nextButton.onClick.AddListener(() => onNext());
    }
    
    public void SetPage(int currentPage, int totalPages)
    {
        _pageText.text = $"{currentPage} / {totalPages}";
        _prevButton.gameObject.SetActive(currentPage > 1);
        _nextButton.gameObject.SetActive(currentPage < totalPages);
    }

    public void SetNextRedDot(bool show)
    {
        if (_nextButtonRedDot != null) _nextButtonRedDot.SetActive(show);
    }
}
