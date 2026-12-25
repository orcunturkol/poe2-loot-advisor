using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace LootAdvisor.Core.Pricing;

/// <summary>
/// Asks the PoE2 trade site for the cheapest similar listings.
/// The search and fetch steps follow the open-source Exiled Exchange 2 (MIT).
/// The trade2 endpoints are not part of GGG's documented API.
/// </summary>
public sealed class TradeClient(HttpClient http, TimeProvider time, string? statsCacheFile = null, string? staticCacheFile = null) : IPriceProvider
{
    public const string Site = "https://www.pathofexile.com";
    private static readonly TimeSpan StatsCacheAge = TimeSpan.FromHours(24);
    private static readonly TimeSpan ResultCacheAge = TimeSpan.FromMinutes(5);

    private readonly RateLimiter _limits = new(time);
    private readonly Dictionary<string, (DateTimeOffset At, PriceResult Result)> _cache = [];
    private readonly SemaphoreSlim _statsLock = new(1, 1);
    private StatCatalog? _stats;
    private Dictionary<string, string>? _currencyIds; // item name → trade id, from /api/trade2/data/static

    public RateLimiter Limits => _limits;

    /// <summary>Loads the stat list from the disk cache, or from the trade site. Errors leave it unloaded.</summary>
    public async Task LoadStatsAsync(CancellationToken ct = default)
    {
        await _statsLock.WaitAsync(ct);
        try
        {
            if (_stats is not null) return;

            if (statsCacheFile is not null && File.Exists(statsCacheFile)
                && time.GetUtcNow() - File.GetLastWriteTimeUtc(statsCacheFile) < StatsCacheAge)
            {
                _stats = StatCatalog.Parse(await File.ReadAllTextAsync(statsCacheFile, ct));
                return;
            }

            var json = await http.GetStringAsync($"{Site}/api/trade2/data/stats", ct);
            _stats = StatCatalog.Parse(json);
            if (statsCacheFile is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(statsCacheFile)!);
                await File.WriteAllTextAsync(statsCacheFile, json, ct);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            // Without the stat list, the search still uses the pseudo stats and the item properties.
        }
        finally
        {
            _statsLock.Release();
        }
    }

    /// <summary>Loads the trade ids of currencies (disk cache 24 h). Errors leave it unloaded.</summary>
    public async Task LoadStaticAsync(CancellationToken ct = default)
    {
        await _statsLock.WaitAsync(ct);
        try
        {
            if (_currencyIds is not null) return;
            string json;
            if (staticCacheFile is not null && File.Exists(staticCacheFile)
                && time.GetUtcNow() - File.GetLastWriteTimeUtc(staticCacheFile) < StatsCacheAge)
            {
                json = await File.ReadAllTextAsync(staticCacheFile, ct);
            }
            else
            {
                json = await http.GetStringAsync($"{Site}/api/trade2/data/static", ct);
                if (staticCacheFile is not null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(staticCacheFile)!);
                    await File.WriteAllTextAsync(staticCacheFile, json, ct);
                }
            }

            var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var doc = JsonDocument.Parse(json);
            foreach (var group in doc.RootElement.GetProperty("result").EnumerateArray())
                foreach (var e in group.GetProperty("entries").EnumerateArray())
                    if (e.TryGetProperty("id", out var id) && e.TryGetProperty("text", out var text))
                        ids.TryAdd(text.GetString()!, id.GetString()!);
            _currencyIds = ids;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or KeyNotFoundException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
        }
        finally
        {
            _statsLock.Release();
        }
    }

    /// <summary>
    /// The cheapest bulk offers for one currency, paid in Exalted Orbs (Divine Orbs for Exalted Orbs).
    /// Uses /api/trade2/exchange, which has its own rate limit.
    /// </summary>
    public async Task<BulkResult> GetBulkAsync(Item item, Rules rules, CancellationToken ct = default)
    {
        await LoadStaticAsync(ct);
        var refCurrency = item.BaseType == CurrencyText.ExaltedName ? "divine" : "exalted";
        if (_currencyIds is null) return BulkResult.Fail(refCurrency, "failed");
        var id = ExchangeId(item);
        if (id is null) return BulkResult.Fail(refCurrency, "not on the exchange");

        var body = $$"""{"query":{"status":{"option":"{{rules.Currency.TradeStatus}}"},"have":["{{refCurrency}}"],"want":["{{id}}"]},"sort":{"have":"asc"},"engine":"new"}""";
        var key = "bulk|" + rules.Price.League + "|" + body;
        var now = time.GetUtcNow();
        lock (_bulkCache)
        {
            if (_bulkCache.TryGetValue(key, out var hit) && now - hit.At < ResultCacheAge) return hit.Result;
        }

        try
        {
            if (!_limits.TryAcquire("exchange")) return BulkResult.Fail(refCurrency, LimitReached);

            var league = Uri.EscapeDataString(rules.Price.League);
            using var response = await http.PostAsync($"{Site}/api/trade2/exchange/poe2/{league}",
                new StringContent(body, Encoding.UTF8, "application/json"), ct);
            _limits.Update("exchange", response.Headers, response.StatusCode);
            if (!response.IsSuccessStatusCode) return BulkResult.Fail(refCurrency, Problem(response.StatusCode));

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var offersFound = new List<BulkOffer>();
            if (doc.RootElement.TryGetProperty("result", out var results) && results.ValueKind == JsonValueKind.Object)
            {
                foreach (var r in results.EnumerateObject())
                {
                    if (!r.Value.TryGetProperty("listing", out var listing)
                        || !listing.TryGetProperty("offers", out var offers)) continue;
                    foreach (var o in offers.EnumerateArray())
                    {
                        var exchange = o.GetProperty("exchange");
                        var got = o.GetProperty("item");
                        if (exchange.GetProperty("currency").GetString() != refCurrency) continue;
                        var pay = exchange.GetProperty("amount").GetDouble();
                        var get = got.GetProperty("amount").GetDouble();
                        var stock = got.TryGetProperty("stock", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : 0;
                        if (get > 0) offersFound.Add(new BulkOffer(pay / get, stock));
                    }
                }
            }
            var result = new BulkResult(refCurrency, offersFound.OrderBy(o => o.RefPerUnit).ToList());
            lock (_bulkCache) _bulkCache[key] = (now, result);
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return BulkResult.Fail(refCurrency, "failed");
        }
    }

    private readonly Dictionary<string, (DateTimeOffset At, BulkResult Result)> _bulkCache = [];

    /// <summary>The bulk exchange id of the item, or null. Needs LoadStaticAsync first.</summary>
    public string? ExchangeId(Item item) =>
        _currencyIds is null ? null
            : ExchangeNames.Candidates(item).Select(n => _currencyIds.GetValueOrDefault(n)).FirstOrDefault(id => id is not null);

    /// <summary>
    /// The cheapest listings of a unique item with the same name and base.
    /// The search has no stat filters: it shows the floor price of the unique.
    /// </summary>
    public async Task<PriceResult> GetUniquePriceAsync(Item item, Rules rules, CancellationToken ct = default)
    {
        if (item.Name is null || item.BaseType is null) return PriceResult.Fail("no unique name");
        var body = TradeQueryBuilder.BuildUnique(item, rules).ToJsonString();
        var key = rules.Price.League + "|" + body;
        var now = time.GetUtcNow();
        lock (_cache)
        {
            if (_cache.TryGetValue(key, out var hit) && now - hit.At < ResultCacheAge) return hit.Result;
        }
        try
        {
            var result = await SearchAndFetchAsync(body, rules.Price, ct);
            if (result.Problem is null)
                lock (_cache) _cache[key] = (now, result);
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return PriceResult.Fail("failed");
        }
    }

    public async Task<PriceResult> GetPriceAsync(Item item, Rules rules, CancellationToken ct = default)
    {
        await LoadStatsAsync(ct);

        var body = TradeQueryBuilder.Build(item, rules, _stats).ToJsonString();
        var key = rules.Price.League + "|" + body;
        var now = time.GetUtcNow();
        lock (_cache)
        {
            if (_cache.TryGetValue(key, out var hit) && now - hit.At < ResultCacheAge) return hit.Result;
        }

        try
        {
            var result = await SearchAndFetchAsync(body, rules.Price, ct);
            if (result.Problem is null)
                lock (_cache) _cache[key] = (now, result);
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return PriceResult.Fail("failed");
        }
    }

    /// <summary>The cheapest upgrades for the item. Same cache and rate limits as the price check.</summary>
    public async Task<PriceResult> GetUpgradeAsync(UpgradeQuery query, Rules rules, CancellationToken ct = default)
    {
        var body = query.Body.ToJsonString();
        var key = rules.Price.League + "|" + body;
        var now = time.GetUtcNow();
        lock (_cache)
        {
            if (_cache.TryGetValue(key, out var hit) && now - hit.At < ResultCacheAge) return hit.Result;
        }
        try
        {
            var result = await SearchAndFetchAsync(body, rules.Price with { Listings = rules.Upgrade.Listings }, ct);
            if (result.Problem is null)
                lock (_cache) _cache[key] = (now, result);
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return PriceResult.Fail("failed");
        }
    }

    private async Task<PriceResult> SearchAndFetchAsync(string body, PriceRules settings, CancellationToken ct)
    {
        if (!_limits.TryAcquire("search")) return PriceResult.Fail(LimitReached);

        var league = Uri.EscapeDataString(settings.League);
        using var search = await http.PostAsync($"{Site}/api/trade2/search/poe2/{league}",
            new StringContent(body, Encoding.UTF8, "application/json"), ct);
        _limits.Update("search", search.Headers, search.StatusCode);
        if (!search.IsSuccessStatusCode) return PriceResult.Fail(Problem(search.StatusCode));

        using var found = JsonDocument.Parse(await search.Content.ReadAsStringAsync(ct));
        var total = found.RootElement.TryGetProperty("total", out var t) ? t.GetInt32() : 0;
        var ids = found.RootElement.GetProperty("result").EnumerateArray()
                       .Select(x => x.GetString()!).Take(settings.Listings).ToList();
        if (ids.Count == 0) return new PriceResult(total, []);

        if (!_limits.TryAcquire("fetch")) return PriceResult.Fail(LimitReached);

        var queryId = found.RootElement.GetProperty("id").GetString();
        using var fetch = await http.GetAsync($"{Site}/api/trade2/fetch/{string.Join(",", ids)}?query={queryId}&realm=poe2", ct);
        _limits.Update("fetch", fetch.Headers, fetch.StatusCode);
        if (!fetch.IsSuccessStatusCode) return PriceResult.Fail(Problem(fetch.StatusCode));

        using var listings = JsonDocument.Parse(await fetch.Content.ReadAsStringAsync(ct));
        var prices = new List<ListingPrice>();
        foreach (var r in listings.RootElement.GetProperty("result").EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Object
                || !r.TryGetProperty("listing", out var listing)
                || !listing.TryGetProperty("price", out var price)
                || price.ValueKind != JsonValueKind.Object) continue;
            if (price.TryGetProperty("amount", out var amount) && price.TryGetProperty("currency", out var currency))
                prices.Add(new ListingPrice(amount.GetDecimal(), currency.GetString() ?? "?"));
        }
        return new PriceResult(total, prices);
    }

    private static string Problem(HttpStatusCode code) =>
        code == HttpStatusCode.TooManyRequests ? LimitReached : $"error {(int)code}";

    public const string LimitReached = "rate limit reached, wait a moment";
}

/// <summary>Short text for the card.</summary>
public static class PriceText
{
    public static string Format(PriceResult r)
    {
        if (r.Problem is not null) return $"Price: {r.Problem}";
        if (r.Total == 0 || r.Prices.Count == 0) return "Price: no similar listings";

        // The listings are the cheapest ones, in mixed currencies: show the range for each currency.
        var parts = r.Prices
            .GroupBy(p => p.Currency)
            .Select(g =>
            {
                var min = g.Min(p => p.Amount);
                var max = g.Max(p => p.Amount);
                var range = min == max ? Num(min) : $"{Num(min)}-{Num(max)}";
                return $"{range} {g.Key}";
            });
        return $"Cheapest {r.Prices.Count}: {string.Join(" / ", parts)} ({r.Total} listed)";
    }

    private static string Num(decimal d) => d.ToString("0.##", CultureInfo.InvariantCulture);
}
