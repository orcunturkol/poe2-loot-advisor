using System.Net;
using System.Text;
using LootAdvisor.Core;
using LootAdvisor.Core.Pricing;

namespace LootAdvisor.Tests;

public class CurrencyTests
{
    // The shape of a real poe.ninja response (values cut down).
    private const string NinjaCurrency = """
        {"core":{"items":[],"rates":{"exalted":300,"chaos":27.5},"primary":"divine","secondary":"chaos"},
         "lines":[
           {"id":"alch","primaryValue":0.003869},
           {"id":"exalted","primaryValue":0.003333},
           {"id":"chaos","primaryValue":0.036},
           {"id":"artificers-shard","primaryValue":0.0001}
         ],
         "items":[
           {"id":"divine","name":"Divine Orb"},
           {"id":"exalted","name":"Exalted Orb"},
           {"id":"alch","name":"Orb of Alchemy"},
           {"id":"chaos","name":"Chaos Orb"},
           {"id":"artificers-shard","name":"Artificer's Shard"},
           {"id":"no-line","name":"Item Without Line"}
         ]}
        """;

    private const string NinjaRunes = """
        {"core":{"rates":{"exalted":300},"primary":"divine"},
         "lines":[{"id":"adept-rune","primaryValue":2.5}],
         "items":[{"id":"adept-rune","name":"Adept Rune"}]}
        """;

    private static NinjaSnapshot Snapshot() => NinjaSnapshot.Parse([NinjaCurrency, NinjaRunes]);

    private static Item Currency(string name, int? stack = null) =>
        new() { ItemClass = "Stackable Currency", Rarity = Rarity.Currency, BaseType = name, StackSize = stack };

    private static Rules ShippedRules() => Rules.Load(Path.Combine(AppContext.BaseDirectory, "rules.json"));

    // Exalted: 400 per div now, 20% cheaper than a week ago. Alchemy: double price on day 1, then 0.4 ex.
    private const string NinjaWeek = """
        {"core":{"rates":{"exalted":400},"primary":"divine"},
         "lines":[
           {"id":"exalted","primaryValue":0.0025,"sparkline":{"totalChange":-20,"data":[-5,-10,-20]}},
           {"id":"alch","primaryValue":0.001,"sparkline":{"totalChange":0,"data":[100,0,0]}},
           {"id":"chaos","primaryValue":0.01,"sparkline":{"totalChange":0,"data":[]}}
         ],
         "items":[
           {"id":"divine","name":"Divine Orb"},
           {"id":"exalted","name":"Exalted Orb"},
           {"id":"alch","name":"Orb of Alchemy"},
           {"id":"chaos","name":"Chaos Orb"}
         ]}
        """;

    [Fact]
    public void Week_average_uses_the_exalted_price_of_each_day()
    {
        var snapshot = NinjaSnapshot.Parse([NinjaWeek]);
        // days in ex: 0.002/0.00296875, 0.001/0.0028125, 0.001/0.0025 → average 0.476
        Assert.Equal(0.476, snapshot.WeekAverageExalted(snapshot.Find("Orb of Alchemy")!)!.Value, 3);
        Assert.Equal(["Exchange: 0.4 ex each (2.5 per ex)", "7-day avg: 0.48 ex each (2.1 per ex) · now 16% lower"],
            CurrencyText.Exchange(Currency("Orb of Alchemy"), snapshot));
    }

    [Fact]
    public void Week_average_for_exalted_and_divine_and_missing_history()
    {
        var snapshot = NinjaSnapshot.Parse([NinjaWeek]);
        // ex per div by day: 336.8, 355.6, 400 → average 364
        Assert.Equal(["Exchange: 400 ex per div", "7-day avg: 364 ex per div · now 10% higher"],
            CurrencyText.Exchange(Currency("Exalted Orb"), snapshot));
        Assert.Equal("7-day avg: 364 ex each · now 10% higher", CurrencyText.Exchange(Currency("Divine Orb"), snapshot)[1]);
        Assert.Single(CurrencyText.Exchange(Currency("Chaos Orb"), snapshot)); // empty history: no average line
    }

    [Fact]
    public void Ninja_snapshot_merges_categories_and_knows_divine()
    {
        var s = Snapshot();
        Assert.Equal(300, s.ExaltedPerDivine);
        Assert.Equal(1.0, s.Find("Divine Orb")!.DivineValue);
        Assert.Equal(2.5, s.Find("Adept Rune")!.DivineValue);
        Assert.Equal(0.003869, s.Find("orb of alchemy")!.DivineValue); // case does not matter
        Assert.Null(s.Find("Item Without Line"));
        Assert.Null(s.Find(null));
    }

    [Fact]
    public void Exchange_lines_for_cheap_currency_with_stack()
    {
        Assert.Equal(["Exchange: 1.16 ex each", "Your stack of 12: 13.9 ex"],
            CurrencyText.Exchange(Currency("Orb of Alchemy", 12), Snapshot()));
    }

    [Fact]
    public void Exchange_lines_for_divine_exalted_and_expensive_items()
    {
        Assert.Equal(["Exchange: 1 div each (300 ex)"], CurrencyText.Exchange(Currency("Divine Orb", 1), Snapshot()));
        Assert.Equal(["Exchange: 300 ex per div"], CurrencyText.Exchange(Currency("Exalted Orb", 40), Snapshot()));
        Assert.Equal(["Exchange: 2.5 div each (750 ex)", "Your stack of 3: 7.5 div (2250 ex)"],
            CurrencyText.Exchange(Currency("Adept Rune", 3), Snapshot()));
        Assert.Equal(["Exchange: 0.03 ex each (33.3 per ex)"], CurrencyText.Exchange(Currency("Artificer's Shard", 1), Snapshot()));
    }

    [Fact]
    public void Exchange_lines_when_prices_are_missing()
    {
        Assert.Equal(["Loading exchange prices…"], CurrencyText.Exchange(Currency("Chaos Orb"), null));
        Assert.Equal(["No exchange price on poe.ninja"], CurrencyText.Exchange(Currency("Mystery Orb"), Snapshot()));
    }

    [Fact]
    public void Trade_line_shows_best_offer_next_to_exchange()
    {
        var bulk = new BulkResult("exalted", [new(2, 55), new(50, 1)]);
        Assert.Equal("Trade: cheapest seller asks 2 ex each (55 in stock)", CurrencyText.Trade(Currency("Orb of Alchemy"), bulk, Snapshot()));

        var cheap = new BulkResult("exalted", [new(0.125, 400)]);
        Assert.Equal("Trade: cheapest seller asks 0.13 ex each, 8 per ex (400 in stock)",
            CurrencyText.Trade(Currency("Artificer's Shard"), cheap, Snapshot()));
    }

    [Fact]
    public void Trade_line_for_exalted_is_exalted_per_divine()
    {
        // Paying 1 divine for 290..300 exalted gives 1/300..1/290 divine per exalted.
        var bulk = new BulkResult("divine", [new(1 / 240.0, 1244), new(1.0, 3)]);
        Assert.Equal("Trade: best seller gives 240 ex per div (1244 in stock)", CurrencyText.Trade(Currency("Exalted Orb"), bulk, Snapshot()));
    }

    [Fact]
    public void Trade_line_problems()
    {
        Assert.Equal("Trade: no offers", CurrencyText.Trade(Currency("Chaos Orb"), new BulkResult("exalted", []), Snapshot()));
        Assert.Equal("Trade: failed", CurrencyText.Trade(Currency("Chaos Orb"), BulkResult.Fail("exalted", "failed"), Snapshot()));
    }

    // ---- bulk requests (fake trade site) ----

    private const string Static = """
        {"result":[{"id":"Currency","label":"Currency","entries":[
          {"id":"exalted","text":"Exalted Orb"},{"id":"divine","text":"Divine Orb"},{"id":"alch","text":"Orb of Alchemy"}]}]}
        """;

    private static HttpResponseMessage Json(string body)
    {
        var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        r.Headers.Add("X-Rate-Limit-Rules", "Ip");
        r.Headers.Add("X-Rate-Limit-Ip", "5:15:60,10:90:300,30:300:1800");
        r.Headers.Add("X-Rate-Limit-Ip-State", "1:15:0,1:90:0,1:300:0");
        return r;
    }

    private static FakeHandler Site(List<string> bodies) => new(req =>
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("/data/static")) return Json(Static);
        if (path.Contains("/exchange/"))
        {
            bodies.Add(req.Content!.ReadAsStringAsync().Result);
            return Json("""
                {"id":"X","total":3,"result":{
                  "a":{"listing":{"offers":[{"exchange":{"currency":"divine","amount":1},"item":{"currency":"exalted","amount":290,"stock":500}}]}},
                  "b":{"listing":{"offers":[{"exchange":{"currency":"divine","amount":1},"item":{"currency":"exalted","amount":280,"stock":50}}]}},
                  "c":{"listing":{"offers":[{"exchange":{"currency":"divine","amount":2},"item":{"currency":"exalted","amount":590,"stock":9}}]}}
                }}
                """);
        }
        throw new InvalidOperationException(path);
    });

    [Fact]
    public async Task Bulk_for_exalted_pays_in_divine_and_sorts_cheapest_first()
    {
        var bodies = new List<string>();
        var client = new TradeClient(new HttpClient(Site(bodies)), new FakeTime());

        var r = await client.GetBulkAsync(Currency("Exalted Orb"), ShippedRules());

        Assert.Null(r.Problem);
        Assert.Equal("divine", r.RefCurrency);
        Assert.Equal([295, 290, 280], r.Offers.Select(o => Math.Round(1 / o.RefPerUnit)).ToArray());
        Assert.Equal([9, 500, 50], r.Offers.Select(o => o.Stock).ToArray());
        Assert.Contains("\"have\":[\"divine\"],\"want\":[\"exalted\"]", bodies[0]);
        Assert.Equal("Trade: best seller gives 295 ex per div (9 in stock)", CurrencyText.Trade(Currency("Exalted Orb"), r, Snapshot()));
    }

    [Fact]
    public async Task Bulk_for_other_currency_pays_in_exalted_and_is_cached()
    {
        var bodies = new List<string>();
        var client = new TradeClient(new HttpClient(Site(bodies)), new FakeTime());

        await client.GetBulkAsync(Currency("Orb of Alchemy"), ShippedRules());
        await client.GetBulkAsync(Currency("Orb of Alchemy"), ShippedRules());

        Assert.Single(bodies);
        Assert.Contains("\"have\":[\"exalted\"],\"want\":[\"alch\"]", bodies[0]);
    }

    [Fact]
    public async Task Bulk_for_unknown_currency_sends_no_exchange_request()
    {
        var bodies = new List<string>();
        var client = new TradeClient(new HttpClient(Site(bodies)), new FakeTime());
        var r = await client.GetBulkAsync(Currency("Mystery Orb"), ShippedRules());
        Assert.Equal("not on the exchange", r.Problem);
        Assert.Empty(bodies);
    }

    [Fact]
    public async Task Bulk_respects_its_own_rate_limit()
    {
        var bodies = new List<string>();
        var client = new TradeClient(new HttpClient(Site(bodies)), new FakeTime());
        var headers = new HttpResponseMessage().Headers;
        headers.Add("X-Rate-Limit-Rules", "Ip");
        headers.Add("X-Rate-Limit-Ip", "5:15:60");
        headers.Add("X-Rate-Limit-Ip-State", "6:15:60");
        client.Limits.Update("exchange", headers, HttpStatusCode.OK);

        var r = await client.GetBulkAsync(Currency("Orb of Alchemy"), ShippedRules());
        Assert.Equal(TradeClient.LimitReached, r.Problem);
        Assert.Empty(bodies);
    }
}
