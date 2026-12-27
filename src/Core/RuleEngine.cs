using System.Globalization;

namespace LootAdvisor.Core;

public enum Verdict { Market, Salvage, Disenchant, SellToVendor, CheckYourself, Currency, Upgrade, Recipes }

public sealed record Decision(Verdict Verdict, IReadOnlyList<string> Reasons, string? Note = null, string? CraftHint = null, string? Dps = null);

/// <summary>Applies the rules in order. The first rule that matches wins.</summary>
public static class RuleEngine
{
    public const int MaxReasons = 3;
    public const string MarketNote = "In game: Shift+Alt+click for price";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public const int MaxExplicitMods = 6; // game rule: 3 prefixes + 3 suffixes

    public static Decision Decide(Item item, Rules rules)
    {
        var decision = DecideVerdict(item, rules) with { Dps = WeaponDps.Line(item) };
        return decision.Verdict == Verdict.Market ? decision : decision with { CraftHint = CraftHint(item, rules) };
    }

    /// <summary>
    /// "Try crafting" for a normal, magic or rare item with a good stat.
    /// Not for corrupted items, and not for a rare item with no open affix.
    /// </summary>
    private static string? CraftHint(Item item, Rules rules)
    {
        if (!rules.Craft.Enabled || item.Corrupted || item.ParseFailed || item.Unidentified) return null;
        if (item.Rarity is not (Rarity.Normal or Rarity.Magic or Rarity.Rare)) return null;
        if (item.Rarity == Rarity.Rare && ExplicitModCount(item) >= MaxExplicitMods) return null;

        var good = GoodStats(item, rules.Market);
        return good.Count >= rules.Craft.MinGoodStats ? $"Try crafting: {string.Join(", ", good.Take(2))}" : null;
    }

    /// <summary>Prefixes and suffixes. Lines under one header count as one mod.</summary>
    public static int ExplicitModCount(Item item) =>
        item.Mods.Where(m => m.Kind == ModKind.Explicit).Select(m => m.Group).Distinct().Count();

    private static Decision DecideVerdict(Item item, Rules rules)
    {
        // 1. CHECK MANUALLY (and currency, which gets prices instead of a verdict)
        if (item.ParseFailed) return new(Verdict.CheckYourself, ["could not read item"]);
        if (item.Rarity == Rarity.Currency) return new(Verdict.Currency, []);
        if (item.Unidentified) return new(Verdict.CheckYourself, ["unidentified"]);
        if (item.Rarity == Rarity.Unique) return new(Verdict.CheckYourself, ["unique"]);
        if (item.Rarity == Rarity.Other) return new(Verdict.CheckYourself, ["not equipment"]); // gem, ...
        if (item.Rarity is Rarity.Magic or Rarity.Rare && item.Mods.Count == 0 && item.UnknownLines.Count > 0)
            return new(Verdict.CheckYourself, ["could not read mods"]); // fail-safe: never a silent vendor verdict

        // 2. MARKET
        if (item.Rarity == Rarity.Rare)
        {
            var alone = AloneSignals(item, rules.Market);
            var good = GoodStats(item, rules.Market);
            if (alone.Count > 0) return Market([.. alone, .. good]);
            if (good.Count >= rules.Market.MinGoodStats) return Market(good);
        }

        // 3. SALVAGE
        var salvage = SalvageReasons(item, rules.Salvage);
        if (salvage.Count > 0) return new(Verdict.Salvage, salvage);

        // 4. DISENCHANT
        if (item.Rarity == Rarity.Rare && rules.PreferRegalShards)
            return new(Verdict.Disenchant, ["Regal Shard"]);

        // 5. VENDOR
        return new(Verdict.SellToVendor, ["gold"]);
    }

    private static Decision Market(List<string> reasons) =>
        new(Verdict.Market, reasons.Distinct().Take(MaxReasons).ToList(), MarketNote);

    /// <summary>The mods that count for the market.</summary>
    private static List<Mod> MarketMods(Item item, MarketRules m) =>
        m.CountRuneMods ? [.. item.Mods] : item.Mods.Where(x => x.Kind != ModKind.Rune).ToList();

    /// <summary>Signals that send a rare item to the market alone.</summary>
    public static List<string> AloneSignals(Item item, MarketRules m)
    {
        var list = new List<string>();

        if (item.PhysicalDps is { } pdps && pdps >= m.MinWeaponPhysicalDps)
            list.Add($"pDPS {Round(pdps)}");
        else if (item.TotalDps is { } dps && dps >= Rules.ForClass(m.MinWeaponDps, item.ItemClass))
            list.Add($"DPS {Round(dps)}");

        if (m.DefenceAlone.TryGetValue(item.ItemClass, out var t) && DefenceReason(item, t) is { } d)
            list.Add(d);

        if (IsBoots(item))
        {
            var stats = ItemStats.From(MarketMods(item, m));
            if (stats.MovementSpeed >= m.MinBootsMovementSpeed && stats.TotalResistance >= m.BootsComboMinTotalResistance)
                list.Add($"{stats.MovementSpeed}% speed + {stats.TotalResistance}% res");
        }

        return list;
    }

    /// <summary>
    /// The good stats of the item, as short reasons.
    /// One mod gives one good stat at most.
    /// </summary>
    public static List<string> GoodStats(Item item, MarketRules m)
    {
        var mods = MarketMods(item, m);
        var stats = ItemStats.From(mods);
        var list = new List<string>();

        if (stats.Life >= Rules.ForClass(m.MinLife, item.ItemClass)) list.Add($"+{stats.Life} life{RollNote(mods, CoreStat.Life)}");

        // Each element counts as a separate good stat. The total counts only when no element does.
        var elements = stats.Resistances.Where(r => r.Value >= m.MinResistance).OrderByDescending(r => r.Value).ToList();
        foreach (var (element, value) in elements)
            list.Add($"{value}% {ElementName(element)} res{RollNote(mods, Enum.Parse<CoreStat>(element.ToString()))}");
        if (elements.Count == 0 && stats.TotalResistance >= m.MinTotalResistance)
            list.Add($"{stats.TotalResistance}% total res");

        if (stats.Spirit >= m.MinSpirit) list.Add($"+{stats.Spirit} spirit{RollNote(mods, CoreStat.Spirit)}");

        if (m.Defence.TryGetValue(item.ItemClass, out var t) && DefenceReason(item, t) is { } d)
            list.Add(d);

        if (IsBoots(item) && stats.MovementSpeed >= m.MinBootsMovementSpeed)
            list.Add($"{stats.MovementSpeed}% move speed{RollNote(mods, CoreStat.MovementSpeed)}");

        foreach (var g in TierGroups(item, m))
        {
            var rolls = g.Where(x => x.Roll is not null).Select(x => x.Roll!.Value).ToList();
            var roll = rolls.Count == 0 ? "" : $" {(int)Math.Round(rolls.Average())}%";
            list.Add($"T{g[0].Tier} {g[0].Affix}".TrimEnd() + roll);
        }

        return list;
    }

    /// <summary>
    /// High-tier mods with a listed tag, best tier first. Each entry is the lines of one mod.
    /// A mod with a life, resistance, speed or spirit line is left out: it is already counted by value.
    /// </summary>
    public static List<List<Mod>> TierGroups(Item item, MarketRules m)
    {
        var mods = MarketMods(item, m);
        return mods
            .Where(x => x.Kind == ModKind.Explicit && x.Tier is { } tier && tier <= m.MaxGoodTier)
            .Where(x => m.TierTags.Any(x.HasTag))
            .GroupBy(x => x.Group)
            .Where(g => !mods.Any(x => x.Group == g.Key && ItemStats.IsCoreStat(x.Text)))
            .OrderBy(g => g.First().Tier)
            .Select(g => g.ToList())
            .ToList();
    }

    /// <summary>
    /// " (T2, 92%)" for the best-tier mod that adds to the stat. Only the tier or only the roll when the other is unknown.
    /// Empty when no mod line with a tier or a range adds to the stat.
    /// </summary>
    private static string RollNote(List<Mod> mods, CoreStat stat)
    {
        var best = mods
            .Where(x => (x.Tier is not null || x.Roll is not null) && ItemStats.Adds(x.Text, stat))
            .OrderBy(x => x.Tier ?? int.MaxValue)
            .ThenByDescending(x => x.Roll ?? -1)
            .FirstOrDefault();
        if (best is null) return "";
        var parts = new List<string>();
        if (best.Tier is { } t) parts.Add($"T{t}");
        if (best.Roll is { } r) parts.Add($"{r}%");
        return $" ({string.Join(", ", parts)})";
    }

    private static string? DefenceReason(Item item, DefenceThreshold t)
    {
        if (t.Armour is { } a && item.Armour >= a) return $"{item.Armour} armour";
        if (t.Evasion is { } e && item.Evasion >= e) return $"{item.Evasion} evasion";
        if (t.EnergyShield is { } s && item.EnergyShield >= s) return $"{item.EnergyShield} ES";
        return null;
    }

    private static List<string> SalvageReasons(Item item, SalvageRules s)
    {
        var list = new List<string>();
        if (item.Sockets > 0)
            list.Add($"{item.Sockets} socket{(item.Sockets > 1 ? "s" : "")} → {s.SocketMaterial}");
        if (item.Quality > 0 && s.QualityMaterials.TryGetValue(item.ItemClass, out var material))
            list.Add($"{item.Quality}% quality → {material}");
        return list;
    }

    private static string Round(double v) => Math.Round(v).ToString(Inv);

    private static bool IsBoots(Item item) =>
        string.Equals(item.ItemClass, "Boots", StringComparison.OrdinalIgnoreCase);

    private static string ElementName(Element e) => e switch
    {
        Element.Fire => "fire",
        Element.Cold => "cold",
        Element.Lightning => "lightning",
        _ => e.ToString(),
    };
}
