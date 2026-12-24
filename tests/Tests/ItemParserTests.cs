using LootAdvisor.Core;

namespace LootAdvisor.Tests;

public class ItemParserTests
{
    private static Item Fixture(string name)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".txt"));
        return ItemParser.Parse(text) ?? throw new Xunit.Sdk.XunitException($"{name} parsed to null");
    }

    private static List<(string, ModKind)> TextKinds(Item item) => item.Mods.Select(m => (m.Text, m.Kind)).ToList();

    private static List<string> Texts(Item item) => item.Mods.Select(m => m.Text).ToList();

    private static Rules ShippedRules() => Rules.Load(Path.Combine(AppContext.BaseDirectory, "rules.json"));

    [Fact]
    public void Magic_body_armour_with_evasion_and_es()
    {
        var item = Fixture("magic-body-evasion-es");

        Assert.Equal("Body Armours", item.ItemClass);
        Assert.Equal(Rarity.Magic, item.Rarity);
        Assert.Equal("Evanescent Rambler Jacket of the Pupil", item.Name);
        Assert.Null(item.BaseType);
        Assert.Equal(436, item.Evasion);
        Assert.Equal(134, item.EnergyShield);
        Assert.Null(item.Armour);
        Assert.Equal(new Requirements(70, null, 67, 67), item.Requirements);
        Assert.Equal(71, item.ItemLevel);
        Assert.Equal(
            [
                ("+8% to Chaos Resistance", ModKind.Implicit),
                ("76% increased Evasion and Energy Shield", ModKind.Explicit),
                ("+5 to Intelligence", ModKind.Explicit),
            ],
            TextKinds(item));
        Assert.False(item.Corrupted);
        Assert.False(item.Unidentified);
        Assert.Empty(item.UnknownLines);
    }

    [Fact]
    public void Rare_body_armour_with_hybrid_mods()
    {
        var item = Fixture("rare-body-armour-evasion");

        Assert.Equal(Rarity.Rare, item.Rarity);
        Assert.Equal("Doom Curtain", item.Name);
        Assert.Equal("Heroic Armour", item.BaseType);
        Assert.Equal(351, item.Armour);
        Assert.Equal(319, item.Evasion);
        Assert.Equal(new Requirements(61, 62, 62, null), item.Requirements);
        Assert.Equal(69, item.ItemLevel);
        Assert.Equal(10, item.Mods.Count); // one implicit, nine explicit lines (one prefix has three)
        Assert.Equal(("Banner Skills have 12% increased Aura Magnitudes", ModKind.Implicit), TextKinds(item)[0]);
        Assert.Contains("+8% to Lightning Resistance", Texts(item));
        Assert.Empty(item.UnknownLines);
    }

    [Fact]
    public void Unmet_requirement_and_two_ranges_in_one_line()
    {
        var item = Fixture("rare-body-armour-unmet");

        Assert.Equal("Eagle Wrap", item.Name);
        Assert.Equal("Soldier Cuirass", item.BaseType);
        Assert.Equal(760, item.Armour);
        Assert.Equal(new Requirements(65, 121, null, null), item.Requirements);
        Assert.Contains("1 to 4 Physical Thorns damage", Texts(item));
        Assert.Contains("+34% of Armour also applies to Elemental Damage", Texts(item));
        Assert.DoesNotContain(item.Mods, m => m.Kind == ModKind.Implicit);
    }

    [Fact]
    public void Magic_body_armour_with_life_and_implicit_resistance()
    {
        var item = Fixture("magic-body-life");

        Assert.Equal(273, item.Armour);
        Assert.Equal(248, item.Evasion);
        Assert.Contains("27.8 Life Regeneration per second", Texts(item));

        var stats = ItemStats.From(item.Mods);
        Assert.Equal(101, stats.Life);
        Assert.Equal(24, stats.Resistances[Element.Cold]);
    }

    [Fact]
    public void Rare_weapon_with_damage_and_aps()
    {
        var item = Fixture("rare-one-hand-mace");

        Assert.Equal("One Hand Maces", item.ItemClass);
        Assert.Equal("Wrath Brand", item.Name);
        Assert.Equal("Lumen Mace", item.BaseType);
        Assert.Equal(new DamageRange(37, 62), item.PhysicalDamage);
        Assert.Equal(1.45, item.AttacksPerSecond);
        Assert.Equal(71.775, item.PhysicalDps!.Value, precision: 6);
        Assert.Equal(new Requirements(54, 96, null, null), item.Requirements);
        Assert.Contains("Adds 15 to 29 Fire Damage", Texts(item));
        Assert.Empty(item.UnknownLines);
    }

    [Fact]
    public void Rune_line_socket_and_no_quality()
    {
        var item = Fixture("rare-boots-rune-socket");

        Assert.Equal("Boots", item.ItemClass);
        Assert.Equal(1, item.Sockets);
        Assert.Equal(0, item.Quality);
        Assert.Contains(("+18% to Lightning Resistance", ModKind.Rune), TextKinds(item));
        Assert.Contains("30% increased Movement Speed", Texts(item));
        Assert.Empty(item.UnknownLines);

        var stats = ItemStats.From(item.Mods);
        Assert.Equal(30, stats.MovementSpeed);
        Assert.Equal(18, stats.Resistances[Element.Lightning]);
    }

    [Fact]
    public void Quality_and_socket()
    {
        var item = Fixture("rare-gloves-quality-socket");
        Assert.Equal(20, item.Quality);
        Assert.Equal(1, item.Sockets);
        Assert.Equal(205, item.Evasion);
        Assert.Equal(63, item.EnergyShield);
        Assert.Empty(item.UnknownLines);
        Assert.Equal(56, ItemStats.From(item.Mods).Resistances[Element.Lightning]); // 38 + 18 from the rune
    }

    [Fact]
    public void Two_sockets_and_two_rune_lines()
    {
        var item = Fixture("rare-body-two-sockets");
        Assert.Equal(2, item.Sockets);
        Assert.Equal(20, item.Quality);
        Assert.Equal(2, item.Mods.Count(m => m.Kind == ModKind.Rune));
        Assert.Empty(item.UnknownLines);
    }

    [Fact]
    public void Weapon_with_quality_socket_and_augmented_aps()
    {
        var item = Fixture("rare-dagger-elemental");
        Assert.Equal("Daggers", item.ItemClass);
        Assert.Equal(new DamageRange(13, 69), item.PhysicalDamage);
        Assert.Equal(2.09, item.AttacksPerSecond);
        Assert.Equal(20, item.Quality);
        Assert.Contains(("18% increased Physical Damage", ModKind.Rune), TextKinds(item));
        Assert.Empty(item.UnknownLines);
    }

    [Fact]
    public void Augmented_requirement_values()
    {
        var item = Fixture("rare-dagger-physical");
        Assert.Equal(new Requirements(58, null, 46, 32), item.Requirements);
    }

    [Theory]
    [InlineData("rare-ring-life", "Rings")]
    [InlineData("rare-ring-all-res", "Rings")]
    [InlineData("rare-amulet", "Amulets")]
    [InlineData("rare-belt", "Belts")]
    public void Jewellery_parses_without_unknown_lines(string name, string itemClass)
    {
        var item = Fixture(name);
        Assert.Equal(itemClass, item.ItemClass);
        Assert.Equal(Rarity.Rare, item.Rarity);
        Assert.Empty(item.UnknownLines);
        Assert.NotEmpty(item.Mods);
    }

    [Theory]
    [InlineData("magic-life-flask")]
    [InlineData("magic-charm")]
    public void Flask_and_charm_keep_their_text_as_unknown_and_do_not_fail(string name)
    {
        var item = Fixture(name);
        Assert.False(item.ParseFailed);
        Assert.Equal(Rarity.Magic, item.Rarity);
        Assert.NotEmpty(item.UnknownLines);
    }

    [Fact]
    public void Currency_has_currency_rarity_stack_size_and_currency_verdict()
    {
        var item = Fixture("currency-shard");
        Assert.Equal(Rarity.Currency, item.Rarity);
        Assert.Equal("Artificer's Shard", item.BaseType);
        Assert.Equal(1, item.StackSize);
        Assert.Equal(Verdict.Currency, RuleEngine.Decide(item, ShippedRules()).Verdict);
    }

    [Fact]
    public void Byte_order_mark_is_ignored()
    {
        var text = "\uFEFF" + File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "rare-belt.txt"));
        Assert.Equal("Belts", ItemParser.Parse(text)!.ItemClass);
    }

    [Theory]
    [InlineData("rare-gloves-quality-socket", Verdict.Market)]  // +85 life, 56 lightning, 33 cold
    [InlineData("rare-body-two-sockets", Verdict.Market)]       // with runes: +162 life, 47 fire, 43 cold
    [InlineData("rare-boots-rune-socket", Verdict.Market)]      // with the rune: 30% speed + 41 resistance
    [InlineData("rare-dagger-elemental", Verdict.Salvage)]      // 162 total DPS < 200; two T2 mods only
    [InlineData("rare-belt", Verdict.SellToVendor)]
    [InlineData("magic-boots-movement", Verdict.SellToVendor)]
    public void Inventory_samples_with_shipped_rules(string name, Verdict expected)
    {
        Assert.Equal(expected, RuleEngine.Decide(Fixture(name), ShippedRules()).Verdict);
    }

    [Fact]
    public void Rune_mods_decide_the_market_only_when_counted()
    {
        var item = Fixture("rare-body-two-sockets");
        var rules = ShippedRules();
        var withoutRunes = rules with { Market = rules.Market with { CountRuneMods = false } };
        Assert.Equal(Verdict.Salvage, RuleEngine.Decide(item, withoutRunes).Verdict);

        var d = RuleEngine.Decide(item, rules);
        Assert.Equal(Verdict.Market, d.Verdict);
        Assert.Equal(["+162 life (T4, 11%)", "47% fire res (T4, 75%)", "43% cold res (T5, 100%)"], d.Reasons);
    }

    [Fact]
    public void Header_gives_tier_affix_tags_and_one_group_for_hybrid_lines()
    {
        var item = Fixture("rare-body-armour-evasion");
        var fighters = item.Mods.Where(m => m.Affix == "Fighter's").ToList();
        Assert.Equal(3, fighters.Count);
        Assert.Single(fighters.Select(m => m.Group).Distinct());
        Assert.All(fighters, m => Assert.Equal(5, m.Tier));
        Assert.True(fighters[0].HasTag("Evasion"));

        var duchess = item.Mods.Single(m => m.Affix == "Duchess'");
        Assert.Equal(3, duchess.Tier);
        Assert.Equal("", duchess.Tags);

        var implicitMod = item.Mods.First();
        Assert.Equal(ModKind.Implicit, implicitMod.Kind);
        Assert.Null(implicitMod.Tier);
    }

    [Fact]
    public void Elemental_damage_in_both_formats_gives_total_dps()
    {
        var dagger = Fixture("rare-dagger-elemental");
        Assert.Equal([new DamageRange(19, 30), new DamageRange(3, 21)], dagger.ElementalDamage);
        Assert.Equal((41 + 24.5 + 12) * 2.09, dagger.TotalDps!.Value, precision: 6);

        var mace = Fixture("rare-one-hand-mace");
        Assert.Equal([new DamageRange(15, 29)], mace.ElementalDamage);
    }

    [Fact]
    public void Gloves_reasons_include_rune_resistance()
    {
        var d = RuleEngine.Decide(Fixture("rare-gloves-quality-socket"), ShippedRules());
        Assert.Equal(Verdict.Market, d.Verdict);
        Assert.Equal(["+85 life (T4, 26%)", "56% lightning res (T2, 50%)", "33% cold res (T3, 50%)"], d.Reasons);
    }

    [Theory]
    [InlineData("magic-body-evasion-es")]   // magic: never market
    [InlineData("magic-body-life")]         // magic with +101 life: still not market
    [InlineData("rare-body-armour-evasion")] // one resistance, defence under threshold
    [InlineData("rare-body-armour-unmet")]  // 760 armour is under 900
    [InlineData("rare-one-hand-mace")]      // 72 pDPS
    public void Samples_are_sold_to_vendor_with_shipped_rules(string name)
    {
        Assert.Equal(Verdict.SellToVendor, RuleEngine.Decide(Fixture(name), ShippedRules()).Verdict);
    }

    [Fact]
    public void Windows_line_endings_parse_the_same()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "rare-one-hand-mace.txt");
        var crlf = File.ReadAllText(path).Replace("\r\n", "\n").Replace("\n", "\r\n");
        var item = ItemParser.Parse(crlf)!;
        Assert.Equal(1.45, item.AttacksPerSecond);
        Assert.Empty(item.UnknownLines);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello world")]
    [InlineData("https://www.pathofexile.com")]
    [InlineData("Rarity: Rare\nItem Class: Boots")]
    public void Text_that_is_not_an_item_is_ignored(string text)
    {
        Assert.Null(ItemParser.Parse(text));
    }

    [Fact]
    public void Unknown_line_is_kept_and_does_not_fail()
    {
        var text = "Item Class: Boots\nRarity: Rare\nFoo Bar\nSome Boots\n--------\nA line nobody knows\n--------\nItem Level: 12";
        var item = ItemParser.Parse(text)!;
        Assert.False(item.ParseFailed);
        Assert.Equal(["A line nobody knows"], item.UnknownLines);
        Assert.Equal(12, item.ItemLevel);
    }

    [Theory]
    [InlineData("Item Class: Boots")]                                        // no rarity
    [InlineData("Item Class: Boots\nRarity: Rare")]                          // no name
    [InlineData("Item Class: Boots\nRarity: Rare\nA\nB\n--------\nItem Level: lots")] // bad number
    [InlineData("Item Class: Maces\nRarity: Rare\nA\nB\n--------\nPhysical Damage: 5 to 9")]
    public void Broken_item_is_parse_failed_and_check_yourself(string text)
    {
        var item = ItemParser.Parse(text)!;
        Assert.True(item.ParseFailed);
        Assert.Equal(Verdict.CheckYourself, RuleEngine.Decide(item, ShippedRules()).Verdict);
    }

    [Fact]
    public void Dagger_dps_line_has_physical_lightning_and_total()
    {
        var item = Fixture("rare-dagger-physical");
        // phys (34+125)/2 × 1.70 = 135.2, lightning (3+21)/2 × 1.70 = 20.4; quality is 20, so no Q20 value
        Assert.Equal("pDPS 135 · eDPS 20 · DPS 156", WeaponDps.Line(item));
    }

    [Fact]
    public void Mace_without_quality_shows_physical_dps_at_20_quality()
    {
        var item = Fixture("rare-one-hand-mace");
        // (37+62)/2 × 1.45 = 71.8; no local increased physical, so Q20 = 71.8 × 120 / 100 = 86.1
        Assert.Equal(86.13, WeaponDps.PhysicalDpsAtMaxQuality(item)!.Value, 2);
        Assert.EndsWith("Q20 pDPS 86", WeaponDps.Line(item));
    }

    [Fact]
    public void Q20_counts_local_increased_physical_and_skips_corrupted_items()
    {
        var item = new Item
        {
            ItemClass = "Daggers", Rarity = Rarity.Rare, Quality = 10,
            PhysicalDamage = new DamageRange(100, 100), AttacksPerSecond = 1,
            Mods = [new Mod("50% increased Physical Damage"), new Mod("10% increased Physical Damage", ModKind.Rune)],
        };
        // shown = base × 1.70, so Q20 = 100 × 1.80 / 1.70
        Assert.Equal(105.88, WeaponDps.PhysicalDpsAtMaxQuality(item)!.Value, 2);
        Assert.Null(WeaponDps.PhysicalDpsAtMaxQuality(item with { Corrupted = true }));
    }

    [Fact]
    public void Chaos_damage_counts_in_total_dps_and_a_strange_value_is_ignored()
    {
        var item = ItemParser.Parse("Item Class: Wands\nRarity: Rare\nA\nB\n--------\nChaos Damage: 10-30 (chaos)\nAttacks per Second: 1.50")!;
        Assert.Equal(30, item.ChaosDps!.Value, 2);
        Assert.Equal(30, item.TotalDps!.Value, 2);
        Assert.False(ItemParser.Parse("Item Class: Wands\nRarity: Rare\nA\nB\n--------\nChaos Damage: lots")!.ParseFailed);
    }

    [Fact]
    public void Armour_has_no_dps_line()
    {
        Assert.Null(RuleEngine.Decide(Fixture("rare-body-armour-evasion"), ShippedRules()).Dps);
    }
}
