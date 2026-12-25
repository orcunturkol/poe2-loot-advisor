using System.Text.Json;
using LootAdvisor.Core;
using LootAdvisor.Core.Pricing;

namespace LootAdvisor.Tests;

public class UpgradeTests
{
    private static Item Fixture(string name) =>
        ItemParser.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".txt")))!;

    private static Rules ShippedRules() => Rules.Load(Path.Combine(AppContext.BaseDirectory, "rules.json"));

    [Fact]
    public void Shipped_rules_start_at_level_76_assassin()
    {
        var u = ShippedRules().Upgrade;
        Assert.Equal((76, "Assassin", 20, 3), (u.CharacterLevel, u.Ascendancy, u.MinGainPercent, u.Listings));
    }

    [Fact]
    public void Old_rules_without_upgrade_section_use_the_defaults()
    {
        var shipped = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "rules.json"));
        var old = shipped[..shipped.IndexOf("// Upgrade mode", StringComparison.Ordinal)].TrimEnd().TrimEnd(',') + "\n}";
        Assert.Equal(76, Rules.Parse(old).Upgrade.CharacterLevel);
    }

    [Fact]
    public void Dagger_upgrade_wants_20_percent_more_physical_dps_up_to_the_level()
    {
        var q = UpgradeSearch.Build(Fixture("rare-dagger-physical"), 76, new UpgradeRules(), "securable")!;
        var f = q.Body["query"]!["filters"]!;
        Assert.Equal("weapon.dagger", (string?)f["type_filters"]!["filters"]!["category"]!["option"]);
        Assert.Equal(76, (int)f["req_filters"]!["filters"]!["lvl"]!["max"]!);
        Assert.Equal(163, (int)f["equipment_filters"]!["filters"]!["pdps"]!["min"]!); // 135.2 × 1.2 = 162.2
        Assert.Equal(["pDPS 163+"], q.Wanted);
    }

    [Fact]
    public void Gloves_upgrade_wants_more_life_resistance_and_defences()
    {
        var item = Fixture("rare-gloves-quality-socket");
        var q = UpgradeSearch.Build(item, 76, new UpgradeRules(), "securable")!;
        var stats = q.Body["query"]!["stats"]![0]!["filters"]!.AsArray().Select(s => (string?)s!["id"]).ToList();
        Assert.Contains("pseudo.pseudo_total_life", stats);
        Assert.Contains("pseudo.pseudo_total_elemental_resistance", stats);
        Assert.Equal("armour.gloves", (string?)q.Body["query"]!["filters"]!["type_filters"]!["filters"]!["category"]!["option"]);
        Assert.Contains(q.Wanted, w => w.EndsWith(" life", StringComparison.Ordinal));
    }

    [Fact]
    public void Item_without_trade_category_has_no_upgrade_search()
    {
        Assert.Null(UpgradeSearch.Build(Fixture("magic-life-flask"), 76, new UpgradeRules(), "securable"));
        Assert.Null(UpgradeSearch.Build(Fixture("currency-shard"), 76, new UpgradeRules(), "securable"));
    }

    [Fact]
    public void Result_text_says_keep_when_nothing_is_listed()
    {
        Assert.Equal("No upgrade listed: keep your item", UpgradeSearch.ResultText(new PriceResult(0, [])));
        Assert.Equal("Upgrade: Cheapest 2: 2-5 exalted (31 listed)",
            UpgradeSearch.ResultText(new PriceResult(31, [new(2, "exalted"), new(5, "exalted")])));
    }

    [Theory]
    [InlineData("\"characterLevel\": 0")]
    [InlineData("\"minGainPercent\": 0")]
    [InlineData("\"listings\": 11")]
    public void Bad_upgrade_values_are_rejected(string bad)
    {
        var shipped = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "rules.json"));
        var key = bad[..bad.IndexOf(':')];
        var start = shipped.IndexOf(key, shipped.IndexOf("\"upgrade\"", StringComparison.Ordinal), StringComparison.Ordinal);
        var end = shipped.IndexOfAny([',', '\n'], start);
        Assert.ThrowsAny<JsonException>(() => Rules.Parse(shipped[..start] + bad + shipped[end..]));
    }
}
