using System.Globalization;
using System.Text.RegularExpressions;

namespace LootAdvisor.Core;

/// <summary>
/// Reads the PoE2 item text that Ctrl+C puts on the clipboard (English, with mod headers).
/// The format comes from real samples in tests/Tests/Fixtures. Do not add guessed formats.
/// </summary>
public static class ItemParser
{
    private const string Separator = "--------";
    private const string ItemClassPrefix = "Item Class: ";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // "+8(7-13)%" -> "+8%", "27.8(23.1-29)" -> "27.8"
    private static readonly Regex RollRange = new(@"\(-?\d+(?:\.\d+)?--?\d+(?:\.\d+)?\)");

    // The value and its range: "47(47-72)", "-10(-15--5)", "30(30-20)"
    private static readonly Regex RolledValue = new(@"(-?\d+(?:\.\d+)?)\((-?\d+(?:\.\d+)?)-(-?\d+(?:\.\d+)?)\)");

    // "(augmented)", "(unmet)", "(fire)" after a value
    private static readonly Regex ValueTag = new(@"\s*\([a-z ]+\)");

    private static readonly Regex Property = new(@"^([A-Za-z' ]+): (.+)$");
    // { Prefix Modifier "Cheetah's" (Tier: 2) — Speed }   { Implicit Modifier }
    private static readonly Regex HeaderRx = new(
        @"^\{ (?<kind>[A-Za-z ]+?) Modifier(?: ""(?<affix>[^""]+)"")?(?: \(Tier: (?<tier>\d+)\))?(?: — (?<tags>.+?))? \}$");

    private static readonly Regex QualityRx = new(@"^\+(\d+)%$");
    private const string RuneTag = " (rune)";
    private static readonly Regex DamageRangeRx = new(@"^(\d+)-(\d+)$");
    private static readonly Regex LevelRx = new(@"Level (\d+)");
    private static readonly Regex AttributeRx = new(@"(\d+) (Str|Dex|Int)\b");

    /// <summary>
    /// Returns null when the text is not a PoE2 item.
    /// Returns an item with ParseFailed when the text starts like an item but cannot be read.
    /// </summary>
    public static Item? Parse(string text)
    {
        var lines = text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            .Select(l => l.Trim()).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);

        if (lines.Count == 0 || !lines[0].StartsWith(ItemClassPrefix, StringComparison.Ordinal))
            return null;

        var itemClass = lines[0][ItemClassPrefix.Length..].Trim();
        try
        {
            return ParseItem(itemClass, lines);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or InvalidDataException)
        {
            return new Item { ItemClass = itemClass, Rarity = Rarity.Other, ParseFailed = true };
        }
    }

    private static Item ParseItem(string itemClass, List<string> lines)
    {
        var sections = Split(lines);
        var header = sections[0];

        if (header.Count < 3 || !header[1].StartsWith("Rarity: ", StringComparison.Ordinal))
            throw new InvalidDataException("No rarity or name line.");

        var rarity = header[1]["Rarity: ".Length..] switch
        {
            "Normal" => Rarity.Normal,
            "Magic" => Rarity.Magic,
            "Rare" => Rarity.Rare,
            "Unique" => Rarity.Unique,
            "Currency" => Rarity.Currency,
            _ => Rarity.Other,
        };

        string? name = null, baseType = null;
        var names = header.Skip(2).ToList();
        switch (rarity)
        {
            case Rarity.Rare or Rarity.Unique when names.Count >= 2:
                (name, baseType) = (names[0], names[1]);
                break;
            case Rarity.Magic:
                name = names[0]; // the base is inside the magic name
                break;
            default:
                baseType = names[0];
                break;
        }

        var item = new Builder();
        foreach (var section in sections.Skip(1))
            ReadSection(section, item);

        return new Item
        {
            ItemClass = itemClass,
            Rarity = rarity,
            Name = name,
            BaseType = baseType,
            ItemLevel = item.ItemLevel,
            Quality = item.Quality,
            Sockets = item.Sockets,
            StackSize = item.StackSize,
            Properties = item.Properties,
            Requirements = item.Requirements,
            Armour = item.Armour,
            Evasion = item.Evasion,
            EnergyShield = item.EnergyShield,
            PhysicalDamage = item.PhysicalDamage,
            ElementalDamage = item.ElementalDamage,
            ChaosDamage = item.ChaosDamage,
            AttacksPerSecond = item.AttacksPerSecond,
            Mods = item.Mods,
            Corrupted = item.Corrupted,
            Unidentified = item.Unidentified,
            UnknownLines = item.Unknown,
        };
    }

    private static void ReadSection(List<string> section, Builder item)
    {
        Mod? header = null; // the last "{ ... Modifier ... }" line: kind, tier, affix, tags

        foreach (var line in section)
        {
            if (line.Length == 0) continue;

            if (line == "Corrupted") { item.Corrupted = true; continue; }
            if (line == "Unidentified") { item.Unidentified = true; continue; }

            if (line.StartsWith('{'))
            {
                header = ReadHeader(line, ++item.GroupCount);
                continue;
            }

            if (header is not null)
            {
                item.Mods.Add(header with { Text = RollRange.Replace(line, ""), Roll = Roll(line) });
                continue;
            }

            // "+18% to Fire Resistance (rune)": a mod from a socketed rune, without a header line
            if (line.EndsWith(RuneTag, StringComparison.Ordinal))
            {
                item.Mods.Add(new Mod(line[..^RuneTag.Length], ModKind.Rune));
                continue;
            }

            if (line.StartsWith("Requires: ", StringComparison.Ordinal))
            {
                item.Requirements = ReadRequirements(line);
                continue;
            }

            var p = Property.Match(line);
            if (p.Success)
            {
                ReadProperty(p.Groups[1].Value, ValueTag.Replace(p.Groups[2].Value, "").Trim(), item);
                continue;
            }

            item.Unknown.Add(line);
        }
    }

    private static void ReadProperty(string key, string value, Builder item)
    {
        item.Properties.TryAdd(key, value);
        switch (key)
        {
            case "Item Level": item.ItemLevel = Int(value); break;
            case "Quality":
                var q = QualityRx.Match(value);
                if (!q.Success) throw new FormatException($"Bad quality: {value}");
                item.Quality = Int(q.Groups[1].Value);
                break;
            case "Stack Size": item.StackSize = Int(value.Split('/')[0].Replace(",", "").Replace(".", "")); break;
            case "Sockets": item.Sockets = value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length; break;
            // A rune lists its effect per slot: "Armour: 18% increased Armour, ...". That is not a defence value.
            case "Armour" when IsNumber(value): item.Armour = Int(value); break;
            case "Evasion Rating" when IsNumber(value): item.Evasion = Int(value); break;
            case "Energy Shield" when IsNumber(value): item.EnergyShield = Int(value); break;
            case "Attacks per Second": item.AttacksPerSecond = double.Parse(value, NumberStyles.Float, Inv); break;
            case "Physical Damage":
                var m = DamageRangeRx.Match(value);
                if (!m.Success) throw new FormatException($"Bad damage: {value}");
                item.PhysicalDamage = new DamageRange(Int(m.Groups[1].Value), Int(m.Groups[2].Value));
                break;
            // "Fire Damage: 15-29", "Elemental Damage: 19-30, 3-21" (the "(cold)" tags are removed before)
            case "Elemental Damage" or "Fire Damage" or "Cold Damage" or "Lightning Damage":
                foreach (var part in value.Split(',', StringSplitOptions.TrimEntries))
                {
                    var e = DamageRangeRx.Match(part);
                    if (!e.Success) throw new FormatException($"Bad damage: {value}");
                    item.ElementalDamage.Add(new DamageRange(Int(e.Groups[1].Value), Int(e.Groups[2].Value)));
                }
                break;
            // No real sample has chaos damage yet. A value in another format is ignored, not an error.
            case "Chaos Damage" when DamageRangeRx.Match(value) is { Success: true } c:
                item.ChaosDamage = new DamageRange(Int(c.Groups[1].Value), Int(c.Groups[2].Value));
                break;
            // Other properties (crit chance, ...) are known but not used.
        }
    }

    private static bool IsNumber(string value) => value.Length > 0 && value.All(char.IsAsciiDigit);

    private static Requirements ReadRequirements(string line)
    {
        // "Requires: Level 65, 121 (unmet) Str"
        var clean = ValueTag.Replace(line, "");
        int? level = LevelRx.Match(clean) is { Success: true } lm ? Int(lm.Groups[1].Value) : null;
        int? str = null, dex = null, intel = null;
        foreach (Match a in AttributeRx.Matches(clean))
        {
            var v = Int(a.Groups[1].Value);
            switch (a.Groups[2].Value)
            {
                case "Str": str = v; break;
                case "Dex": dex = v; break;
                case "Int": intel = v; break;
            }
        }
        return new Requirements(level, str, dex, intel);
    }

    /// <summary>
    /// The place of the values in their ranges, 0 (lowest) to 100 (highest). A line with two values,
    /// for example "Adds 10(8-12) to 20(14-21)", gives the average. A higher number is always the higher roll.
    /// </summary>
    public static int? Roll(string line)
    {
        var parts = new List<double>();
        foreach (Match m in RolledValue.Matches(line))
        {
            var v = double.Parse(m.Groups[1].Value, Inv);
            var a = double.Parse(m.Groups[2].Value, Inv);
            var b = double.Parse(m.Groups[3].Value, Inv);
            var (lo, hi) = (Math.Min(a, b), Math.Max(a, b));
            parts.Add(hi == lo ? 1 : Math.Clamp((v - lo) / (hi - lo), 0, 1));
        }
        return parts.Count == 0 ? null : (int)Math.Round(parts.Average() * 100);
    }

    private static Mod ReadHeader(string line, int group)
    {
        var m = HeaderRx.Match(line);
        if (!m.Success) return new Mod("", ModKind.Explicit, Group: group); // unknown header: lines still count as mods

        var kind = m.Groups["kind"].Value switch
        {
            var k when k.StartsWith("Implicit", StringComparison.Ordinal) => ModKind.Implicit,
            var k when k.StartsWith("Rune", StringComparison.Ordinal) => ModKind.Rune,
            var k when k.StartsWith("Enchant", StringComparison.Ordinal) => ModKind.Enchant,
            _ => ModKind.Explicit,
        };
        int? tier = m.Groups["tier"].Success ? Int(m.Groups["tier"].Value) : null;
        string? affix = m.Groups["affix"].Success ? m.Groups["affix"].Value : null;
        return new Mod("", kind, tier, affix, m.Groups["tags"].Value, group);
    }

    private static List<List<string>> Split(List<string> lines)
    {
        var sections = new List<List<string>> { new() };
        foreach (var line in lines)
        {
            if (line == Separator) sections.Add([]);
            else sections[^1].Add(line);
        }
        return sections;
    }

    private static int Int(string s) => int.Parse(s, NumberStyles.Integer, Inv);

    private sealed class Builder
    {
        public int? ItemLevel, Armour, Evasion, EnergyShield;
        public int Quality, Sockets, GroupCount;
        public int? StackSize;
        public Dictionary<string, string> Properties { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<DamageRange> ElementalDamage { get; } = [];
        public DamageRange? ChaosDamage;
        public DamageRange? PhysicalDamage;
        public double? AttacksPerSecond;
        public Requirements? Requirements;
        public bool Corrupted, Unidentified;
        public List<Mod> Mods { get; } = [];
        public List<string> Unknown { get; } = [];
    }
}
