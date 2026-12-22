using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using LootAdvisor.Core;
using LootAdvisor.Core.Pricing;

namespace LootAdvisor.Tests;

internal sealed class FakeTime : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Answers HTTP requests from a function. Tests never call the real trade site.</summary>
internal sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    public List<string> Calls { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Calls.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
        return Task.FromResult(answer(request));
    }
}

public class PricingTests
{
    private const string Stats = """
        {"result":[
          {"id":"pseudo","label":"Pseudo","entries":[{"id":"pseudo.pseudo_total_life","text":"+# total maximum Life","type":"pseudo"}]},
          {"id":"explicit","label":"Explicit","entries":[
            {"id":"explicit.stat_ev_es_local","text":"#% increased Evasion and Energy Shield (Local)","type":"explicit"},
            {"id":"explicit.stat_ev_es","text":"#% increased Evasion and Energy Shield","type":"explicit"},
            {"id":"explicit.stat_fire_attacks","text":"Adds # to # Fire damage to Attacks","type":"explicit"},
            {"id":"explicit.stat_cold_res","text":"+#% to [Resistances|Cold Resistance]","type":"explicit"},
            {"id":"explicit.stat_spirit_a","text":"# to Spirit","type":"explicit"},
            {"id":"explicit.stat_spirit_b","text":"# to Spirit","type":"explicit"}
          ]}
        ]}
        """;

    private static Rules ShippedRules() => Rules.Load(Path.Combine(AppContext.BaseDirectory, "rules.json"));

    private static Item Fixture(string name) =>
        ItemParser.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".txt")))!;

    // ---- StatCatalog ----

    [Fact]
    public void Template_removes_numbers_plus_sign_and_markup()
    {
        Assert.Equal("#% to cold resistance", StatCatalog.Template("+33% to [Resistances|Cold Resistance]"));
        Assert.Equal("adds # to # fire damage to attacks", StatCatalog.Template("Adds 25 to 39 Fire damage to Attacks"));
    }

    [Fact]
    public void Find_prefers_local_stat_on_equipment_and_skips_ambiguous_stats()
    {
        var c = StatCatalog.Parse(Stats);
        Assert.Equal("explicit.stat_ev_es_local", c.FindExplicit("82% increased Evasion and Energy Shield", preferLocal: true));
        Assert.Equal("explicit.stat_ev_es", c.FindExplicit("82% increased Evasion and Energy Shield", preferLocal: false));
        Assert.Equal("explicit.stat_cold_res", c.FindExplicit("+33% to Cold Resistance", preferLocal: true));
        Assert.Null(c.FindExplicit("+52 to Spirit", preferLocal: false)); // two ids: left out
        Assert.Null(c.FindExplicit("+5 to Strength", preferLocal: false));
    }

    [Fact]
    public void Mod_value_is_the_number_or_the_average()
    {
        Assert.Equal(32, StatCatalog.ModValue("Adds 25 to 39 Fire damage to Attacks"));
        Assert.Equal(27.8, StatCatalog.ModValue("27.8 Life Regeneration per second"));
        Assert.Null(StatCatalog.ModValue("Cannot be Stunned"));
    }

    // ---- TradeQueryBuilder ----

    [Fact]
    public void Gloves_query_uses_good_stats_without_rune_and_tier_mods()
    {
        var q = TradeQueryBuilder.Build(Fixture("rare-gloves-quality-socket"), ShippedRules(), StatCatalog.Parse(Stats));
        var query = q["query"]!;

        Assert.Equal("War Wraps", (string?)query["type"]);
        Assert.Equal("securable", (string?)query["status"]!["option"]);
        Assert.Equal("nonunique", (string?)query["filters"]!["type_filters"]!["filters"]!["rarity"]!["option"]);
        Assert.Equal("asc", (string?)q["sort"]!["price"]);

        var filters = query["stats"]![0]!["filters"]!.AsArray()
            .ToDictionary(f => (string)f!["id"]!, f => (int)f!["value"]!["min"]!);
        Assert.Equal(72, filters["pseudo.pseudo_total_life"]);                 // 85 * 0.85
        Assert.Equal(32, filters["pseudo.pseudo_total_lightning_resistance"]); // 38 without the rune
        Assert.Equal(28, filters["pseudo.pseudo_total_cold_resistance"]);
        Assert.Equal(27, filters["explicit.stat_fire_attacks"]);               // T1 Cremating, average 32
        Assert.Equal(69, filters["explicit.stat_ev_es_local"]);                // T2 Unreal, 82
        Assert.Equal(5, filters.Count);
    }

    [Fact]
    public void Query_without_catalog_still_has_pseudo_stats()
    {
        var q = TradeQueryBuilder.Build(Fixture("rare-gloves-quality-socket"), ShippedRules(), catalog: null);
        Assert.Equal(3, q["query"]!["stats"]![0]!["filters"]!.AsArray().Count);
    }

    [Fact]
    public void Weapon_query_has_dps_filter_when_dps_is_the_reason()
    {
        var weapon = new Item
        {
            ItemClass = "Daggers", Rarity = Rarity.Rare, BaseType = "Charged Dirk",
            PhysicalDamage = new(60, 100), AttacksPerSecond = 2.2, // 176 pDPS
        };
        var q = TradeQueryBuilder.Build(weapon, ShippedRules(), null);
        Assert.Equal(149, (int)q["query"]!["filters"]!["equipment_filters"]!["filters"]!["pdps"]!["min"]!);
    }

    [Fact]
    public void Helmet_query_has_es_filter_when_es_is_high()
    {
        var helmet = new Item { ItemClass = "Helmets", Rarity = Rarity.Rare, BaseType = "Hood", EnergyShield = 520 };
        var q = TradeQueryBuilder.Build(helmet, ShippedRules(), null);
        Assert.Equal(442, (int)q["query"]!["filters"]!["equipment_filters"]!["filters"]!["es"]!["min"]!);
    }

    // ---- RateLimiter ----

    private static HttpResponseHeaders Headers(string rules, string limit, string state, int? retryAfter = null)
    {
        var h = new HttpResponseMessage().Headers;
        h.Add("X-Rate-Limit-Rules", rules);
        h.Add($"X-Rate-Limit-{rules}", limit);
        h.Add($"X-Rate-Limit-{rules}-State", state);
        if (retryAfter is { } s) h.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(s));
        return h;
    }

    [Fact]
    public void Unknown_limits_allow_one_request_in_ten_seconds()
    {
        var time = new FakeTime();
        var l = new RateLimiter(time);
        Assert.True(l.TryAcquire("search"));
        Assert.False(l.TryAcquire("search"));
        time.Now += TimeSpan.FromSeconds(10);
        Assert.True(l.TryAcquire("search"));
    }

    [Fact]
    public void Known_limits_keep_one_request_as_margin_and_never_queue()
    {
        var time = new FakeTime();
        var l = new RateLimiter(time);
        Assert.True(l.TryAcquire("search"));
        l.Update("search", Headers("Ip", "5:10:60,30:300:1800", "1:10:0,1:300:0"), HttpStatusCode.OK);

        Assert.True(l.TryAcquire("search"));  // 2
        Assert.True(l.TryAcquire("search"));  // 3
        Assert.True(l.TryAcquire("search"));  // 4
        Assert.False(l.TryAcquire("search")); // the 5th would reach the limit

        time.Now += TimeSpan.FromSeconds(11);
        Assert.True(l.TryAcquire("search"));
        Assert.True(l.TryAcquire("fetch"));   // other policy is separate
    }

    [Fact]
    public void Server_state_counts_even_without_local_requests()
    {
        var time = new FakeTime();
        var l = new RateLimiter(time);
        l.Update("search", Headers("Ip", "5:10:60", "4:10:0"), HttpStatusCode.OK);
        Assert.False(l.TryAcquire("search"));
    }

    [Fact]
    public void Active_penalty_and_429_block_until_the_time_ends()
    {
        var time = new FakeTime();
        var l = new RateLimiter(time);
        l.Update("search", Headers("Ip", "5:10:60", "6:10:60"), HttpStatusCode.OK);
        Assert.False(l.TryAcquire("search"));
        time.Now += TimeSpan.FromSeconds(61);
        Assert.True(l.TryAcquire("search"));

        l.Update("fetch", Headers("Ip", "12:4:10", "1:4:0", retryAfter: 120), HttpStatusCode.TooManyRequests);
        Assert.Equal(time.Now.AddSeconds(120), l.BlockedUntil("fetch"));
        Assert.False(l.TryAcquire("fetch"));
    }

    // ---- TradeClient ----

    private static HttpResponseMessage Json(string body, string policyRules = "Ip", string limit = "5:10:60", string state = "1:10:0")
    {
        var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        r.Headers.Add("X-Rate-Limit-Rules", policyRules);
        r.Headers.Add($"X-Rate-Limit-{policyRules}", limit);
        r.Headers.Add($"X-Rate-Limit-{policyRules}-State", state);
        return r;
    }

    private static FakeHandler TradeSite(HttpStatusCode searchStatus = HttpStatusCode.OK) => new(req =>
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("/data/stats")) return Json(Stats);
        if (path.Contains("/search/"))
        {
            Assert.Equal("/api/trade2/search/poe2/Conquerors%20of%20Wraeclast", req.RequestUri.AbsolutePath.Replace(" ", "%20"));
            return searchStatus == HttpStatusCode.OK
                ? Json("""{"id":"Q1","total":1758,"result":["a","b","c"]}""")
                : new HttpResponseMessage(searchStatus);
        }
        if (path.Contains("/fetch/"))
            return Json("""
                {"result":[
                  {"listing":{"price":{"type":"~b/o","amount":3,"currency":"exalted"}}},
                  {"listing":{"price":{"type":"~b/o","amount":10,"currency":"exalted"}}},
                  {"listing":{"price":{"type":"~b/o","amount":1,"currency":"divine"}}},
                  {"listing":{"price":null}}
                ]}
                """, limit: "12:4:10", state: "1:4:0");
        throw new InvalidOperationException(path);
    });

    private static Item Gloves() => Fixture("rare-gloves-quality-socket");

    [Fact]
    public async Task Search_then_fetch_returns_the_cheapest_prices()
    {
        var site = TradeSite();
        var client = new TradeClient(new HttpClient(site), new FakeTime());

        var r = await client.GetPriceAsync(Gloves(), ShippedRules());

        Assert.Null(r.Problem);
        Assert.Equal(1758, r.Total);
        Assert.Equal([new(3, "exalted"), new(10, "exalted"), new(1, "divine")], r.Prices);
        Assert.Equal("Cheapest 3: 3-10 exalted / 1 divine (1758 listed)", PriceText.Format(r));
        Assert.Equal(["GET /api/trade2/data/stats", "POST /api/trade2/search/poe2/Conquerors of Wraeclast", "GET /api/trade2/fetch/a,b,c"],
            site.Calls.Select(c => Uri.UnescapeDataString(c)).ToList());
    }

    [Fact]
    public async Task Same_item_within_five_minutes_uses_the_cache()
    {
        var site = TradeSite();
        var time = new FakeTime();
        var client = new TradeClient(new HttpClient(site), time);

        await client.GetPriceAsync(Gloves(), ShippedRules());
        await client.GetPriceAsync(Gloves(), ShippedRules());
        Assert.Equal(1, site.Calls.Count(c => c.StartsWith("POST")));

        time.Now += TimeSpan.FromMinutes(6);
        await client.GetPriceAsync(Gloves(), ShippedRules());
        Assert.Equal(2, site.Calls.Count(c => c.StartsWith("POST")));
    }

    [Fact]
    public async Task Refused_by_the_limiter_sends_nothing()
    {
        var site = TradeSite();
        var time = new FakeTime();
        var client = new TradeClient(new HttpClient(site), time);
        client.Limits.Update("search", Headers("Ip", "5:10:60", "9:10:60"), HttpStatusCode.OK);

        var r = await client.GetPriceAsync(Gloves(), ShippedRules());
        Assert.Equal("Price: rate limit reached, wait a moment", PriceText.Format(r));
        Assert.DoesNotContain(site.Calls, c => c.StartsWith("POST"));
    }

    [Fact]
    public async Task Server_error_is_a_problem_not_a_crash_and_is_not_cached()
    {
        var site = TradeSite(HttpStatusCode.InternalServerError);
        var client = new TradeClient(new HttpClient(site), new FakeTime());
        var r = await client.GetPriceAsync(Gloves(), ShippedRules());
        Assert.Equal("Price: error 500", PriceText.Format(r));
    }

    [Fact]
    public void No_listings_text()
    {
        Assert.Equal("Price: no similar listings", PriceText.Format(new PriceResult(0, [])));
    }
}
