using System.Globalization;
using System.Text.RegularExpressions;

namespace LootAdvisor.Core;

/// <summary>The DPS line of a weapon card, and the physical DPS at 20% quality.</summary>
public static class WeaponDps
{
    public const int MaxQuality = 20;

    // On a weapon, "increased Physical Damage" is a local mod: it is already part of the "Physical Damage" property.
    private static readonly Regex IncreasedPhysical = new(@"^(\d+)% increased Physical Damage$");

    /// <summary>
    /// Physical DPS with 20% quality. Quality and local "increased Physical Damage" add together:
    /// shown = base × (1 + (increased + quality) / 100). Null when quality cannot change
    /// (no physical damage, quality 20 or more, or a corrupted item).
    /// </summary>
    public static double? PhysicalDpsAtMaxQuality(Item item)
    {
        if (item.PhysicalDps is not { } pdps || item.Quality >= MaxQuality || item.Corrupted) return null;
        var increased = item.Mods
            .Where(m => m.Kind is ModKind.Explicit or ModKind.Rune)
            .Select(m => IncreasedPhysical.Match(m.Text.Trim()))
            .Where(m => m.Success)
            .Sum(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
        return pdps * (100.0 + increased + MaxQuality) / (100.0 + increased + item.Quality);
    }

    /// <summary>"pDPS 135 · eDPS 20 · DPS 156 · Q20 pDPS 147". Null when the item is not a weapon.</summary>
    public static string? Line(Item item)
    {
        if (item.TotalDps is not { } total) return null;
        var parts = new List<string>();
        if (item.PhysicalDps is { } p) parts.Add($"pDPS {R(p)}");
        if (item.ElementalDps is { } e) parts.Add($"eDPS {R(e)}");
        if (item.ChaosDps is { } c) parts.Add($"cDPS {R(c)}");
        if (parts.Count > 1) parts.Add($"DPS {R(total)}");
        if (PhysicalDpsAtMaxQuality(item) is { } q) parts.Add($"Q20 pDPS {R(q)}");
        return string.Join(" · ", parts);
    }

    private static string R(double v) => Math.Round(v).ToString(CultureInfo.InvariantCulture);
}
