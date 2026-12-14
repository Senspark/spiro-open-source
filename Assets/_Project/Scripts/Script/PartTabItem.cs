using UnityEngine;
using System;
using UnityEngine.UI;
using Utilities;

public class PartTabItem : MonoBehaviour
{
    [SerializeField] private AvatarConfig config;
    [SerializeField] private Image bg;
    [SerializeField] private Image icon;
    [SerializeField] private Color selectedColor;
    [SerializeField] private Color unSelectedColor;
    
    private Part _part;
    
    public Action<Part> OnSelectPart;



    public void Init(Part part)
    {
        _part = part;
        icon.sprite = config.GetPartTabIcon(_part);
    }

    public void SetSelected(Part curPart)
    {
        var isSelected = _part == curPart;
        bg.color = isSelected ? selectedColor : unSelectedColor;
    }
    
    public void OnSelectClicked()
    {
        VibrationHelper.Vibrate();
        OnSelectPart?.Invoke(_part);
    }
    
    
}
