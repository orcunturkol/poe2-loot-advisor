using System.Globalization;
using System.Text.RegularExpressions;

namespace LootAdvisor.Core.Pricing;

/// <summary>
/// One reward line read from the screen, for example "6x Arcanist's Etcher".
/// Counted is false when OCR lost the "Nx" part: the count is then 1.
/// </summary>
public sealed record RecipeLine(int Count, string Name, bool Counted = true);

/// <summary>Reads "Nx Item" reward lines (Runeshape Combinations and similar lists) and prices them with poe.ninja.</summary>
public static class RecipeValues
{
    // OCR reads "1x" as "lx", "Ix" or "IX" in the game font, so I, l and | count as 1. The count can be missing.
    private static readonly Regex LineRx = new(@"^(?:([0-9Il|]{1,3})\s*[x×X]\s+)?([A-Za-z'’ \-]{3,60})$");

    /// <summary>
    /// The possible reward lines among all OCR lines. A line without a count is only a candidate:
    /// Lines keeps it only when poe.ninja knows the name.
    /// </summary>
    public static List<RecipeLine> Parse(IEnumerable<string> lines) =>
        lines.Select(l => LineRx.Match(l.Trim()))
             .Where(m => m.Success)
             .Select(m => m.Groups[1].Success
                 ? new RecipeLine(Count(m.Groups[1].Value), Name(m.Groups[2].Value))
                 : new RecipeLine(1, Name(m.Groups[2].Value), Counted: false))
             .Distinct()
             .ToList();

    private static int Count(string s) =>
        int.Parse(s.Replace('I', '1').Replace('l', '1').Replace('|', '1'), CultureInfo.InvariantCulture);

    private static string Name(string s) => s.Replace('’', '\'').Trim();

    /// <summary>
    /// Card lines, most valuable first: "6x Arcanist's Etcher: 1.2 ex". A name that poe.ninja does not know
    /// gets "no price". The first line is marked as the best choice.
    /// </summary>
    public static List<string> Lines(IReadOnlyList<RecipeLine> rows, NinjaSnapshot snapshot)
    {
        var priced = rows
            .Select(r => (Row: r, Quote: snapshot.FindClosest(r.Name)))
            .Where(x => x.Row.Counted || x.Quote is not null)   // other screen text has no count and no price
            .Select(x => (Row: x.Quote is { } q ? x.Row with { Name = q.Name } : x.Row, x.Quote))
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
