using UnityEngine;

public class FishBuilder : MonoBehaviour
{
    [SerializeField] private SpriteRenderer baseSprite;
    [SerializeField] private SpriteRenderer finSprite;
    [SerializeField] private SpriteRenderer tailSprite;

    private FishInputData currentFishData = new() { type = 1, fin = 1, tail = 1, animation = null, rarity = 1 };

    public void SetFishData(FishInputData fishInputData)
    {
        currentFishData = new FishInputData
        {
            type = fishInputData.type,
            fin = fishInputData.fin,
            tail = fishInputData.tail,
            animation = fishInputData.animation,
            rarity = fishInputData.rarity
        };
        UpdateFishImages();
    }

    public FishInputData GetFishInputData()
    {
        return new FishInputData
        {
            type = currentFishData.type,
            fin = currentFishData.fin,
            tail = currentFishData.tail,
            animation = currentFishData.animation,
            rarity = currentFishData.rarity
        };
    }

    private void UpdateFishImages()
    {
        var fishData = MeditationLoader.Instance.GetFishBodyPart(currentFishData);
        if (fishData != null)
            ApplyFishData(fishData);
        else
            LogManager.LogError("Failed to update fish images");
    }

    private void ApplyFishData(FishSpriteData fishData)
    {
        if (baseSprite && fishData.Base)
            baseSprite.sprite = fishData.Base;
        if (finSprite && fishData.Fin)
            finSprite.sprite = fishData.Fin;
        if (tailSprite && fishData.Tail)
            tailSprite.sprite = fishData.Tail;
    }

    public void RefreshFish()
    {
        UpdateFishImages();
    }

    /// <summary>
    /// Sorting order of the fish's base body sprite. Used so feeding food dropped for this fish
    /// can be drawn at the same order-in-layer as the fish body.
    /// </summary>
    public int GetBaseSortingOrder() => baseSprite != null ? baseSprite.sortingOrder : 0;
}
