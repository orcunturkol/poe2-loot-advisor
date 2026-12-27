using LootAdvisor.Core.Pricing;

namespace LootAdvisor.Tests;

public class RecipeTests
{
    // The OCR lines of a real Runeshape Combinations screen (Windows OCR, en-US), plus other screen text.
    private static readonly string[] Screen =
    [
        "Runeshape Combinations", "6x Blacksmith's Whetstone", "6x Arcanist’s Etcher", "6x Armourer's Scrap",
        "4x Blacksmith's Whetstone", "4x Arcanist's Etcher", "4x Armourer's Scrap", "Level 76", "2x",
    ];

    private const string Ninja = """
        {"core":{"rates":{"exalted":300},"primary":"divine"},
         "lines":[
           {"id":"whetstone","primaryValue":0.001},
           {"id":"etcher","primaryValue":0.002},
           {"id":"scrap","primaryValue":0.0005}
         ],
         "items":[
           {"id":"whetstone","name":"Blacksmith's Whetstone"},
           {"id":"etcher","name":"Arcanist's Etcher"},
           {"id":"scrap","name":"Armourer's Scrap"}
         ]}
        """;

    [Fact]
    public void Parse_keeps_only_reward_lines_and_fixes_the_quote()
    {
        var rows = RecipeValues.Parse(Screen);
        Assert.Equal(6, rows.Count);
        Assert.Equal(new RecipeLine(6, "Arcanist's Etcher"), rows[1]);
    }

    [Fact]
    public void Lines_are_sorted_by_value_and_the_best_is_marked()
    {
        var lines = RecipeValues.Lines(RecipeValues.Parse(Screen), NinjaSnapshot.Parse([Ninja]));
        // etcher 0.002 div × 300 × 6 = 3.6 ex; whetstone 1.8 ex; scrap 0.9 ex
        Assert.Equal("6x Arcanist's Etcher: 3.6 ex  ← best", lines[0]);
        Assert.Equal("4x Arcanist's Etcher: 2.4 ex", lines[1]);
        Assert.Equal("4x Armourer's Scrap: 0.6 ex", lines[^1]);
    }

    [Fact]
    public void A_wrong_ocr_letter_still_finds_the_price_and_an_unknown_name_has_none()
    {
        var snapshot = NinjaSnapshot.Parse([Ninja]);
        Assert.Equal("Arcanist's Etcher", snapshot.FindClosest("Arcanlst's Etcher")!.Name);
        Assert.Null(snapshot.FindClosest("Ancient Rune of Power"));
        Assert.Equal("2x Ancient Rune of Power: no price",
            RecipeValues.Lines([new(2, "Ancient Rune of Power")], snapshot)[0]);
    }
}
