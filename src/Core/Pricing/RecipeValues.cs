using System.Globalization;
using System.Text.RegularExpressions;

namespace LootAdvisor.Core.Pricing;

/// <summary>One reward line read from the screen, for example "6x Arcanist's Etcher".</summary>
public sealed record RecipeLine(int Count, string Name);

/// <summary>Reads "Nx Item" reward lines (Runeshape Combinations and similar lists) and prices them with poe.ninja.</summary>
public static class RecipeValues
{
    private static readonly Regex LineRx = new(@"^(\d{1,3})\s*[x×X]\s+([A-Za-z'’ \-]{3,60})$");

    /// <summary>The reward lines among all OCR lines. Other text on the screen is ignored.</summary>
    public static List<RecipeLine> Parse(IEnumerable<string> lines) =>
        lines.Select(l => LineRx.Match(l.Trim()))
             .Where(m => m.Success)
             .Select(m => new RecipeLine(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                                         m.Groups[2].Value.Replace('’', '\'').Trim()))
             .Distinct()
             .ToList();

    /// <summary>
    /// Card lines, most valuable first: "6x Arcanist's Etcher: 1.2 ex". A name that poe.ninja does not know
    /// gets "no price". The first line is marked as the best choice.
    /// </summary>
    public static List<string> Lines(IReadOnlyList<RecipeLine> rows, NinjaSnapshot snapshot)
    {
        var priced = rows
            .Select(r => (Row: r, Quote: snapshot.FindClosest(r.Name)))
            .Select(x => (x.Row, Ex: x.Quote is { } q ? q.DivineValue * snapshot.ExaltedPerDivine * x.Row.Count : (double?)null))
            .OrderByDescending(x => x.Ex ?? -1)
            .ToList();
        return priced.Select((x, i) =>
            $"{x.Row.Count}x {x.Row.Name}: {(x.Ex is { } ex ? Ex(ex) : "no price")}{(i == 0 && x.Ex is not null ? "  ← best" : "")}")
            .ToList();
    }

    private static string Ex(double v) => v switch
    {
        >= 100 => $"{v.ToString("0", CultureInfo.InvariantCulture)} ex",
        >= 10 => $"{v.ToString("0.#", CultureInfo.InvariantCulture)} ex",
        _ => $"{v.ToString("0.##", CultureInfo.InvariantCulture)} ex",
    };
}
