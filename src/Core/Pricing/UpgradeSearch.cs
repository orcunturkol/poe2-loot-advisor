using System.Text.Json.Nodes;

namespace LootAdvisor.Core.Pricing;

/// <summary>A trade2 search for an upgrade, and the card lines that explain it.</summary>
public sealed record UpgradeQuery(JsonObject Body, IReadOnlyList<string> Wanted);

/// <summary>
/// Finds items of the same class that your character can use (required level at or below your level)
/// and that are better in every main stat of your item by MinGainPercent.
/// Main stats: weapons use physical or total DPS; other equipment uses life, total elemental
/// resistance and its defences (armour, evasion, energy shield).
/// </summary>
public static class UpgradeSearch
{
    // Clipboard item class → trade category.
    private static readonly Dictionary<string, string> Categories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Claws"] = "weapon.claw", ["Daggers"] = "weapon.dagger", ["One Hand Swords"] = "weapon.onesword",
        ["One Hand Axes"] = "weapon.oneaxe", ["One Hand Maces"] = "weapon.onemace", ["Spears"] = "weapon.spear",
        ["Flails"] = "weapon.flail", ["Two Hand Swords"] = "weapon.twosword", ["Two Hand Axes"] = "weapon.twoaxe",
        ["Two Hand Maces"] = "weapon.twomace", ["Quarterstaves"] = "weapon.warstaff", ["Talismans"] = "weapon.talisman",
        ["Bows"] = "weapon.bow", ["Crossbows"] = "weapon.crossbow", ["Wands"] = "weapon.wand",
        ["Sceptres"] = "weapon.sceptre", ["Staves"] = "weapon.staff",
        ["Helmets"] = "armour.helmet", ["Body Armours"] = "armour.chest", ["Gloves"] = "armour.gloves",
        ["Boots"] = "armour.boots", ["Quivers"] = "armour.quiver", ["Shields"] = "armour.shield",
        ["Bucklers"] = "armour.buckler", ["Foci"] = "armour.focus",
        ["Amulets"] = "accessory.amulet", ["Belts"] = "accessory.belt", ["Rings"] = "accessory.ring",
    };

    /// <summary>Null when the item class has no trade category or the item has no main stat.</summary>
    public static UpgradeQuery? Build(Item item, int characterLevel, UpgradeRules upgrade, string status)
    {
        if (!Categories.TryGetValue(item.ItemClass, out var category)) return null;
        var gain = 1 + upgrade.MinGainPercent / 100.0;
        int Min(double v) => (int)Math.Ceiling(v * gain);

        var wanted = new List<string>();
        var equipment = new JsonObject();
        var stats = new JsonArray();

        if (item.TotalDps is { } dps)
        {
            // A mostly physical weapon is compared by physical DPS, other weapons by total DPS.
            if (item.PhysicalDps is { } pdps && pdps >= dps / 2)
            {
                equipment["pdps"] = Range(Min(pdps));
                wanted.Add($"pDPS {Min(pdps)}+");
            }
            else
            {
                equipment["dps"] = Range(Min(dps));
                wanted.Add($"DPS {Min(dps)}+");
            }
        }
        else
        {
            var s = ItemStats.From(item.Mods);
            if (s.Life > 0) { Stat(stats, "pseudo.pseudo_total_life", Min(s.Life)); wanted.Add($"+{Min(s.Life)} life"); }
            if (s.TotalResistance > 0)
            {
                Stat(stats, "pseudo.pseudo_total_elemental_resistance", Min(s.TotalResistance));
                wanted.Add($"{Min(s.TotalResistance)}% total res");
            }
            if (item.Armour is > 0 and var ar) { equipment["ar"] = Range(Min(ar)); wanted.Add($"{Min(ar)} armour"); }
            if (item.Evasion is > 0 and var ev) { equipment["ev"] = Range(Min(ev)); wanted.Add($"{Min(ev)} evasion"); }
            if (item.EnergyShield is > 0 and var es) { equipment["es"] = Range(Min(es)); wanted.Add($"{Min(es)} ES"); }
        }
        if (wanted.Count == 0) return null;

        var filters = new JsonObject
        {
            ["type_filters"] = new JsonObject
            {
                ["filters"] = new JsonObject { ["category"] = new JsonObject { ["option"] = category } },
            },
            ["req_filters"] = new JsonObject
            {
                ["filters"] = new JsonObject { ["lvl"] = new JsonObject { ["max"] = characterLevel } },
            },
        };
        if (equipment.Count > 0) filters["equipment_filters"] = new JsonObject { ["filters"] = equipment };

        var body = new JsonObject
        {
            ["query"] = new JsonObject
            {
                ["status"] = new JsonObject { ["option"] = status },
                ["stats"] = new JsonArray { new JsonObject { ["type"] = "and", ["filters"] = stats } },
                ["filters"] = filters,
            },
            ["sort"] = new JsonObject { ["price"] = "asc" },
        };
        return new UpgradeQuery(body, wanted);
    }

    /// <summary>The card lines: your item, then what the search wants.</summary>
    public static List<string> Reasons(Item item, UpgradeQuery query, int characterLevel)
    {
        var level = item.Requirements?.Level is { } l ? $"needs level {l}" : "no level requirement";
        return
        [
            $"Your item {level}",
            $"Looking for: {string.Join(", ", query.Wanted)}",
            $"Level {characterLevel} or lower",
        ];
    }

    /// <summary>"Upgrade: Cheapest 3: 2-5 exalted (31 listed)" or "No upgrade listed: keep your item".</summary>
    public static string ResultText(PriceResult r)
    {
        if (r.Problem is not null) return $"Upgrade: {r.Problem}";
        if (r.Total == 0 || r.Prices.Count == 0) return "No upgrade listed: keep your item";
        return $"Upgrade: {PriceText.Format(r)}";
    }

    private static void Stat(JsonArray stats, string id, int min) =>
        stats.Add(new JsonObject { ["id"] = id, ["value"] = new JsonObject { ["min"] = min } });

    private static JsonObject Range(int min) => new() { ["min"] = min };
}
