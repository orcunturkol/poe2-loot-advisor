namespace LootAdvisor.Core;

public enum Rarity { Normal, Magic, Rare, Unique, Currency, Other }

public enum ModKind { Explicit, Implicit, Rune, Enchant }

/// <summary>
/// One mod line. Lines under the same "{ ... Modifier ... }" header share Group, Tier, Affix and Tags.
/// Tier 1 is the best tier. Rune and implicit lines can have no tier.
/// Roll is the place of the value in the tier range, 0-100 ("+47(47-72)" gives 0). Null when the line has no range.
/// </summary>
public sealed record Mod(
    string Text,
    ModKind Kind = ModKind.Explicit,
    int? Tier = null,
    string? Affix = null,
    string Tags = "",
    int Group = 0,
    int? Roll = null)
{
    public bool HasTag(string tag) =>
        Tags.Split(',', StringSplitOptions.TrimEntries).Contains(tag, StringComparer.OrdinalIgnoreCase);
}

public sealed record DamageRange(int Min, int Max)
{
    public double Average => (Min + Max) / 2.0;
}

public sealed record Requirements(int? Level, int? Str, int? Dex, int? Int);

/// <summary>A parsed PoE2 item. The parser fills it; the rule engine reads it.</summary>
public sealed record Item
{
    public required string ItemClass { get; init; }
    public required Rarity Rarity { get; init; }
    public string? Name { get; init; }
    public string? BaseType { get; init; }
    public int? ItemLevel { get; init; }
    public Requirements? Requirements { get; init; }
    public int Quality { get; init; }
    public int Sockets { get; init; }

    /// <summary>All "Key: value" property lines, with tags such as "(augmented)" removed. For example "Level" → "12".</summary>
    public IReadOnlyDictionary<string, string> Properties { get; init; } = new Dictionary<string, string>();

    /// <summary>"Stack Size: 12/40" gives 12. Null for items that do not stack.</summary>
    public int? StackSize { get; init; }
    public int? Armour { get; init; }
    public int? Evasion { get; init; }
    public int? EnergyShield { get; init; }
    public DamageRange? PhysicalDamage { get; init; }
    public IReadOnlyList<DamageRange> ElementalDamage { get; init; } = [];
    public DamageRange? ChaosDamage { get; init; }
    public double? AttacksPerSecond { get; init; }
    public IReadOnlyList<Mod> Mods { get; init; } = [];
    public bool Corrupted { get; init; }
    public bool Unidentified { get; init; }

    /// <summary>True when the text looked like a PoE2 item but the parser could not read it.</summary>
    public bool ParseFailed { get; init; }

    /// <summary>Lines the parser did not recognise. They do not make the item fail.</summary>
    public IReadOnlyList<string> UnknownLines { get; init; } = [];

    /// <summary>(min + max) / 2 * APS. Null when the item is not a weapon.</summary>
    public double? PhysicalDps =>
        PhysicalDamage is { } d && AttacksPerSecond is { } aps ? d.Average * aps : null;

    /// <summary>Elemental average hit * APS. Null when the weapon has no elemental damage.</summary>
    public double? ElementalDps =>
        AttacksPerSecond is { } aps && ElementalDamage.Count > 0 ? ElementalDamage.Sum(d => d.Average) * aps : null;

    /// <summary>Chaos average hit * APS. Null when the weapon has no chaos damage.</summary>
    public double? ChaosDps => ChaosDamage is { } d && AttacksPerSecond is { } aps ? d.Average * aps : null;

    /// <summary>(physical + elemental + chaos average hit) * APS. Null when the item is not a weapon.</summary>
    public double? TotalDps =>
        AttacksPerSecond is { } aps && (PhysicalDamage is not null || ElementalDamage.Count > 0 || ChaosDamage is not null)
            ? ((PhysicalDamage?.Average ?? 0) + ElementalDamage.Sum(d => d.Average) + (ChaosDamage?.Average ?? 0)) * aps
            : null;
}
