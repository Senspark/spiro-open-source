using System;
using UnityEngine;
using UnityEngine.UI;
using Utilities;

public class PartColorItem : MonoBehaviour
{
    [SerializeField] private Image image;
    [SerializeField] private GameObject border;

    private string _color;

    public Action<string> OnSelectColor;

    public void Init(string hexColor)
    {
        _color = hexColor;
        image.color = ColorUtility.TryParseHtmlString(_color, out var color) ? color : Color.white;
    }

    public void EnableBorder(string curColor)
    {
        var isSelect = _color == curColor;
        border.SetActive(isSelect);
    }

    public void OnSelectClicked()
    {
        VibrationHelper.Vibrate();
        OnSelectColor?.Invoke(_color);
    }
}
