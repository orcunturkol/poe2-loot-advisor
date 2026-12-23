using LootAdvisor.Core;

namespace LootAdvisor.Tests;

public class RuleEngineTests
{
    // Fixed values, so tuning the real rules.json does not break these tests.
    private static Rules TestRules(bool preferRegal = false, bool countRunes = true) => Rules.Parse($$"""
        {
          "overlaySeconds": 4,
          "preferRegalShards": {{(preferRegal ? "true" : "false")}},
          "market": {
            "minGoodStats": 3,
            "minLife": { "default": 80, "Boots": 70 },
            "minResistance": 30, "minTotalResistance": 60,
            "minSpirit": 40,
            "minBootsMovementSpeed": 25, "bootsComboMinTotalResistance": 40,
            "maxGoodTier": 2, "tierTags": [ "Damage", "Critical", "Speed" ],
            "countRuneMods": {{(countRunes ? "true" : "false")}},
            "minWeaponPhysicalDps": 170,
            "minWeaponDps": { "default": 200, "Bows": 300 },
            "defence": {
              "Body Armours": { "armour": 900, "evasion": 900, "energyShield": 300 },
              "Boots": { "armour": 300, "evasion": 300, "energyShield": null }
            },
            "defenceAlone": {
              "Helmets": { "armour": null, "evasion": null, "energyShield": 500 }
            }
          },
          "salvage": {
            "socketMaterial": "Artificer's Shard",
            "qualityMaterials": {
              "body armours": "Armourer's Scrap",
              "Two Hand Maces": "Blacksmith's Whetstone",
              "Wands": "Arcanist's Etcher"
            }
          },
          "craft": { "enabled": true, "minGoodStats": 1 },
          "price": { "enabled": false, "league": "L", "status": "securable", "minRollPercent": 85, "listings": 10 },
          "currency": { "exchangePrices": false, "tradePrices": false, "ninjaTypes": [], "tradeStatus": "online" }
        }
        """);

    private static Item Rare(string itemClass = "Body Armours", params string[] mods) => new()
    {
        ItemClass = itemClass,
        Rarity = Rarity.Rare,
        Mods = mods.Select(m => new Mod(m)).ToList(),
    };

    // ---- 1. CHECK MANUALLY ----

    [Fact]
    public void Unique_is_check_yourself()
    {
        var d = RuleEngine.Decide(Rare() with { Rarity = Rarity.Unique }, TestRules());
        Assert.Equal(Verdict.CheckYourself, d.Verdict);
        Assert.Equal(["unique"], d.Reasons);
    }

    [Fact]
    public void Unidentified_is_check_yourself_even_with_quality()
    {
        var d = RuleEngine.Decide(Rare() with { Unidentified = true, Quality = 20 }, TestRules());
        Assert.Equal(Verdict.CheckYourself, d.Verdict);
        Assert.Equal(["unidentified"], d.Reasons);
    }

    [Fact]
    public void Other_rarity_like_currency_is_check_yourself_not_sold()
    {
        var d = RuleEngine.Decide(Rare("Stackable Currency") with { Rarity = Rarity.Other }, TestRules());
        Assert.Equal(Verdict.CheckYourself, d.Verdict);
        Assert.Equal(["not equipment"], d.Reasons);
    }

    [Fact]
    public void Parse_failure_is_check_yourself()
    {
        var d = RuleEngine.Decide(Rare() with { ParseFailed = true }, TestRules());
        Assert.Equal(Verdict.CheckYourself, d.Verdict);
    }

    // ---- 2. MARKET ----

    [Fact]
    public void Rare_with_three_good_stats_goes_to_market_with_note()
    {
        var item = Rare("Body Armours",
            "+94 to maximum Life", "+38% to Lightning Resistance", "+33% to Cold Resistance");
        var d = RuleEngine.Decide(item, TestRules());

        Assert.Equal(Verdict.Market, d.Verdict);
        Assert.Equal(["+94 life", "38% lightning res", "33% cold res"], d.Reasons);
        Assert.Equal(RuleEngine.MarketNote, d.Note);
    }

    [Fact]
    public void Rare_with_two_good_stats_does_not_go_to_market()
    {
        var item = Rare("Body Armours", "+94 to maximum Life", "+38% to Lightning Resistance");
        Assert.Equal(Verdict.SellToVendor, RuleEngine.Decide(item, TestRules()).Verdict);
    }

    [Fact]
    public void Same_element_counts_once()
    {
        var item = Rare("Body Armours",
            "+94 to maximum Life", "+31% to Fire Resistance", "+20% to Fire Resistance (rune)");
        Assert.Equal(Verdict.SellToVendor, RuleEngine.Decide(item, TestRules()).Verdict);
    }

    [Fact]
    public void Resistances_from_several_mods_add_up_per_element()
    {
        var item = Rare("Body Armours",
            "+15% to Fire and Cold Resistances", "+16% to all Elemental Resistances", "+20% to Fire Resistance");
        // Fire 51, Cold 31, Lightning 16
        Assert.Equal(["51% fire res", "31% cold res"], RuleEngine.GoodStats(item, TestRules().Market));
    }

    [Fact]
    public void High_defence_for_class_counts_as_good_stat()
    {
        var item = Rare("Body Armours", "+94 to maximum Life", "+38% to Lightning Resistance")
            with { EnergyShield = 320 };
        var d = RuleEngine.Decide(item, TestRules());
        Assert.Equal(Verdict.Market, d.Verdict);
        Assert.Contains("320 ES", d.Reasons);
    }

    [Fact]
    public void Defence_below_threshold_or_disabled_does_not_count()
    {
        var low = Rare("Body Armours") with { Armour = 899 };
        Assert.Empty(RuleEngine.GoodStats(low, TestRules().Market));

        var disabled = Rare("Boots") with { EnergyShield = 999 };
        Assert.Empty(RuleEngine.GoodStats(disabled, TestRules().Market));

        var unknownClass = Rare("Rings") with { Armour = 5000 };
        Assert.Empty(RuleEngine.GoodStats(unknownClass, TestRules().Market));
    }

    [Fact]
    public void Boots_movement_speed_counts_as_good_stat()
    {
        var item = Rare("Boots", "30% increased Movement Speed", "+85 to maximum Life", "+30% to Fire Resistance");
        var d = RuleEngine.Decide(item, TestRules());
        Assert.Equal(Verdict.Market, d.Verdict);
        Assert.Contains("30% move speed", d.Reasons);
    }

    [Fact]
    public void Movement_speed_below_threshold_or_not_on_boots_does_not_count()
    {
        Assert.Empty(RuleEngine.GoodStats(Rare("Boots", "20% increased Movement Speed"), TestRules().Market));
        Assert.Empty(RuleEngine.GoodStats(Rare("Body Armours", "30% increased Movement Speed"), TestRules().Market));
    }

    [Fact]
    public void Rare_weapon_with_high_physical_dps_goes_to_market_alone()
    {
        var weapon = Rare("Two Hand Maces") with
        {
            PhysicalDamage = new DamageRange(100, 140), // avg 120
            AttacksPerSecond = 1.5,                     // 180 pDPS
            Quality = 20,
        };
        var d = RuleEngine.Decide(weapon, TestRules());
        Assert.Equal(Verdict.Market, d.Verdict);
        Assert.Equal(["pDPS 180"], d.Reasons);
    }

    [Fact]
    public void Rare_weapon_with_low_physical_dps_does_not_go_to_market()
    {
        var weapon = Rare("Two Hand Maces") with { PhysicalDamage = new(50, 60), AttacksPerSecond = 1.2 };
        Assert.Equal(Verdict.SellToVendor, RuleEngine.Decide(weapon, TestRules()).Verdict);
    }

    [Fact]
    public void Market_shows_three_reasons_at_most()
    {
        var item = Rare("Body Armours", "+94 to maximum Life", "+16% to all Elemental Resistances",
            "+20% to Fire and Cold Resistances", "+20% to Lightning Resistance") with { Armour = 1000 };
        var d = RuleEngine.Decide(item, TestRules());
        Assert.Equal(Verdict.Market, d.Verdict);
        Assert.Equal(3, d.Reasons.Count);
    }

    [Fact]
    public void Magic_item_with_good_stats_does_not_go_to_market()
    {
        var item = Rare("Body Armours", "+94 to maximum Life", "+38% to Lightning Resistance",
            "+33% to Cold Resistance") with { Rarity = Rarity.Magic };
        Assert.Equal(Verdict.SellToVendor, RuleEngine.Decide(item, TestRules()).Verdict);
    }

    // ---- 2. MARKET: v2 signals ----

    private static Mod Tiered(string text, int tier, string affix, string tags, int group, ModKind kind = ModKind.Explicit) =>
        new(text, kind, tier, affix, tags, group);

    private static Item RareWith(string itemClass, params Mod[] mods) =>
        new() { ItemClass = itemClass, Rarity = Rarity.Rare, Mods = mods };

    [Fact]
    public void Life_threshold_depends_on_item_class()
    {
        Assert.Equal(["+75 life"], RuleEngine.GoodStats(Rare("Boots", "+75 to maximum Life"), TestRules().Market));
        Assert.Empty(RuleEngine.GoodStats(Rare("Rings", "+75 to maximum Life"), TestRules().Market));
    }

    [Fact]
    public void Two_elements_at_30_give_two_stats_not_three()
    {
        var item = Rare("Rings", "+30% to Fire Resistance", "+30% to Cold Resistance");
        Assert.Equal(["30% fire res", "30% cold res"], RuleEngine.GoodStats(item, TestRules().Market));
    }

    [Fact]
    public void Total_resistance_counts_when_no_element_reaches_30()
    {
        var item = Rare("Rings", "+13% to all Elemental Resistances", "+25% to Lightning Resistance");
        // fire 13, cold 13, lightning 38 -> lightning counts, total does not
        Assert.Equal(["38% lightning res"], RuleEngine.GoodStats(item, TestRules().Market));

        var spread = Rare("Rings", "+22% to Fire Resistance", "+20% to Cold Resistance", "+20% to Lightning Resistance");
        Assert.Equal(["62% total res"], RuleEngine.GoodStats(spread, TestRules().Market));
    }

    [Fact]
    public void Spirit_counts_as_good_stat()
    {
        Assert.Equal(["+52 spirit"], RuleEngine.GoodStats(Rare("Body Armours", "+52 to Spirit"), TestRules().Market));
        Assert.Empty(RuleEngine.GoodStats(Rare("Amulets", "+15 to Spirit"), TestRules().Market));
    }

    [Fact]
    public void High_tier_mod_with_listed_tag_counts_once_per_group()
    {
        var item = RareWith("Gloves",
            Tiered("Adds 25 to 39 Fire damage to Attacks", 1, "Cremating", "Damage, Elemental, Fire, Attack", 1),
            Tiered("23% increased Attack Speed", 2, "of Infamy", "Attack, Speed", 2),
            Tiered("+12 to Armour", 2, "Fighter's", "Damage, Speed", 3),          // two lines, one group
            Tiered("17% increased Armour and Evasion", 2, "Fighter's", "Damage, Speed", 3));
        Assert.Equal(["T1 Cremating", "T2 of Infamy", "T2 Fighter's"], RuleEngine.GoodStats(item, TestRules().Market));
    }

    [Fact]
    public void Low_tier_unlisted_tag_implicit_and_rune_mods_do_not_count_as_tier()
    {
        var item = RareWith("Gloves",
            Tiered("20% increased Critical Hit Chance", 3, "of Disaster", "Critical", 1),   // tier 3
            Tiered("+19 to Intelligence", 1, "of the Augur", "Attribute", 2),            // tag not listed
            Tiered("30% increased Damage", 1, null!, "Damage", 3, ModKind.Implicit),       // implicit
            Tiered("30% increased Damage", 1, null!, "Damage", 4, ModKind.Rune));          // rune
        Assert.Empty(RuleEngine.GoodStats(item, TestRules().Market));
    }

    [Fact]
    public void Tier_mod_with_life_line_is_not_counted_twice()
    {
        var item = RareWith("Body Armours",
            Tiered("+162 to maximum Life", 1, "Fecund", "Life, Speed", 1),
            Tiered("26% increased Evasion and Energy Shield", 1, "Troubadour's", "Life, Damage", 2),
            Tiered("+90 to maximum Life", 1, "Troubadour's", "Life, Damage", 2));
        Assert.Equal(["+252 life (T1)"], RuleEngine.GoodStats(item, TestRules().Market));
    }

    [Fact]
    public void Rune_mods_are_ignored_when_count_rune_mods_is_false()
    {
        var item = RareWith("Rings",
            new Mod("+18% to Fire Resistance", ModKind.Rune),
            new Mod("+20% to Fire Resistance"));
        Assert.Empty(RuleEngine.GoodStats(item, TestRules(countRunes: false).Market));
        Assert.Equal(["38% fire res"], RuleEngine.GoodStats(item, TestRules(countRunes: true).Market));
    }

    [Fact]
    public void Total_dps_alone_sends_weapon_to_market_with_class_threshold()
    {
        var dagger = Rare("Daggers") with
        {
            PhysicalDamage = new(40, 60), ElementalDamage = [new(30, 50)], AttacksPerSecond = 1.5,
        };
        // (50 + 40) * 1.5 = 135 total: under 200
        Assert.Equal(Verdict.SellToVendor, RuleEngine.Decide(dagger, TestRules()).Verdict);

        var fast = dagger with { AttacksPerSecond = 2.3 }; // pDPS 115, total 207
        var d = RuleEngine.Decide(fast, TestRules());
        Assert.Equal(Verdict.Market, d.Verdict);
        Assert.Equal("DPS 207", d.Reasons[0]);

        var bow = fast with { ItemClass = "Bows" }; // 207 < 300 for bows
        Assert.Equal(Verdict.SellToVendor, RuleEngine.Decide(bow, TestRules()).Verdict);
    }

    [Fact]
    public void Helmet_with_high_energy_shield_goes_to_market_alone()
    {
        var helmet = Rare("Helmets") with { EnergyShield = 520 };
        var d = RuleEngine.Decide(helmet, TestRules());
        Assert.Equal(Verdict.Market, d.Verdict);
        Assert.Equal(["520 ES"], d.Reasons);
        Assert.Equal(Verdict.SellToVendor, RuleEngine.Decide(helmet with { EnergyShield = 499 }, TestRules()).Verdict);
    }

    [Fact]
    public void Boots_with_speed_and_resistance_go_to_market_alone()
    {
        var boots = Rare("Boots", "30% increased Movement Speed", "+23% to Cold Resistance", "+18% to Lightning Resistance");
        var d = RuleEngine.Decide(boots, TestRules());
        Assert.Equal(Verdict.Market, d.Verdict);
        Assert.Equal("30% speed + 41% res", d.Reasons[0]);

        var slow = Rare("Boots", "20% increased Movement Speed", "+23% to Cold Resistance", "+18% to Lightning Resistance");
        Assert.Equal(Verdict.SellToVendor, RuleEngine.Decide(slow, TestRules()).Verdict);
    }

    [Fact]
    public void Rare_without_mods_and_with_unknown_lines_is_check_yourself()
    {
        var item = Rare() with { UnknownLines = ["+94 to maximum Life"] };
        var d = RuleEngine.Decide(item, TestRules());
        Assert.Equal(Verdict.CheckYourself, d.Verdict);

        Assert.Equal(Verdict.SellToVendor, RuleEngine.Decide(Rare() with { Rarity = Rarity.Normal, UnknownLines = ["x"] }, TestRules()).Verdict);
    }

    // ---- Craft hint ----

    [Fact]
    public void Magic_item_with_one_great_stat_gets_craft_hint()
    {
        var d = RuleEngine.Decide(Rare("Rings", "+30% to Fire Resistance") with { Rarity = Rarity.Magic }, TestRules());
        Assert.Equal(Verdict.SellToVendor, d.Verdict);
        Assert.Equal("Try crafting: 30% fire res", d.CraftHint);
    }

    [Fact]
    public void Magic_item_with_high_tier_defence_mod_gets_craft_hint()
    {
        var item = RareWith("Body Armours",
            Tiered("100% increased Evasion Rating", 1, "Phantasm's", "Evasion, Speed", 1)) with { Rarity = Rarity.Magic };
        Assert.Equal("Try crafting: T1 Phantasm's", RuleEngine.Decide(item, TestRules()).CraftHint);
    }

    [Fact]
    public void No_craft_hint_without_good_stat_when_corrupted_on_market_or_on_full_rare()
    {
        Assert.Null(RuleEngine.Decide(Rare("Rings", "+20% to Fire Resistance") with { Rarity = Rarity.Magic }, TestRules()).CraftHint);
        Assert.Null(RuleEngine.Decide(Rare("Rings", "+30% to Fire Resistance") with { Rarity = Rarity.Magic, Corrupted = true }, TestRules()).CraftHint);

        var market = Rare("Body Armours", "+94 to maximum Life", "+38% to Lightning Resistance", "+33% to Cold Resistance");
        Assert.Null(RuleEngine.Decide(market, TestRules()).CraftHint);

        var full = RareWith("Rings", Enumerable.Range(1, 6)
            .Select(i => new Mod(i == 1 ? "+30% to Fire Resistance" : $"+{i} to Strength", Group: i)).ToArray());
        Assert.Null(RuleEngine.Decide(full, TestRules()).CraftHint);

        var open = RareWith("Rings", new Mod("+30% to Fire Resistance", Group: 1), new Mod("+5 to Strength", Group: 2));
        Assert.Equal("Try crafting: 30% fire res", RuleEngine.Decide(open, TestRules()).CraftHint);
    }

    // ---- 3. SALVAGE ----

    [Fact]
    public void Sockets_give_salvage_with_artificers_shard()
    {
        var d = RuleEngine.Decide(Rare() with { Sockets = 2 }, TestRules());
        Assert.Equal(Verdict.Salvage, d.Verdict);
        Assert.Equal(["2 sockets → Artificer's Shard"], d.Reasons);
    }

    [Theory]
    [InlineData("Body Armours", "Armourer's Scrap")]
    [InlineData("Two Hand Maces", "Blacksmith's Whetstone")]
    [InlineData("wands", "Arcanist's Etcher")]
    public void Quality_gives_salvage_with_material_for_class(string itemClass, string material)
    {
        var d = RuleEngine.Decide(Rare(itemClass) with { Rarity = Rarity.Normal, Quality = 12 }, TestRules());
        Assert.Equal(Verdict.Salvage, d.Verdict);
        Assert.Equal([$"12% quality → {material}"], d.Reasons);
    }

    [Fact]
    public void Quality_on_unmapped_class_does_not_salvage()
    {
        var d = RuleEngine.Decide(Rare("Rings") with { Rarity = Rarity.Magic, Quality = 10 }, TestRules());
        Assert.Equal(Verdict.SellToVendor, d.Verdict);
    }

    [Fact]
    public void Sockets_and_quality_give_both_reasons()
    {
        var d = RuleEngine.Decide(Rare() with { Sockets = 1, Quality = 20 }, TestRules());
        Assert.Equal(["1 socket → Artificer's Shard", "20% quality → Armourer's Scrap"], d.Reasons);
    }

    [Fact]
    public void Good_stats_win_over_quality()
    {
        var item = Rare("Body Armours", "+94 to maximum Life", "+38% to Lightning Resistance",
            "+33% to Cold Resistance") with { Quality = 20, Sockets = 2 };
        Assert.Equal(Verdict.Market, RuleEngine.Decide(item, TestRules()).Verdict);
    }

    [Fact]
    public void Salvage_wins_over_disenchant()
    {
        var d = RuleEngine.Decide(Rare() with { Quality = 10 }, TestRules(preferRegal: true));
        Assert.Equal(Verdict.Salvage, d.Verdict);
    }

    // ---- 4. DISENCHANT ----

    [Fact]
    public void Rare_with_prefer_regal_is_disenchant()
    {
        var d = RuleEngine.Decide(Rare(), TestRules(preferRegal: true));
        Assert.Equal(Verdict.Disenchant, d.Verdict);
        Assert.Equal(["Regal Shard"], d.Reasons);
    }

    [Fact]
    public void Magic_with_prefer_regal_is_not_disenchant()
    {
        var d = RuleEngine.Decide(Rare() with { Rarity = Rarity.Magic }, TestRules(preferRegal: true));
        Assert.Equal(Verdict.SellToVendor, d.Verdict);
    }

    // ---- 5. VENDOR ----

    [Theory]
    [InlineData(Rarity.Normal)]
    [InlineData(Rarity.Magic)]
    [InlineData(Rarity.Rare)]
    public void Plain_item_is_sold_to_vendor(Rarity rarity)
    {
        var d = RuleEngine.Decide(Rare() with { Rarity = rarity }, TestRules());
        Assert.Equal(Verdict.SellToVendor, d.Verdict);
        Assert.Equal(["gold"], d.Reasons);
    }
}
