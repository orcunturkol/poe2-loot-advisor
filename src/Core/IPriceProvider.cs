namespace LootAdvisor.Core;

public sealed record ListingPrice(decimal Amount, string Currency);

/// <summary>The cheapest listings of similar items. Problem is set when no price could be read.</summary>
public sealed record PriceResult(int Total, IReadOnlyList<ListingPrice> Prices, string? Problem = null)
{
    public static PriceResult Fail(string problem) => new(0, [], problem);
}

public interface IPriceProvider
{
    Task<PriceResult> GetPriceAsync(Item item, Rules rules, CancellationToken cancellationToken = default);
}
