using System.Text.Json;
using LootAdvisor.Core;

namespace LootAdvisor.Tests;

public class RulesTests
{
    [Fact]
    public void Shipped_rules_json_loads()
    {
        var rules = Rules.Load(Path.Combine(AppContext.BaseDirectory, "rules.json"));
        Assert.False(rules.PreferRegalShards);
        Assert.True(rules.OverlaySeconds >= 0);
        Assert.True(rules.Market.Defence.ContainsKey("body armours"));
        Assert.Equal("Artificer's Shard", rules.Salvage.SocketMaterial);
    }

    [Fact]
    public void Missing_section_throws()
    {
        Assert.ThrowsAny<JsonException>(() => Rules.Parse("""{ "overlaySeconds": 4 }"""));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("-0.5")]
    public void Overlay_seconds_must_not_be_negative(string value)
    {
        var shipped = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "rules.json"));
        var bad = shipped.Replace("\"overlaySeconds\": 0", $"\"overlaySeconds\": {value}");
        Assert.NotEqual(shipped, bad);
        Assert.ThrowsAny<JsonException>(() => Rules.Parse(bad));
    }

    [Fact]
    public void Shipped_card_stays_until_clicked()
    {
        var rules = Rules.Load(Path.Combine(AppContext.BaseDirectory, "rules.json"));
        Assert.Equal(0, rules.OverlaySeconds);
    }

    [Fact]
    public void Physical_dps_is_average_times_aps()
    {
        var item = new Item
        {
            ItemClass = "Bows", Rarity = Rarity.Rare,
            PhysicalDamage = new DamageRange(20, 41), AttacksPerSecond = 1.2,
        };
        Assert.Equal(36.6, item.PhysicalDps!.Value, precision: 6);
        Assert.Null((item with { AttacksPerSecond = null }).PhysicalDps);
    }
}

public class RulesStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lootadvisor-").FullName;
    private string RulesPath => Path.Combine(_dir, "rules.json");
    private static readonly string Shipped = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "rules.json"));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task Reloads_when_file_changes()
    {
        File.WriteAllText(RulesPath, Shipped);
        using var store = new RulesStore(RulesPath);
        Assert.False(store.Current.PreferRegalShards);

        var reloaded = new TaskCompletionSource<Rules>();
        store.Reloaded += r => reloaded.TrySetResult(r);
        File.WriteAllText(RulesPath, Shipped.Replace("\"preferRegalShards\": false", "\"preferRegalShards\": true"));

        var rules = await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(rules.PreferRegalShards);
        Assert.True(store.Current.PreferRegalShards);
    }

    [Fact]
    public async Task Bad_file_keeps_last_good_rules()
    {
        File.WriteAllText(RulesPath, Shipped);
        using var store = new RulesStore(RulesPath);
        var before = store.Current;

        var failed = new TaskCompletionSource<Exception>();
        store.ReloadFailed += ex => failed.TrySetResult(ex);
        File.WriteAllText(RulesPath, "{ not json");

        await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Same(before, store.Current);
    }
}
