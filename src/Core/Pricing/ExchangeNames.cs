using System.Text.RegularExpressions;

namespace LootAdvisor.Core.Pricing;

/// <summary>
/// Names under which an item can be listed on poe.ninja and in the trade bulk exchange.
/// Uncut gems and waystones are listed with their level or tier: "Uncut Support Gem (Level 3)", "Waystone (Tier 15)".
/// </summary>
public static class ExchangeNames
{
    private static readonly Regex FirstNumber = new(@"\d+");

    // A magic waystone has its base inside its name: "Thunderous Waystone (Tier 11)".
    private static readonly Regex WaystoneBase = new(@"\bWaystone \(Tier \d+\)$");

    public static IEnumerable<string> Candidates(Item item)
    {
        var names = new[] { item.BaseType, item.Name }.OfType<string>().Distinct().ToList();
        foreach (var name in names) yield return name;
        foreach (var name in names)
            if (WaystoneBase.Match(name) is { Success: true } w && w.Value != name) yield return w.Value;

        foreach (var name in names)
        {
            if (Number(item, "Level") is { } level) yield return $"{name} (Level {level})";
            if ((Number(item, "Waystone Tier") ?? Number(item, "Tier")) is { } tier) yield return $"{name} (Tier {tier})";
        }
    }

    private static string? Number(Item item, string key) =>
        item.Properties.TryGetValue(key, out var v) && FirstNumber.Match(v) is { Success: true } m ? m.Value : null;
}
