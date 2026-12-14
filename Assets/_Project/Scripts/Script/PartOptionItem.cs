using System;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

public class PartOptionItem : MonoBehaviour
{
    [SerializeField] private Image image;
    [SerializeField] private Image image2;
    [SerializeField] private GameObject border;
    [SerializeField] private GameObject lockedIcon;

    private int _option;
    private bool _locked;

    public Action<int> OnSelectOption;
    // Invoked instead of OnSelectOption when a locked (premium) option is tapped.
    public Action OnLockedSelect;

    public void Init(int option, Sprite sprite, string hexColor, bool locked, Sprite sprite2 = null)
    {
        _option = option;
        _locked = locked;
        image.sprite = sprite;
        image2.gameObject.SetActive(sprite2 != null);
        if (sprite2 != null) image2.sprite = sprite2;
        if (lockedIcon != null) lockedIcon.SetActive(locked);
        SetColor(hexColor);
    }

    public void SetColor(string hexColor)
    {
        image.color = ColorUtility.TryParseHtmlString(hexColor, out var color) ? color : Color.white;
    }
    
    public void SetColor2(string hexColor)
    {
        image2.color = ColorUtility.TryParseHtmlString(hexColor, out var color) ? color : Color.white;
    }

    public void EnableBorder(int curOption)
    {
        var isSelect = _option == curOption;
        border.SetActive(isSelect);
    }

    public void OnSelectClicked()
    {
        VibrationHelper.Vibrate();
        if (_locked)
        {
            OnLockedSelect?.Invoke();
            return;
        }
        OnSelectOption?.Invoke(_option);
    }
}
