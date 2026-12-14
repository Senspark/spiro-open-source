using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class DecorItemCell : MonoBehaviour
{
    [SerializeField] public Image iconImage;
    [SerializeField] public TextMeshProUGUI countText;

    public void SetData(Sprite itemImage, int count)
    {
        if (iconImage)
            iconImage.sprite = itemImage;
        if (countText)
            countText.text = $"x{count}";
    }
}