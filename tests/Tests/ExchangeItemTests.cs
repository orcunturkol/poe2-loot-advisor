using LootAdvisor.Core;
using LootAdvisor.Core.Pricing;

namespace LootAdvisor.Tests;

/// <summary>
/// Uncut gems, waystones and uniques. No real clipboard sample exists yet for these items,
/// so the texts below are small and only use the shared format ("Key: value" lines).
/// </summary>
public class ExchangeItemTests
{
    private static Rules ShippedRules() => Rules.Load(Path.Combine(AppContext.BaseDirectory, "rules.json"));

    private static Item Parse(string text) => ItemParser.Parse(text.ReplaceLineEndings("\r\n"))!;

    private static Item Fixture(string name) =>
        ItemParser.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".txt")))!;

    [Fact]
    public void Uncut_gem_sample_is_a_currency_card_with_its_exchange_name()
    {
        var item = Fixture("uncut-skill-gem");
        Assert.Equal(Rarity.Currency, item.Rarity);
        Assert.Equal("Uncut Skill Gem (Level 15)", ExchangeNames.Candidates(item).First());
        Assert.Equal(Verdict.Currency, RuleEngine.Decide(item, ShippedRules()).Verdict);
    }

    [Fact]
    public void Rare_waystone_sample_is_not_market_and_has_its_exchange_name()
    {
        var item = Fixture("rare-waystone");
        Assert.False(item.ParseFailed);
        Assert.Equal("Waystone (Tier 5)", item.BaseType);
        Assert.Equal(5, item.Mods.Count);
        Assert.Contains("Waystone (Tier 5)", ExchangeNames.Candidates(item));
        Assert.NotEqual(Verdict.Market, RuleEngine.Decide(item, ShippedRules()).Verdict);
    }

    [Fact]
    public void Rune_effect_lines_are_not_defence_values()
    {
        var item = Fixture("currency-greater-iron-rune");
        Assert.False(item.ParseFailed);
        Assert.Null(item.Armour);
        Assert.Equal("Greater Iron Rune", item.BaseType);
        Assert.Equal(1, item.StackSize);
        Assert.Equal(Verdict.Currency, RuleEngine.Decide(item, ShippedRules()).Verdict);
    }

    [Theory]
    [InlineData("+85(80-99) to maximum Life", 26)]
    [InlineData("+47(47-72) to Accuracy Rating", 0)]
    [InlineData("30(30-20)% less effect of Curses on Monsters", 100)]
    [InlineData("Adds 10(8-12) to 20(14-21) Physical Damage", 68)]
    [InlineData("-10(-15--5)% to Chaos Resistance", 50)]
    [InlineData("+94 to maximum Life", null)]
    public void Roll_is_the_place_in_the_range(string line, int? roll) => Assert.Equal(roll, ItemParser.Roll(line));

    [Fact]
    public void Magic_waystone_finds_its_base_inside_the_name()
    {
        var item = Fixture("magic-waystone");
        Assert.Equal("Thunderous Waystone (Tier 11)", item.Name);
        Assert.Contains("Waystone (Tier 11)", ExchangeNames.Candidates(item));
    }

    [Fact]
    public void Parser_keeps_property_lines_without_value_tags()
    {
        var item = Parse("""
            Item Class: Uncut Skill Gems
            Rarity: Currency
            Uncut Skill Gem
            --------
            Level: 12 (augmented)
            """);
        Assert.Equal("12", item.Properties["Level"]);
    }

    [Fact]
    public void Uncut_gem_names_include_the_level()
    {
        var item = new Item { ItemClass = "Test", Rarity = Rarity.Currency, BaseType = "Uncut Support Gem", Properties = new Dictionary<string, string> { ["Level"] = "3" } };
        Assert.Equal(["Uncut Support Gem", "Uncut Support Gem (Level 3)"], ExchangeNames.Candidates(item));
    }

    [Fact]
    public void Waystone_names_include_the_tier()
    {
        var item = new Item { ItemClass = "Test", Rarity = Rarity.Normal, BaseType = "Waystone", Properties = new Dictionary<string, string> { ["Waystone Tier"] = "15" } };
        Assert.Contains("Waystone (Tier 15)", ExchangeNames.Candidates(item));
    }

    [Fact]
    public void Ninja_finds_an_uncut_gem_by_level()
    {
        const string json = """
            {"core":{"primary":"divine","rates":{"exalted":300}},
             "lines":[{"id":"uncut-skill-gem-12","primaryValue":0.01}],
             "items":[{"id":"uncut-skill-gem-12","name":"Uncut Skill Gem (Level 12)"}]}
            """;
        var snapshot = NinjaSnapshot.Parse([json]);
        var item = new Item { ItemClass = "Test", Rarity = Rarity.Currency, BaseType = "Uncut Skill Gem", Properties = new Dictionary<string, string> { ["Level"] = "12" } };
        Assert.Equal("Uncut Skill Gem (Level 12)", snapshot.FindFor(item)!.Name);
    }

    [Fact]
    public void Unique_query_searches_by_name_and_base_without_stats()
    {
        var item = new Item { ItemClass = "Test", Rarity = Rarity.Unique, Name = "Doom Curtain", BaseType = "Tournament Mail" };
        var query = TradeQueryBuilder.BuildUnique(item, ShippedRules());
        Assert.Equal("Doom Curtain", (string?)query["query"]!["name"]);
        Assert.Equal("Tournament Mail", (string?)query["query"]!["type"]);
        Assert.Equal("unique", (string?)query["query"]!["filters"]!["type_filters"]!["filters"]!["rarity"]!["option"]);
        Assert.Null(query["query"]!["stats"]);
        Assert.Equal("asc", (string?)query["sort"]!["price"]);
    }
}
