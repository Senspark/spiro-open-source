using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "FishTankIconConfig", menuName = "Config/FishTankIcon Config")]
public class FishTankIconConfig : ScriptableObject
{
	[SerializeField]
	private Sprite fishTankIcon;
	
	[SerializeField]
	private List<FishTankIconEntry> entries = new();

	private Dictionary<Rarity, Sprite> _spriteDict;

	private void EnsureDictionary()
	{
		if (_spriteDict != null) return;

		_spriteDict = new Dictionary<Rarity, Sprite>();

		foreach (var entry in entries)
		{
			if (entry.sprite != null) _spriteDict[entry.rarity] = entry.sprite;
		}
	}

	public Sprite GetSprite(Rarity rarity)
	{
		EnsureDictionary();
		if (_spriteDict.TryGetValue(rarity, out var sprite)) return sprite;

		LogManager.LogWarning($"[FishTankIconConfig] Sprite for rarity '{rarity}' not found.");
		return fishTankIcon;
	}
}

[Serializable]
public class FishTankIconEntry
{
	public Rarity rarity;
	public Sprite sprite;
}