namespace Erp.Core;

/// <param name="CustomerId">Null for the general price list.</param>
/// <param name="ValidTo">Exclusive. Null means still valid.</param>
public sealed record SalesPriceTier(int Id, int? CustomerId, decimal MinQuantity, decimal Price, string Currency, DateOnly ValidFrom, DateOnly? ValidTo);

/// <param name="Price">For one stock unit, in the currency asked for.</param>
/// <param name="Source">The list line it comes from.</param>
/// <param name="Rate">Set when the line is in another currency: one unit of it in the currency asked for.</param>
public sealed record FoundPrice(decimal Price, SalesPriceTier Source, decimal? Rate);

/// <summary>
/// Finds what one customer pays. The customer's own agreement goes before the general list, and a price agreed in the
/// currency asked for goes before one that has to be converted. Among those, the highest quantity step reached
/// applies. When several could be converted, a foreign currency goes before lira, because lira prices age faster.
/// </summary>
public static class SalesPricing
{
    /// <param name="toTry">One unit of a currency in TRY, or null when no rate is known.</param>
    public static FoundPrice? Find(IEnumerable<SalesPriceTier> prices, int? customerId, decimal quantity, string currency, DateOnly date, Func<string, decimal?> toTry)
    {
        var usable = prices.Where(p => (p.CustomerId is null || p.CustomerId == customerId) && p.MinQuantity <= quantity && Validity.Covers(p.ValidFrom, p.ValidTo, date))
            .OrderByDescending(p => p.CustomerId is not null).ThenByDescending(p => p.Currency == currency).ThenByDescending(p => p.MinQuantity).ThenByDescending(p => p.Currency != "TRY").ThenBy(p => p.Currency, StringComparer.Ordinal);
        foreach (var p in usable)
        {
            if (p.Currency == currency) return new(p.Price, p, null);
            if (toTry(p.Currency) is not { } from || toTry(currency) is not { } to || to == 0) continue;
            return new(Math.Round(p.Price * from / to, 2, MidpointRounding.AwayFromZero), p, Math.Round(from / to, 6));
        }
        return null;
    }
}
