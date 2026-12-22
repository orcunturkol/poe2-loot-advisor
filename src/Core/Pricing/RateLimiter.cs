using System.Globalization;
using System.Net;
using System.Net.Http.Headers;

namespace LootAdvisor.Core.Pricing;

/// <summary>
/// Follows the trade site rate limits from the response headers:
///   X-Rate-Limit-Rules: Ip
///   X-Rate-Limit-Ip: 5:10:60,15:60:300      (max requests : period s : penalty s)
///   X-Rate-Limit-Ip-State: 1:10:0,1:60:0    (requests now : period s : active penalty s)
/// A request is refused (never queued) when it could reach a limit. One request is kept as a margin.
/// </summary>
public sealed class RateLimiter(TimeProvider time)
{
    private sealed class Policy
    {
        public List<(int Max, int Period)> Rules { get; } = [];
        public List<(int Count, int Period, DateTimeOffset At)> Server { get; } = [];
        public List<DateTimeOffset> Sent { get; } = [];
        public DateTimeOffset BlockedUntil { get; set; }
    }

    // Before the first response the limits are unknown: one request in 10 seconds.
    private const int UnknownPeriod = 10;

    private readonly Dictionary<string, Policy> _policies = [];
    private readonly Lock _lock = new();

    /// <summary>True: the request may be sent now, and it is counted.</summary>
    public bool TryAcquire(string policy)
    {
        lock (_lock)
        {
            var p = Get(policy);
            var now = time.GetUtcNow();
            if (now < p.BlockedUntil) return false;

            if (p.Rules.Count == 0)
            {
                if (p.Sent.Any(t => now - t < TimeSpan.FromSeconds(UnknownPeriod))) return false;
            }
            else
            {
                foreach (var (max, period) in p.Rules)
                {
                    var window = TimeSpan.FromSeconds(period);
                    var local = p.Sent.Count(t => now - t < window);
                    var server = p.Server.Where(s => s.Period == period && now - s.At < window)
                                         .Select(s => s.Count).DefaultIfEmpty(0).Max();
                    if (Math.Max(local, server) + 1 >= max) return false; // keep one request as a margin
                }
            }

            p.Sent.Add(now);
            var longest = p.Rules.Count == 0 ? UnknownPeriod : p.Rules.Max(r => r.Period);
            p.Sent.RemoveAll(t => now - t > TimeSpan.FromSeconds(longest));
            return true;
        }
    }

    /// <summary>Reads the limit headers of a response. A 429 or an active penalty blocks the policy.</summary>
    public void Update(string policy, HttpResponseHeaders headers, HttpStatusCode status)
    {
        lock (_lock)
        {
            var p = Get(policy);
            var now = time.GetUtcNow();

            if (Header(headers, "X-Rate-Limit-Rules") is { } ruleNames)
            {
                p.Rules.Clear();
                p.Server.Clear();
                foreach (var rule in ruleNames.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    foreach (var (a, b, _) in Triples(Header(headers, $"X-Rate-Limit-{rule}")))
                        p.Rules.Add((a, b));
                    foreach (var (count, period, penalty) in Triples(Header(headers, $"X-Rate-Limit-{rule}-State")))
                    {
                        p.Server.Add((count, period, now));
                        if (penalty > 0) Block(p, now.AddSeconds(penalty));
                    }
                }
            }

            if (status == HttpStatusCode.TooManyRequests)
            {
                var retry = headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(60);
                Block(p, now + retry);
            }
        }
    }

    public DateTimeOffset BlockedUntil(string policy)
    {
        lock (_lock) return Get(policy).BlockedUntil;
    }

    private static void Block(Policy p, DateTimeOffset until)
    {
        if (until > p.BlockedUntil) p.BlockedUntil = until;
    }

    private Policy Get(string name)
    {
        if (!_policies.TryGetValue(name, out var p)) _policies[name] = p = new Policy();
        return p;
    }

    private static string? Header(HttpResponseHeaders headers, string name) =>
        headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

    private static IEnumerable<(int, int, int)> Triples(string? value)
    {
        if (value is null) yield break;
        foreach (var part in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var n = part.Split(':');
            if (n.Length == 3
                && int.TryParse(n[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var a)
                && int.TryParse(n[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var b)
                && int.TryParse(n[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var c))
                yield return (a, b, c);
        }
    }
}
