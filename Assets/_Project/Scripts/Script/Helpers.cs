using System.Text.RegularExpressions;
using Spiro.Shop;
using UnityEngine;

public static class Helpers
{
    // Matches a parenthesized plural-suffix marker in a localized template, e.g. the "(s)" in
    // "{0} day(s)", the "(e)" in "{0} Tag(e)", the "(s)" in "{0} jour(s)". See Pluralize.
    private static readonly Regex PluralMarkerPattern = new Regex(@"\(([^)]*)\)", RegexOptions.Compiled);

    /// <summary>
    /// Resolves parenthesized plural markers in an already-localized string against a count, so one
    /// stored template covers both singular and plural. Each "(x)" run is dropped when
    /// <paramref name="count"/> &lt;= 1 (singular — also covers 0 and any negative) and kept as its
    /// inner text "x" otherwise (plural). Works for any language whose plural is a simple suffix append:
    /// en "{0} day(s)" → "1 day" / "3 days", de "{0} Tag(e)" → "1 Tag" / "3 Tage",
    /// fr "{0} jour(s)", es "{0} día(s)", pt "{0} dia(s)". Languages with no number-based
    /// inflection (zh/ja/ko/vi/tr/hi/ru here) simply carry no marker and pass through unchanged.
    /// Call on the resolved template BEFORE substituting the count via string.Format — see
    /// LocalizationService.FormatPlural, which is the intended entry point (this stays a pure
    /// string transform so it survives language switches when re-run from LocalizedText).
    /// </summary>
    public static string Pluralize(string text, long count)
    {
        if (string.IsNullOrEmpty(text)) return text;
        return PluralMarkerPattern.Replace(text, m => count <= 1 ? string.Empty : m.Groups[1].Value);
    }

    /// <summary>
    /// Shortens a large non-negative count into a compact "K"/"M"/"B" form with one decimal place,
    /// truncated (floored) rather than rounded: 10000 → "10K", 11100 → "11.1K", 1111111 → "1.1M",
    /// 1111111111 → "1.1B". Counts below 10000 are shown as-is ("9999", "1100"), and a whole
    /// thousand drops the ".0" ("10000" → "10K"). The decimal point is always a literal "."
    /// (integers are formatted without culture-specific grouping/separators). Negatives keep their
    /// sign. Used for the follower/following counts on PopupProfile.
    /// </summary>
    public static string ShortenCount(long value)
    {
        if (value < 0) return "-" + ShortenCount(-value);
        if (value < 10000) return value.ToString();

        long divisor;
        string suffix;
        if (value >= 1_000_000_000) { divisor = 1_000_000_000L; suffix = "B"; }
        else if (value >= 1_000_000) { divisor = 1_000_000L;     suffix = "M"; }
        else                         { divisor = 1_000L;         suffix = "K"; }

        long scaled = value * 10 / divisor; // one extra digit, floored → truncation not rounding
        long whole = scaled / 10;
        long frac  = scaled % 10;
        return frac == 0 ? $"{whole}{suffix}" : $"{whole}.{frac}{suffix}";
    }

    public static string TruncateName(string name, int maxLength = 12, int keepChars = 5)
    {
        if (string.IsNullOrEmpty(name)) return "-";
        if (name.Length <= maxLength) return name;
        
        return name.Substring(0, keepChars) + "..." + name.Substring(name.Length - keepChars);
    }
    
    public static Color ParseHex(string hex)
    {
        if (!string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out Color c)) return c;
        return Color.white;
    }
    
    public static string GetItemName(string name)
    {
        switch (name)
        {
            case "fish1": return "Blue Fish";
            case "fish2": return "Golden Fish";
            case "fish3": return "Clown Fish";
            case "fish4": return "Angelfish";
            case "fish5": return "Bubble Fish";
            case "fish6": return "Round Goldfish";
            default:      return name.Replace("_", " ");
        }
    }

    /// <summary>
    /// Capitalizes the first letter of each word (e.g. "abc xyz" or "abc_xyz" → "Abc Xyz").
    /// Underscores are treated as word separators and normalized to spaces; the rest of each
    /// word is left as-is (only the leading character is upper-cased).
    /// </summary>
    public static string ToTitleCase(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var parts = text.Replace("_", " ").Split(' ');
        for (int i = 0; i < parts.Length; i++)
            if (parts[i].Length > 0)
                parts[i] = char.ToUpper(parts[i][0]) + parts[i].Substring(1);
        return string.Join(" ", parts);
    }

    public static string GetStat1Label(ShopItemType t)
    {
        switch (t)
        {
            case ShopItemType.FishTank:  return "Capacity";
            case ShopItemType.Fish:      return "Bonus Rate";
            case ShopItemType.Landscape: return "Bonus Rate";
            default:                     return "";
        }
    }

    public static string GetStat2Label(ShopItemType t)
    {
        switch (t)
        {
            case ShopItemType.FishTank:  return "Decor Slot";
            case ShopItemType.Fish:      return "Decor Weight";
            case ShopItemType.Landscape: return "Decor Weight";
            default:                     return "";
        }
    }

    public static string GetStat3Label(ShopItemType t)
    {
        switch (t)
        {
            case ShopItemType.FishTank:  return "StarCore";
            case ShopItemType.Fish:      return "Fish Size";
            case ShopItemType.Landscape: return "Fish Tank";
            default:                     return "";
        }
    }
    
    public static string GetStat4Label(ShopItemType t)
    {
        switch (t)
        {
            case ShopItemType.Fish:      return "Fish Tank";
            default:                     return "";
        }
    }

    public static string GetStat1LabelKey(ShopItemType t)
    {
        switch (t)
        {
            case ShopItemType.FishTank:  return "capacity";
            case ShopItemType.Fish:      return "bonus_rate";
            case ShopItemType.Landscape: return "bonus_rate";
            default:                     return "";
        }
    }

    public static string GetStat2LabelKey(ShopItemType t)
    {
        switch (t)
        {
            case ShopItemType.FishTank:  return "decor_slot";
            case ShopItemType.Fish:      return "decor_weight";
            case ShopItemType.Landscape: return "decor_weight";
            default:                     return "";
        }
    }

    public static string GetStat3LabelKey(ShopItemType t)
    {
        switch (t)
        {
            case ShopItemType.FishTank:  return "star_core_per_minute";
            case ShopItemType.Fish:      return "fish_size";
            case ShopItemType.Landscape: return "fish_tank";
            default:                     return "";
        }
    }

    public static string GetStat4LabelKey(ShopItemType t)
    {
        switch (t)
        {
            case ShopItemType.Fish:      return "fish_tank";
            default:                     return "";
        }
    }
}