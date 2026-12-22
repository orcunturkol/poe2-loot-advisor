using System.Text.Json.Nodes;

namespace LootAdvisor.Core.Pricing;

/// <summary>
/// Builds a trade2 search from the stats that made the item good (the same rules as the card).
/// The values come from the item's own mods, without runes: a buyer can change runes.
/// </summary>
public static class TradeQueryBuilder
{
    public static JsonObject Build(Item item, Rules rules, StatCatalog? catalog)
    {
        var m = rules.Market;
        var p = rules.Price.MinRollPercent / 100.0;
        int Min(double v) => (int)Math.Floor(v * p);

        var ownMods = item.Mods.Where(x => x.Kind != ModKind.Rune).ToList();
        var stats = ItemStats.From(ownMods);
        var filters = new JsonArray();
        void Stat(string id, double value) =>
            filters.Add(new JsonObject { ["id"] = id, ["value"] = new JsonObject { ["min"] = Min(value) } });

        if (stats.Life >= Rules.ForClass(m.MinLife, item.ItemClass)) Stat("pseudo.pseudo_total_life", stats.Life);

        var elements = stats.Resistances.Where(r => r.Value >= m.MinResistance).ToList();
        foreach (var (element, value) in elements)
            Stat($"pseudo.pseudo_total_{element.ToString().ToLowerInvariant()}_resistance", value);
        if (elements.Count == 0 && stats.TotalResistance >= m.MinTotalResistance)
            Stat("pseudo.pseudo_total_elemental_resistance", stats.TotalResistance);

        if (IsBoots(item) && stats.MovementSpeed >= m.MinBootsMovementSpeed)
            Stat("pseudo.pseudo_increased_movement_speed", stats.MovementSpeed);

        if (catalog is not null)
        {
            var preferLocal = item.AttacksPerSecond is not null || item.Armour is not null
                              || item.Evasion is not null || item.EnergyShield is not null;

            var lines = RuleEngine.TierGroups(item with { Mods = ownMods }, m).SelectMany(g => g).ToList();
            if (stats.Spirit >= m.MinSpirit)
                lines.AddRange(ownMods.Where(x => ItemStats.From([x]).Spirit > 0));

            foreach (var line in lines)
            {
                // A mod with no single matching stat is left out of the search.
                if (catalog.FindExplicit(line.Text, preferLocal) is { } id && StatCatalog.ModValue(line.Text) is { } v)
                    Stat(id, v);
            }
        }

        var equipment = new JsonObject();
        if (item.PhysicalDps is { } pdps && pdps >= m.MinWeaponPhysicalDps) equipment["pdps"] = Range(Min(pdps));
        else if (item.TotalDps is { } dps && dps >= Rules.ForClass(m.MinWeaponDps, item.ItemClass)) equipment["dps"] = Range(Min(dps));

        var defence = m.Defence.GetValueOrDefault(item.ItemClass);
        var alone = m.DefenceAlone.GetValueOrDefault(item.ItemClass);
        if (Reached(item.Armour, defence?.Armour, alone?.Armour)) equipment["ar"] = Range(Min(item.Armour!.Value));
        if (Reached(item.Evasion, defence?.Evasion, alone?.Evasion)) equipment["ev"] = Range(Min(item.Evasion!.Value));
        if (Reached(item.EnergyShield, defence?.EnergyShield, alone?.EnergyShield)) equipment["es"] = Range(Min(item.EnergyShield!.Value));

        var query = new JsonObject
        {
            ["status"] = new JsonObject { ["option"] = rules.Price.Status },
            ["stats"] = new JsonArray { new JsonObject { ["type"] = "and", ["filters"] = filters } },
            ["filters"] = new JsonObject
            {
                ["type_filters"] = new JsonObject
                {
                    ["filters"] = new JsonObject { ["rarity"] = new JsonObject { ["option"] = "nonunique" } },
                },
            },
        };
        if (item.BaseType is { } baseType) query["type"] = baseType;
        if (equipment.Count > 0)
            query["filters"]!["equipment_filters"] = new JsonObject { ["filters"] = equipment };

        return new JsonObject
        {
            ["query"] = query,
            ["sort"] = new JsonObject { ["price"] = "asc" },
        };
    }

    /// <summary>A search for a unique by name and base, cheapest first.</summary>
    public static JsonObject BuildUnique(Item item, Rules rules) => new()
    {
        ["query"] = new JsonObject
        {
            ["status"] = new JsonObject { ["option"] = rules.Price.Status },
            ["name"] = item.Name,
            ["type"] = item.BaseType,
            ["filters"] = new JsonObject
            {
                ["type_filters"] = new JsonObject
                {
                    ["filters"] = new JsonObject { ["rarity"] = new JsonObject { ["option"] = "unique" } },
                },
            },
        },
        ["sort"] = new JsonObject { ["price"] = "asc" },
    };

    private static JsonObject Range(int min) => new() { ["min"] = min };

    private static bool Reached(int? value, int? threshold, int? aloneThreshold) =>
        value is { } v && ((threshold is { } t && v >= t) || (aloneThreshold is { } a && v >= a));

    private static bool IsBoots(Item item) =>
        string.Equals(item.ItemClass, "Boots", StringComparison.OrdinalIgnoreCase);
}
