using System.Text.Json;

namespace LootAdvisor.Core;

/// <summary>The content of rules.json. All thresholds live in the file, not in code.</summary>
public sealed record Rules
{
    public const string DefaultKey = "default";

    public required double OverlaySeconds { get; init; }
    public required bool PreferRegalShards { get; init; }
    public required MarketRules Market { get; init; }
    public required SalvageRules Salvage { get; init; }
    public required CraftRules Craft { get; init; }
    public required PriceRules Price { get; init; }
    public required CurrencyRules Currency { get; init; }

    /// <summary>Optional: older rules.json files have no "upgrade" section, so the defaults apply.</summary>
    public UpgradeRules Upgrade { get; init; } = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static Rules Parse(string json)
    {
        var rules = JsonSerializer.Deserialize<Rules>(json, Options)
                    ?? throw new JsonException("rules.json is empty.");
        if (!(rules.OverlaySeconds >= 0))
            throw new JsonException("overlaySeconds must be 0 or more (0: the card stays until you click it).");
        if (rules.Price.MinRollPercent is <= 0 or > 100)
            throw new JsonException("price.minRollPercent must be between 1 and 100.");
        if (rules.Price.Listings is < 1 or > 10)
            throw new JsonException("price.listings must be between 1 and 10.");
        if (rules.Upgrade.CharacterLevel is < 1 or > 100)
            throw new JsonException("upgrade.characterLevel must be between 1 and 100.");
        if (rules.Upgrade.MinGainPercent is < 1 or > 500)
            throw new JsonException("upgrade.minGainPercent must be between 1 and 500.");
        if (rules.Upgrade.Listings is < 1 or > 10)
            throw new JsonException("upgrade.listings must be between 1 and 10.");

        var m = rules.Market;
        if (!m.MinLife.ContainsKey(DefaultKey) && !m.MinLife.ContainsKey("Default"))
            throw new JsonException("market.minLife needs a \"default\" entry.");
        if (!m.MinWeaponDps.ContainsKey(DefaultKey) && !m.MinWeaponDps.ContainsKey("Default"))
            throw new JsonException("market.minWeaponDps needs a \"default\" entry.");

        // Item class names compare without case.
        return rules with
        {
            Market = m with
            {
                MinLife = new(m.MinLife, StringComparer.OrdinalIgnoreCase),
                MinWeaponDps = new(m.MinWeaponDps, StringComparer.OrdinalIgnoreCase),
                Defence = new(m.Defence, StringComparer.OrdinalIgnoreCase),
                DefenceAlone = new(m.DefenceAlone, StringComparer.OrdinalIgnoreCase),
            },
            Salvage = rules.Salvage with
            {
                QualityMaterials = new(rules.Salvage.QualityMaterials, StringComparer.OrdinalIgnoreCase),
            },
        };
    }

    public static Rules Load(string path) => Parse(File.ReadAllText(path));

    /// <summary>The value for the item class, or the "default" value.</summary>
    public static T ForClass<T>(Dictionary<string, T> values, string itemClass) =>
        values.TryGetValue(itemClass, out var v) ? v : values[DefaultKey];
}

public sealed record MarketRules
{
    /// <summary>A rare item needs this many good stats to go to the market.</summary>
    public required int MinGoodStats { get; init; }

    /// <summary>Key: item class, or "default".</summary>
    public required Dictionary<string, int> MinLife { get; init; }

    /// <summary>Each element at or above this value is one good stat.</summary>
    public required int MinResistance { get; init; }

    /// <summary>Used only when no element reaches MinResistance: the total is then one good stat.</summary>
    public required int MinTotalResistance { get; init; }

    public required int MinSpirit { get; init; }
    public required int MinBootsMovementSpeed { get; init; }

    /// <summary>Boots with enough movement speed and this total resistance go to the market alone.</summary>
    public required int BootsComboMinTotalResistance { get; init; }

    /// <summary>An explicit mod with this tier or better (1 is best) and one of TierTags is one good stat.</summary>
    public required int MaxGoodTier { get; init; }
    public required List<string> TierTags { get; init; }

    /// <summary>false: mods from socketed runes do not count for the market.</summary>
    public required bool CountRuneMods { get; init; }

    /// <summary>A rare weapon with this physical DPS goes to the market alone.</summary>
    public required double MinWeaponPhysicalDps { get; init; }

    /// <summary>Total DPS (physical + elemental). Key: item class, or "default". Goes to the market alone.</summary>
    public required Dictionary<string, double> MinWeaponDps { get; init; }

    /// <summary>Key: item class. One value at or above its threshold is one good stat. Null disables a defence.</summary>
    public required Dictionary<string, DefenceThreshold> Defence { get; init; }

    /// <summary>Key: item class. One value at or above its threshold sends the item to the market alone.</summary>
    public required Dictionary<string, DefenceThreshold> DefenceAlone { get; init; }
}

public sealed record DefenceThreshold(int? Armour, int? Evasion, int? EnergyShield);

public sealed record SalvageRules
{
    public required string SocketMaterial { get; init; }

    /// <summary>Key: item class. Quality on a class that is not in this list does not cause SALVAGE.</summary>
    public required Dictionary<string, string> QualityMaterials { get; init; }
}

public sealed record CraftRules
{
    public required bool Enabled { get; init; }

    /// <summary>A normal, magic or rare item with this many good stats gets the craft hint.</summary>
    public required int MinGoodStats { get; init; }
}

public sealed record PriceRules
{
    /// <summary>true: the MARKET card asks the trade site for prices.</summary>
    public required bool Enabled { get; init; }
    public required string League { get; init; }

    /// <summary>Trade listing status, for example "securable" (instant buyout) or "online".</summary>
    public required string Status { get; init; }

    /// <summary>The search asks for this percent of the item's values, so similar items are found.</summary>
    public required int MinRollPercent { get; init; }

    /// <summary>How many of the cheapest listings to read (1-10).</summary>
    public required int Listings { get; init; }
}

public sealed record CurrencyRules
{
    /// <summary>true: currency cards show the poe.ninja exchange price (from the in-game Currency Exchange).</summary>
    public required bool ExchangePrices { get; init; }

    /// <summary>true: currency cards also show the cheapest bulk offers on the trade site.</summary>
    public required bool TradePrices { get; init; }

    /// <summary>poe.ninja categories to load, for example "Currency", "Runes", "Essences".</summary>
    public required List<string> NinjaTypes { get; init; }

    /// <summary>Bulk offer status: "online" or "any".</summary>
    public required string TradeStatus { get; init; }
}

/// <summary>The upgrade search: a better item that your character can use, cheapest first.</summary>
public sealed record UpgradeRules
{
    /// <summary>The start value. The tray menu changes the level without a change to this file.</summary>
    public int CharacterLevel { get; init; } = 76;

    /// <summary>Shown on the card. It does not change the search.</summary>
    public string Ascendancy { get; init; } = "Assassin";

    /// <summary>The main stats of the upgrade must be this much higher than your item.</summary>
    public int MinGainPercent { get; init; } = 20;

    public int Listings { get; init; } = 3;
}
