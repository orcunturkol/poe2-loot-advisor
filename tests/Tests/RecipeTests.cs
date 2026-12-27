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
        Assert.Equal(6, rows.Count(r => r.Counted)); // "Runeshape Combinations" is only an uncounted candidate
        Assert.Equal(6, RecipeValues.Lines(rows, NinjaSnapshot.Parse([Ninja])).Count);
        Assert.Contains(new RecipeLine(6, "Arcanist's Etcher"), rows);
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

    // OCR of a real Warding Rune list: at 1x it loses "1x" or reads "IX"; at 2x it reads "lx".
    private static readonly string[] WardingAt1x =
        ["Runeshape Combimüou", "Warding Rune of Hollowing", "IX Warding Rune of Equinox", "Warding Rune of Obsession"];
    private static readonly string[] WardingAt2x =
        ["Ruweshape Combimüou", "lx Warding Rune of Hollowing", "lx Warding Rune of Bodyguards"];

    private const string NinjaRunes = """
        {"core":{"rates":{"exalted":300},"primary":"divine"},
         "lines":[{"id":"h","primaryValue":0.01},{"id":"e","primaryValue":0.02},{"id":"o","primaryValue":0.005},{"id":"b","primaryValue":0.1}],
         "items":[{"id":"h","name":"Warding Rune of Hollowing"},{"id":"e","name":"Warding Rune of Equinox"},
                  {"id":"o","name":"Warding Rune of Obsession"},{"id":"b","name":"Warding Rune of Bodyguards"}]}
        """;

    [Fact]
    public void Ocr_count_letters_mean_one_and_lines_without_count_need_a_known_name()
    {
        var snapshot = NinjaSnapshot.Parse([NinjaRunes]);
        Assert.Equal(["1x Warding Rune of Equinox: 6 ex  ← best", "1x Warding Rune of Hollowing: 3 ex", "1x Warding Rune of Obsession: 1.5 ex"],
            RecipeValues.Lines(RecipeValues.Parse(WardingAt1x), snapshot));
        Assert.Equal("1x Warding Rune of Bodyguards: 30 ex  ← best",
            RecipeValues.Lines(RecipeValues.Parse(WardingAt2x), snapshot)[0]);
    }
}
