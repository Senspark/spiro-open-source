using UnityEngine;
using UnityEngine.UI;

public class LandscapePreview : MonoBehaviour
{
    [SerializeField] private Image landscapePreview;
    [SerializeField] private Image creaturePreview;

    public Image LandscapeImage => landscapePreview;
    public Image CreatureImage => creaturePreview;
}
