using System.Globalization;
using System.Text.Json;

namespace LootAdvisor.Core.Pricing;

/// <summary>A currency on poe.ninja. DivineValue: how many Divine Orbs one unit is worth.</summary>
public sealed record CurrencyQuote(string Id, string Name, double DivineValue);

/// <summary>
/// poe.ninja PoE2 exchange prices (/poe2/api/economy/exchange/current/overview).
/// poe.ninja builds these from the in-game Currency Exchange.
/// </summary>
public sealed class NinjaSnapshot
{
    private readonly Dictionary<string, CurrencyQuote> _byName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Exalted Orbs for one Divine Orb.</summary>
    public double ExaltedPerDivine { get; private set; }

    public int Count => _byName.Count;

    public CurrencyQuote? Find(string? name) => name is not null && _byName.TryGetValue(name, out var q) ? q : null;

    /// <summary>The first exchange name of the item that poe.ninja knows.</summary>
    public CurrencyQuote? FindFor(Item item) => ExchangeNames.Candidates(item).Select(Find).FirstOrDefault(q => q is not null);

    /// <summary>Merges the responses of several categories (Currency, Runes, Essences, ...).</summary>
    public static NinjaSnapshot Parse(IEnumerable<string> responses)
    {
        var snapshot = new NinjaSnapshot();
        foreach (var json in responses)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("lines", out var lines) || !root.TryGetProperty("items", out var items)) continue;

            var primary = "divine";
            if (root.TryGetProperty("core", out var core))
            {
                if (core.TryGetProperty("primary", out var p)) primary = p.GetString() ?? primary;
                if (core.TryGetProperty("rates", out var rates) && rates.TryGetProperty("exalted", out var ex))
                    snapshot.ExaltedPerDivine = ex.GetDouble();
            }

            var values = new Dictionary<string, double>(StringComparer.Ordinal) { [primary] = 1.0 };
            foreach (var line in lines.EnumerateArray())
                if (line.TryGetProperty("id", out var id) && line.TryGetProperty("primaryValue", out var v)
                    && v.ValueKind == JsonValueKind.Number)
                    values[id.GetString()!] = v.GetDouble();

            foreach (var item in items.EnumerateArray())
            {
                var id = item.GetProperty("id").GetString()!;
                var name = item.GetProperty("name").GetString()!;
                if (values.TryGetValue(id, out var value)) snapshot._byName[name] = new CurrencyQuote(id, name, value);
            }
        }
        return snapshot;
    }
}

/// <summary>Loads poe.ninja prices for all categories and keeps them for 10 minutes.</summary>
public sealed class NinjaClient(HttpClient http, TimeProvider time)
{
    public const string Site = "https://poe.ninja";
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private DateTimeOffset _loadedAt;

    public NinjaSnapshot? Current { get; private set; }

    public bool IsFresh => Current is not null && time.GetUtcNow() - _loadedAt < MaxAge;

    /// <summary>Returns fresh prices. On an error the old prices stay (or null when there are none).</summary>
    public async Task<NinjaSnapshot?> GetAsync(string league, IEnumerable<string> types, CancellationToken ct = default)
    {
        if (IsFresh) return Current;
        await _lock.WaitAsync(ct);
        try
        {
            if (IsFresh) return Current;
            var league64 = Uri.EscapeDataString(league);
            var responses = await Task.WhenAll(types.Select(t =>
                http.GetStringAsync($"{Site}/poe2/api/economy/exchange/current/overview?league={league64}&type={Uri.EscapeDataString(t)}", ct)));
            var snapshot = NinjaSnapshot.Parse(responses);
            if (snapshot.Count > 0)
            {
                Current = snapshot;
                _loadedAt = time.GetUtcNow();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            // keep the old prices
        }
        finally
        {
            _lock.Release();
        }
        return Current;
    }
}

/// <summary>One bulk offer. RefPerUnit: what one unit costs in the reference currency. Stock: units the seller has.</summary>
public sealed record BulkOffer(double RefPerUnit, int Stock);

/// <summary>Bulk offers on the trade site, best (cheapest) first.</summary>
public sealed record BulkResult(string RefCurrency, IReadOnlyList<BulkOffer> Offers, string? Problem = null)
{
    public static BulkResult Fail(string refCurrency, string problem) => new(refCurrency, [], problem);
}

/// <summary>Card lines for currency.</summary>
public static class CurrencyText
{
    public const string ExaltedName = "Exalted Orb";
    public const string DivineName = "Divine Orb";

    /// <summary>The exchange price (poe.ninja) of one unit and of the stack.</summary>
    public static List<string> Exchange(Item item, NinjaSnapshot? snapshot)
    {
        if (snapshot is null) return ["Loading exchange prices…"];
        var q = snapshot.FindFor(item);
        if (q is null || snapshot.ExaltedPerDivine <= 0) return ["No exchange price on poe.ninja"];

        var exPerDiv = snapshot.ExaltedPerDivine;
        if (q.Name == ExaltedName) return [$"Exchange: {N(exPerDiv)} ex per div"];

        var lines = new List<string> { $"Exchange: {Each(q.DivineValue, exPerDiv)}" };
        if (item.StackSize is > 1 and var stack)
            lines.Add($"Your stack of {stack}: {Value(q.DivineValue * stack, exPerDiv)}");
        return lines;
    }

    /// <summary>
    /// The best bulk offer next to the exchange price, for example "Trade: best 1 = 2 ex (55 in stock) · exchange 1.16 ex".
    /// Only the best offer is shown: the next offers often have joke prices.
    /// </summary>
    public static string Trade(Item item, BulkResult result, NinjaSnapshot? snapshot)
    {
        if (result.Problem is not null) return $"Trade: {result.Problem}";
        if (result.Offers.Count == 0) return "Trade: no offers";

        var best = result.Offers[0];

        if (item.BaseType == ExaltedName)
        {
            // Offers are in divine per exalted: show exalted per divine, like the exchange.
            return $"Trade: best seller gives {N(1 / best.RefPerUnit)} ex per div ({best.Stock} in stock)";
        }

        var unit = result.RefCurrency == "divine" ? "div" : "ex";
        var perEx = unit == "ex" && best.RefPerUnit < 1 ? $", {N(1 / best.RefPerUnit)} per ex" : "";
        return $"Trade: cheapest seller asks {N(best.RefPerUnit)} {unit} each{perEx} ({best.Stock} in stock)";
    }

    /// <summary>"0.14 ex each (7.1 per ex)", "1.16 ex each" or "2.5 div each (750 ex)".</summary>
    private static string Each(double divines, double exPerDiv)
    {
        var ex = divines * exPerDiv;
        if (divines >= 1) return $"{N(divines)} div each ({N(ex)} ex)";
        return ex < 1 ? $"{N(ex)} ex each ({N(1 / ex)} per ex)" : $"{N(ex)} ex each";
    }

    /// <summary>"0.12 ex", "13.9 ex" or "1.5 div (450 ex)".</summary>
    private static string Value(double divines, double exPerDiv)
    {
        var ex = divines * exPerDiv;
        return divines >= 1 ? $"{N(divines)} div ({N(ex)} ex)" : $"{N(ex)} ex";
    }

    private static string N(double v) => v switch
    {
        >= 100 => v.ToString("0", CultureInfo.InvariantCulture),
        >= 10 => v.ToString("0.#", CultureInfo.InvariantCulture),
        >= 0.1 => v.ToString("0.##", CultureInfo.InvariantCulture),
        _ => v.ToString("0.####", CultureInfo.InvariantCulture),
    };
}
