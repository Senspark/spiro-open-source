using System.Collections.Generic;
using Spiro.Shared;
using UnityEngine;

/// <summary>
/// In-memory game state manager. Replaces the React Native data layer.
/// Handles data mutations that were previously sent to the parent app
/// via GameCommunication/MeditationCommunicate.
///
/// For now, all mutation methods just log. Real persistence (JSON/SQLite)
/// comes in a future phase.
/// </summary>
public class DataManager
{
	private static DataManager _instance;
	public static DataManager Instance => _instance ??= new DataManager();

	/// <summary>
	/// Load initial game data and populate MeditationManager.
	/// Called by GameplaySceneContext.EnterScene() the first time a gameplay scene loads.
	/// </summary>
	public void Initialize()
	{
		LogManager.Log("[DataManager] Initializing with test data...");
		PopulateTestData();
		LogManager.Log("[DataManager] Initialized");
	}

	private void PopulateTestData()
	{
		var mm = MeditationManager.Instance;

		// Create a default fish tank
		var defaultTank = new FishTank
		{
			id = 0,
			rarity = Rarity.SuperLegend,
			minBase = 1,
			maxBase = 6,
			starCoreCapacity = 722, // Maximum for Super Legend rarity
			curStarCore = 0,
			decorSlot = 150, // Maximum for Super Legend rarity
			curDecorSlot = 0,
			listFish = new List<int>(),
			listLandscape = new List<int>(),
			active = true,
			isBackground = false,
			backgroundPath = "sl1",
			pedestalId = 0,
		};

		mm.activeFishTanksRandom = new List<FishTank> { defaultTank };
		mm.allFishTanksRandom = new List<FishTank> { defaultTank };
		mm.bestFishTank = defaultTank;
		
		// Create some test fish
		mm.listFishesRandom = GenerateFishList();

		// Create some test landscape
		mm.listLandscapesRandom = GenerateLandscapeList();

		// // Create some test fish
		// mm.listFishes = GenerateFishList();
		// mm.cheatFishes = GenerateFishList();
		//
		// // Create some test landscape
		// mm.listLandscapes = GenerateLandscapeList();
		// mm.cheatLandscapes = GenerateLandscapeList();

		// Basic settings
		mm.zenPoint = 0;
		mm.starCore = 0;
		mm.spiritLevel = 1;
		mm.streak = 0;
		mm.totalPlaytime = 0f;
		mm.toggleState = true;
		mm.settings = new Settings { music = true, sound = true, notification = true };
		mm.subscription = new Subscription { starCoreMultiplier = 1f };
		mm.listSong = new List<SongConfig>()
		{
			new SongConfig()
			{
				key           = "calming_meditation_music_for_relaxation_and_mindfulness",
				displayName   = "Calming Meditation Music for Relaxation and Mindfulness",
				iconId        = 0,
				isDownloaded  = true,
				primaryType   = AudioMode.Relax,
				secondaryType = AudioMode.Focus,
				tempo         = 50,
			},
			new SongConfig()
			{
				key           = "soothing_relaxation",
				displayName   = "Soothing Relaxation",
				iconId        = 1,
				isDownloaded  = true,
				primaryType   = AudioMode.Focus,
				secondaryType = AudioMode.Move,
				tempo         = 70,
			},
			new SongConfig()
			{
				key           = "yoga_breath_meditation",
				displayName   = "Yoga Breath Meditation",
				iconId        = 2,
				isDownloaded  = true,
				primaryType   = AudioMode.Calm,
				secondaryType = AudioMode.Relax,
				tempo         = 55,
			},
			new SongConfig()
			{
				key           = "meditation_calming_music",
				displayName   = "Meditation Calming Music",
				iconId        = 3,
				isDownloaded  = true,
				primaryType   = AudioMode.Focus,
				secondaryType = AudioMode.Move,
				tempo         = 60,
			},
			new SongConfig()
			{
				key           = "the_meditation_sleep_music",
				displayName   = "The Meditation Sleep Music",
				iconId        = 4,
				isDownloaded  = true,
				primaryType   = AudioMode.Relax,
				secondaryType = AudioMode.Focus,
				tempo         = 50,
			},
			new SongConfig()
			{
				key           = "piano_cinematic",
				displayName   = "Piano Cinematic",
				iconId        = 5,
				isDownloaded  = true,
				primaryType   = AudioMode.Move,
				secondaryType = AudioMode.Sport,
				tempo         = 80,
			},
			new SongConfig()
			{
				key           = "new_freedom",
				displayName   = "New Freedom",
				iconId        = 6,
				isDownloaded  = true,
				primaryType   = AudioMode.Move,
				secondaryType = AudioMode.Sport,
				tempo         = 88,
			},
			new SongConfig()
			{
				key           = "meditation_and_relaxation_healing_wave",
				displayName   = "Meditation and Relaxation Healing Waves",
				iconId        = 7,
				isDownloaded  = true,
				primaryType   = AudioMode.Calm,
				secondaryType = AudioMode.Relax,
				tempo         = 30,
			},
			new SongConfig()
			{
				key           = "sweet_baby_sleep",
				displayName   = "Sweet Baby Sleep",
				iconId        = 8,
				isDownloaded  = true,
				primaryType   = AudioMode.Sleep,
				secondaryType = AudioMode.Calm,
				tempo         = 20,
			},
			new SongConfig()
			{
				key           = "healing_waters",
				displayName   = "Healing Waters",
				iconId        = 9,
				isDownloaded  = true,
				primaryType   = AudioMode.Sleep,
				secondaryType = AudioMode.Calm,
				tempo         = 20,
			},
			new SongConfig()
			{
				key           = "energy_positive",
				displayName   = "Energy Positive",
				iconId        = 10,
				isDownloaded  = true,
				primaryType   = AudioMode.Sport,
				tempo         = 127,
			},
			new SongConfig()
			{
				key           = "will_edm",
				displayName   = "Will EDM",
				iconId        = 11,
				isDownloaded  = true,
				primaryType   = AudioMode.Sport,
				tempo         = 128,
			}
		};

		// Set decor fish tank
		//mm.SetFishTankToDecor(defaultTank);
	}
	
	private List<FishInfo> GenerateFishList()
	{
		// Fish name lists
		string[] fishNameCommon = { "fish1", "fish2", "fish3", "fish4", "fish5", "fish6" };

		string[] fishNameEpic = {
			"spirit_catfish", "twilight_angelfish", "sunscle_guppy", "glass_butterfly_fish",
			"golden_leaf_tetra", "lotus_carp", "sakura_medaka", "luminious_seahorse",
			"jade_puffer", "moonlight_arowana"
		};

		string[] fishNameLegend = {
			"crystal_shrimp", "crystal_jelly_fish", "celestial_betta", "pearl_lantern_fish",
			"obsidian_lion_fish", "rainbow_discus", "aurora_gourami", "golden_butterfly_fish",
			"koi_of_the_four", "wisper_eel", "mystic_stingray"
		};

		string[] fishNameSuperLegend = {
			"crystal_lotus_jellyfish", "phoenix_koi", "dragon_carp", "mythic_kirin_fish",
			"ice_crystal_betta", "thunder_eel", "nebula_discus", "void_ray", "solar_arowana"
		};

	// Rarity config
		var rarityConfigs = new[]
		{
			new { rarity = Rarity.Common,       rate = 84.01f, weight = 1, bonusRate = 0.10f },
			// new { rarity = Rarity.Rare,         rate = 10.50f, weight = 2, bonusRate = 0.30f },
			// new { rarity = Rarity.SuperRare,    rate =  3.11f, weight = 3, bonusRate = 0.50f },
			new { rarity = Rarity.Epic,         rate =  1.31f, weight = 4, bonusRate = 0.70f },
			new { rarity = Rarity.Legend,       rate =  0.67f, weight = 5, bonusRate = 0.95f },
			new { rarity = Rarity.SuperLegend,  rate =  0.39f, weight = 6, bonusRate = 1.20f },
		};

	// Map rarity -> name list
		var rarityNames = new Dictionary<Rarity, string[]>
		{
			{ Rarity.Common,      fishNameCommon },
			{ Rarity.Epic,        fishNameEpic },
			{ Rarity.Legend,      fishNameLegend },
			{ Rarity.SuperLegend, fishNameSuperLegend },
		};
		
		var fishList = new List<FishInfo>();
		int id = 1;

		foreach (var config in rarityConfigs)
		{
			string[] names = rarityNames[config.rarity];

			for (int i = 0; i < names.Length; i++)
			{
				var name = names[i];
				fishList.Add(new FishInfo
				{
					id         = id,
					fishTankId = -1,
					rarity     = config.rarity,
					weight     = config.weight,
					bonusRate  = config.bonusRate,
					name       = name,
					renderer   = new FishRendererData
					{
						type      = config.rarity < Rarity.Epic ? i + 1 : 1,  // index-based if below Epic
						fin       = 1,
						tail      = 1,
						animation = GetAnimation(config.rarity, name),
						rarity    = config.weight,
					}
				});

				id++;
			}
		}

		return fishList;
	}

	private string GetAnimation(Rarity r, string name)
	{
		switch (r)
		{
			// case Rarity.Common:
			// case Rarity.Rare:
			// case Rarity.SuperRare:
			case Rarity.Epic:
			case Rarity.Legend:
			case Rarity.SuperLegend:
				return name;
			default:
				return string.Empty;
		}
	}
	
	private List<LandscapeInfo> GenerateLandscapeList()
	{
		// Landscape name lists
		string[] landscapeNameCommon = {
			"boulder_coral", "brain_coral", "branch_coral", "bush_coral", "cluster_coral",
			"fan_coral", "finger_coral", "lace_coral", "plate_coral", "tube_coral"
		};

		string[] landscapeNameLegend = {
			"aquatic_stone_gate", "fish_house", "frozen_aurora_spire", "phoenix_coral_flame",
			"shiny_huge_stone", "water_wind_chimes", "mini_waterfall", "pearl_dragon_statue"
		};

		string[] landscapeNameSuperLegend = {
			"crystal_lotus", "crystal_reef_gate", "golden_koi_statue", "hermit_crab",
			"rainbow_shiny_stone", "treasure_chest", "mini_aurora_waterfall"
		};

		// Rarity config
		var rarityConfigs = new[]
		{
			new { rarity = Rarity.Common,       rate = 84.01f, decorWeight = 1, bonusRate = 0.10f },
			// new { rarity = Rarity.Rare,         rate = 10.50f, decorWeight = 2, bonusRate = 0.30f },
			// new { rarity = Rarity.SuperRare,    rate =  3.11f, decorWeight = 3, bonusRate = 0.50f },
			// new { rarity = Rarity.Epic,         rate =  1.31f, decorWeight = 4, bonusRate = 0.70f },
			new { rarity = Rarity.Legend,       rate =  0.67f, decorWeight = 5, bonusRate = 0.95f },
			new { rarity = Rarity.SuperLegend,  rate =  0.39f, decorWeight = 6, bonusRate = 1.20f },
		};

		// Map rarity -> name list
		var rarityNames = new Dictionary<Rarity, string[]>
		{
			{ Rarity.Common,      landscapeNameCommon },
			{ Rarity.Legend,      landscapeNameLegend },
			{ Rarity.SuperLegend, landscapeNameSuperLegend },
		};
		
		var landscapeList = new List<LandscapeInfo>();
		int id = 1;

		foreach (var config in rarityConfigs)
		{
			string[] names = rarityNames[config.rarity];

			foreach (string name in names)
			{
				landscapeList.Add(new LandscapeInfo
				{
					id         = id,
					fishTankId = -1,
					rarity     = config.rarity,
					weight     = config.decorWeight,
					bonusRate  = config.bonusRate,
					name       = name,
					pedestalPos = -1,
					useAnimation = config.rarity != Rarity.Common,
					creature = null
				});

				id++;
			}
		}

		return landscapeList;
	}

	// ─── Fish mutations ──────────────────────────────────────────────────────

	public void AddFish(int fishId, int fishTankId, int decorWeight)
	{
		LogManager.Log($"[DataManager] AddFish: fishId={fishId}, tankId={fishTankId}, weight={decorWeight}");
	}

	public void AddMultipleFish(int fishTankId, (int fishId, int decorWeight)[] items)
	{
		LogManager.Log($"[DataManager] AddMultipleFish: tankId={fishTankId}, count={items.Length}");
	}

	public void RemoveFish(int fishId, int fishTankId, int decorWeight)
	{
		LogManager.Log($"[DataManager] RemoveFish: fishId={fishId}, tankId={fishTankId}, weight={decorWeight}");
	}

	// ─── Landscape mutations ─────────────────────────────────────────────────

	public void AddLandscape(int landscapeId, int fishTankId, int decorWeight, int pedestalPos)
	{
		LogManager.Log($"[DataManager] AddLandscape: id={landscapeId}, tankId={fishTankId}");
	}

	public void RemoveLandscape(int landscapeId, int fishTankId, int decorWeight)
	{
		LogManager.Log($"[DataManager] RemoveLandscape: id={landscapeId}, tankId={fishTankId}");
	}

	public void UpdateLandscapePos(int landscapeId, int pedestalPos)
	{
		LogManager.Log($"[DataManager] UpdateLandscapePos: id={landscapeId}, pos={pedestalPos}");
	}

	// ─── Reward / streak ─────────────────────────────────────────────────────

	public void RewardStreakFishTank(FishTankCreationData[] data)
	{
		LogManager.Log($"[DataManager] RewardStreakFishTank: count={data.Length}");
	}

	public void RewardStreakFish(FishCreationData[] data)
	{
		LogManager.Log($"[DataManager] RewardStreakFish: count={data.Length}");
	}

	public void RewardStreakLandscape(LandscapeCreationData[] data)
	{
		LogManager.Log($"[DataManager] RewardStreakLandscape: count={data.Length}");
	}

	public void IncreaseZenPoint(int amount)
	{
		LogManager.Log($"[DataManager] IncreaseZenPoint: {amount}");
	}

	public void IncreaseStarCore(int amount)
	{
		LogManager.Log($"[DataManager] IncreaseStarCore: {amount}");
	}

	public void AutoClaim(int amount)
	{
		LogManager.Log($"[DataManager] AutoClaim: {amount}");
	}

	public void ClaimStreak()
	{
		LogManager.Log("[DataManager] ClaimStreak");
	}

	public void IncreaseStreak()
	{
		LogManager.Log("[DataManager] IncreaseStreak");
	}

	// ─── Background / settings ───────────────────────────────────────────────

	public void ChangeBackground(int fishTankId)
	{
		LogManager.Log($"[DataManager] ChangeBackground: tankId={fishTankId}");
	}

	public void ChangeToggleState(bool isOn)
	{
		LogManager.Log($"[DataManager] ChangeToggleState: {isOn}");
	}

	// ─── Cheat ───────────────────────────────────────────────────────────────

	public void CreateFishCheat(FishCreationData data)
	{
		LogManager.Log($"[DataManager] CreateFishCheat: {data.name}");
	}

	public void CreateLandscapeCheat(LandscapeCreationData data)
	{
		LogManager.Log($"[DataManager] CreateLandscapeCheat: {data.name}");
	}
}
