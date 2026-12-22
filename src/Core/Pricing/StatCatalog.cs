using System.Text.Json;
using System.Text.RegularExpressions;

namespace LootAdvisor.Core.Pricing;

/// <summary>
/// The explicit stats of the trade site (/api/trade2/data/stats).
/// Finds the stat id for a mod line, for example "+52 to Spirit" → "# to Spirit".
/// </summary>
public sealed class StatCatalog
{
    private const string LocalTag = " (Local)";
    private static readonly Regex Number = new(@"\d+(?:\.\d+)?");
    private static readonly Regex Markup = new(@"\[(?:[^|\]]*\|)?([^\]]*)\]"); // "[Resistances|Cold Resistance]" → "Cold Resistance"

    private readonly Dictionary<string, List<(string Id, bool Local)>> _byTemplate = [];

    public static StatCatalog Parse(string json)
    {
        var catalog = new StatCatalog();
        using var doc = JsonDocument.Parse(json);
        foreach (var group in doc.RootElement.GetProperty("result").EnumerateArray())
        {
            if (group.GetProperty("id").GetString() != "explicit") continue;
            foreach (var entry in group.GetProperty("entries").EnumerateArray())
            {
                var text = entry.GetProperty("text").GetString() ?? "";
                var local = text.EndsWith(LocalTag, StringComparison.Ordinal);
                var key = Template(local ? text[..^LocalTag.Length] : text);
                if (!catalog._byTemplate.TryGetValue(key, out var ids)) catalog._byTemplate[key] = ids = [];
                ids.Add((entry.GetProperty("id").GetString()!, local));
            }
        }
        return catalog;
    }

    /// <summary>"+25% to Fire Resistance" → "#% to fire resistance"</summary>
    public static string Template(string text)
    {
        var t = Markup.Replace(text, "$1");
        t = Number.Replace(t, "#").Replace("+#", "#").Replace("-#", "#");
        return t.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// The stat id, or null when there is no match or more than one.
    /// preferLocal: weapons and armour use the "(Local)" stat when one exists.
    /// </summary>
    public string? FindExplicit(string modText, bool preferLocal)
    {
        if (!_byTemplate.TryGetValue(Template(modText), out var ids)) return null;
        var local = ids.Where(i => i.Local).ToList();
        var global = ids.Where(i => !i.Local).ToList();
        var pick = preferLocal && local.Count > 0 ? local : global.Count > 0 ? global : local;
        return pick.Count == 1 ? pick[0].Id : null;
    }

    /// <summary>The value the trade site compares: one number, or the average of "Adds a to b".</summary>
    public static double? ModValue(string modText)
    {
        var numbers = Number.Matches(modText).Select(m => double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        return numbers.Count switch
        {
            0 => null,
            1 => numbers[0],
            _ => (numbers[0] + numbers[1]) / 2,
        };
    }
}
