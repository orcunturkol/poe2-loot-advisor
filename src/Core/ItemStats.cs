using System.Globalization;
using System.Text.RegularExpressions;

namespace LootAdvisor.Core;

public enum Element { Fire, Cold, Lightning }

public enum CoreStat { Life, Fire, Cold, Lightning, MovementSpeed, Spirit }

/// <summary>Totals of the mod stats that the rules use. Values from all mods are added.</summary>
public sealed record ItemStats(int Life, IReadOnlyDictionary<Element, int> Resistances, int MovementSpeed, int Spirit)
{
    public int TotalResistance => Resistances.Values.Sum();

    // The mod wording is from English PoE2 item text. Verify it against the real samples.
    // An optional trailing tag such as "(implicit)" or "(rune)" is allowed.
    private const string Tail = @"(?:\s*\([a-z]+\))?$";

    private static readonly Regex LifeRx = new(@"^\+(\d+) to maximum Life" + Tail, RegexOptions.IgnoreCase);
    private static readonly Regex OneResRx = new(@"^\+(\d+)% to (Fire|Cold|Lightning) Resistance" + Tail, RegexOptions.IgnoreCase);
    private static readonly Regex TwoResRx = new(@"^\+(\d+)% to (Fire|Cold|Lightning) and (Fire|Cold|Lightning) Resistances" + Tail, RegexOptions.IgnoreCase);
    private static readonly Regex AllResRx = new(@"^\+(\d+)% to all Elemental Resistances" + Tail, RegexOptions.IgnoreCase);
    private static readonly Regex MoveRx = new(@"^(\d+)% increased Movement Speed" + Tail, RegexOptions.IgnoreCase);
    private static readonly Regex SpiritRx = new(@"^\+(\d+) to Spirit" + Tail, RegexOptions.IgnoreCase);

    private static readonly Regex[] CoreStats = [LifeRx, OneResRx, TwoResRx, AllResRx, MoveRx, SpiritRx];

    /// <summary>True for lines that the rules already count by value (life, resistance, movement speed, spirit).</summary>
    public static bool IsCoreStat(string text) => CoreStats.Any(rx => rx.IsMatch(text.Trim()));

    /// <summary>True when the line adds to the stat. "+10% to all Elemental Resistances" adds to each element.</summary>
    public static bool Adds(string text, CoreStat stat)
    {
        text = text.Trim();
        Match m;
        return stat switch
        {
            CoreStat.Life => LifeRx.IsMatch(text),
            CoreStat.MovementSpeed => MoveRx.IsMatch(text),
            CoreStat.Spirit => SpiritRx.IsMatch(text),
            _ => AllResRx.IsMatch(text)
                 || ((m = OneResRx.Match(text)).Success && Parse(m, 2).ToString() == stat.ToString())
                 || ((m = TwoResRx.Match(text)).Success
                     && (Parse(m, 2).ToString() == stat.ToString() || Parse(m, 3).ToString() == stat.ToString())),
        };
    }

    public static ItemStats From(IEnumerable<Mod> mods)
    {
        int life = 0, move = 0, spirit = 0;
        var res = new Dictionary<Element, int> { [Element.Fire] = 0, [Element.Cold] = 0, [Element.Lightning] = 0 };

        foreach (var mod in mods)
        {
            var text = mod.Text.Trim();
            Match m;
            if ((m = LifeRx.Match(text)).Success) life += Num(m, 1);
            else if ((m = OneResRx.Match(text)).Success) res[Parse(m, 2)] += Num(m, 1);
            else if ((m = TwoResRx.Match(text)).Success)
            {
                res[Parse(m, 2)] += Num(m, 1);
                res[Parse(m, 3)] += Num(m, 1);
            }
            else if ((m = AllResRx.Match(text)).Success)
            {
                foreach (var e in Enum.GetValues<Element>()) res[e] += Num(m, 1);
            }
            else if ((m = MoveRx.Match(text)).Success) move += Num(m, 1);
            else if ((m = SpiritRx.Match(text)).Success) spirit += Num(m, 1);
        }

        return new ItemStats(life, res, move, spirit);
    }

    private static int Num(Match m, int g) => int.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture);

    private static Element Parse(Match m, int g) => Enum.Parse<Element>(m.Groups[g].Value, ignoreCase: true);
}
