using System.Globalization;
using System.Text.Json;

namespace LootAdvisor.Core.Pricing;

/// <summary>
/// A currency on poe.ninja. DivineValue: how many Divine Orbs one unit is worth.
/// Week: the divine value on each of the last 7 days (the last day is now), or null when poe.ninja has no history.
/// </summary>
public sealed record CurrencyQuote(string Id, string Name, double DivineValue, IReadOnlyList<double>? Week = null);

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

    /// <summary>
    /// The exact name, or the nearest name with at most 2 wrong letters. For text from OCR, where a letter
    /// can be wrong ("Arcanlst's Etcher"). Null when no name is near enough.
    /// </summary>
    public CurrencyQuote? FindClosest(string name)
    {
        if (Find(name) is { } exact) return exact;
        var key = Letters(name);
        return _byName.Values
            .Select(q => (Quote: q, Distance: Distance(key, Letters(q.Name))))
            .Where(x => x.Distance <= 2)
            .OrderBy(x => x.Distance)
            .Select(x => x.Quote)
            .FirstOrDefault();
    }

    private static string Letters(string s) => new(s.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());

    private static int Distance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 2) return int.MaxValue;
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var prev = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cur = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), prev + (a[i - 1] == b[j - 1] ? 0 : 1));
                prev = cur;
            }
        }
        return row[b.Length];
    }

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

            var values = new Dictionary<string, (double Value, double[]? Week)>(StringComparer.Ordinal) { [primary] = (1.0, null) };
            foreach (var line in lines.EnumerateArray())
                if (line.TryGetProperty("id", out var id) && line.TryGetProperty("primaryValue", out var v)
                    && v.ValueKind == JsonValueKind.Number)
                    values[id.GetString()!] = (v.GetDouble(), Week(line, v.GetDouble()));

            foreach (var item in items.EnumerateArray())
            {
                var id = item.GetProperty("id").GetString()!;
                var name = item.GetProperty("name").GetString()!;
                if (values.TryGetValue(id, out var value))
                    snapshot._byName[name] = new CurrencyQuote(id, name, value.Value, value.Week);
            }
        }
        return snapshot;
    }

    /// <summary>
    /// "sparkline": {"totalChange": -46.7, "data": [-27, -43, ..., -46.7]}: the change in percent since the start
    /// of the week, one point per day. The last point is now, so start = now / (1 + totalChange / 100).
    /// </summary>
    private static double[]? Week(JsonElement line, double now)
    {
        if (!line.TryGetProperty("sparkline", out var spark) || spark.ValueKind != JsonValueKind.Object) return null;
        if (!spark.TryGetProperty("totalChange", out var total) || total.ValueKind != JsonValueKind.Number) return null;
        if (!spark.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;

        var points = data.EnumerateArray().ToList();
        if (points.Count == 0 || points.Any(p => p.ValueKind != JsonValueKind.Number)) return null;
        var factor = 1 + total.GetDouble() / 100;
        if (factor <= 0) return null;
        var start = now / factor;
        return points.Select(p => start * (1 + p.GetDouble() / 100)).ToArray();
    }

    /// <summary>
    /// The average exalted value of one unit over the week. Each day uses the exalted price of that day.
    /// For the Exalted Orb it is the average exalted per divine. Null when a history is missing.
    /// </summary>
    public double? WeekAverageExalted(CurrencyQuote q)
    {
        var ex = Find(CurrencyText.ExaltedName)?.Week;
        if (ex is null) return null;
        if (q.Name == CurrencyText.ExaltedName) return ex.Average(e => 1 / e);
        var item = q.Name == CurrencyText.DivineName ? Enumerable.Repeat(1.0, ex.Count).ToArray() : q.Week;
        if (item is null || item.Count != ex.Count) return null;
        return item.Zip(ex, (i, e) => i / e).Average();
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
        var week = snapshot.WeekAverageExalted(q);
        if (q.Name == ExaltedName)
        {
            List<string> ex = [$"Exchange: {N(exPerDiv)} ex per div"];
            if (week is { } w) ex.Add($"7-day avg: {N(w)} ex per div{Change(exPerDiv, w)}");
            return ex;
        }

        var lines = new List<string> { $"Exchange: {Each(q.DivineValue, exPerDiv)}" };
        if (week is { } avg) lines.Add($"7-day avg: {Each(avg / exPerDiv, exPerDiv)}{Change(q.DivineValue * exPerDiv, avg)}");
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

    /// <summary>", now 33% lower" or ", now 12% higher". Empty when the change is under 1%.</summary>
    private static string Change(double now, double average)
    {
        var pct = (now / average - 1) * 100;
        if (Math.Abs(pct) < 1) return "";
        return $" · now {Math.Abs(pct):0}% {(pct < 0 ? "lower" : "higher")}";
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
