using System;
using System.Collections.Generic;

public enum FishName
{
    // Normal fish
    Fish1,
    Fish2,
    Fish3,
    Fish4,
    Fish5,
    Fish6,

    // Epic
    E_Glass_Butterfly_Fish,
    E_Golden_Leaf,
    E_Jade_Puffer,
    E_Lotus_Carp,
    E_Luminious_Seahorse,
    E_Moonlight_Arowana,
    E_Sakura_Medaka,
    E_Spirit_Catfish,
    E_Sunscle_Guppy,
    E_Twilight_Angelfish,

    // Legend
    L_Aurora_Gourami,
    L_Celestial_Betta,
    L_Crystal_Jelly_Fish,
    L_Crystal_Shrimp,
    L_Golden_Butterfly_Fish,
    L_Koi_Of_The_Four,
    L_Mystic_Stingray,
    L_Obsidian_Lion_Fish,
    L_Pearl_Lantern_Fish,
    L_Rainbow_Discus,
    L_Wisper_Eel,

    // Super Legend
    SL_Crystal_Lotus_JellyFish,
    SL_Dragon_Carp,
    SL_Ice_Crystal_Betta,
    SL_Mythic_Kirin_Fish,
    SL_Nebula_Discus,
    SL_Phoenix_Koi,
    SL_Solar_Arowana,
    SL_Thunder_Eel,
    SL_Void_Ray
}

public static class FishNameHelper
{
    private static readonly Dictionary<string, FishName> StringToEnum = new()
    {
        { "fish1", FishName.Fish1 },
        { "fish2", FishName.Fish2 },
        { "fish3", FishName.Fish3 },
        { "fish4", FishName.Fish4 },
        { "fish5", FishName.Fish5 },
        { "fish6", FishName.Fish6 },
        // Epic
        { "glass_butterfly_fish", FishName.E_Glass_Butterfly_Fish },
        { "golden_leaf_tetra", FishName.E_Golden_Leaf },
        { "jade_puffer", FishName.E_Jade_Puffer },
        { "lotus_carp", FishName.E_Lotus_Carp },
        { "luminious_seahorse", FishName.E_Luminious_Seahorse },
        { "moonlight_arowana", FishName.E_Moonlight_Arowana },
        { "sakura_medaka", FishName.E_Sakura_Medaka },
        { "spirit_catfish", FishName.E_Spirit_Catfish },
        { "sunscle_guppy", FishName.E_Sunscle_Guppy },
        { "twilight_angelfish", FishName.E_Twilight_Angelfish },
        // Legend
        { "aurora_gourami", FishName.L_Aurora_Gourami },
        { "celestial_betta", FishName.L_Celestial_Betta },
        { "crystal_jelly_fish", FishName.L_Crystal_Jelly_Fish },
        { "crystal_shrimp", FishName.L_Crystal_Shrimp },
        { "golden_butterfly_fish", FishName.L_Golden_Butterfly_Fish },
        { "koi_of_the_four", FishName.L_Koi_Of_The_Four },
        { "mystic_stingray", FishName.L_Mystic_Stingray },
        { "obsidian_lion_fish", FishName.L_Obsidian_Lion_Fish },
        { "pearl_lantern_fish", FishName.L_Pearl_Lantern_Fish },
        { "rainbow_discus", FishName.L_Rainbow_Discus },
        { "wisper_eel", FishName.L_Wisper_Eel },
        // Super Legend
        { "crystal_lotus_jellyfish", FishName.SL_Crystal_Lotus_JellyFish },
        { "dragon_carp", FishName.SL_Dragon_Carp },
        { "ice_crystal_betta", FishName.SL_Ice_Crystal_Betta },
        { "mythic_kirin_fish", FishName.SL_Mythic_Kirin_Fish },
        { "nebula_discus", FishName.SL_Nebula_Discus },
        { "phoenix_koi", FishName.SL_Phoenix_Koi },
        { "solar_arowana", FishName.SL_Solar_Arowana },
        { "thunder_eel", FishName.SL_Thunder_Eel },
        { "void_ray", FishName.SL_Void_Ray },
    };

    private static readonly Dictionary<FishName, string> EnumToString = new();

    static FishNameHelper()
    {
        foreach (var kvp in StringToEnum)
            EnumToString[kvp.Value] = kvp.Key;
    }

    public static FishName GetFishName(string name)
    {
        if (StringToEnum.TryGetValue(name, out var result))
            return result;
        throw new ArgumentException($"Unknown fish name: {name}");
    }

    public static string GetFishNameString(FishName fish)
    {
        if (EnumToString.TryGetValue(fish, out var result))
            return result;
        throw new ArgumentException($"Unknown FishName enum: {fish}");
    }
}
