using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

/// <param name="CustomerId">Empty for the general price list.</param>
/// <param name="LastDay">Last day the price holds. Empty means until a new price is entered.</param>
public record SalesPriceInput(int ItemId, int? CustomerId, decimal MinQuantity, decimal Price, string Currency, DateOnly ValidFrom, DateOnly? LastDay);

/// <summary>What we ask for our products, in any currency, for everyone or for one customer.</summary>
public static class PriceEndpoints
{
    public static void MapPrices(this IEndpointRouteBuilder app)
    {
        app.MapGet("/sales-prices", async (int? itemId, ErpDb db) => await db.SalesPrices.Where(p => itemId == null || p.ItemId == itemId)
            .OrderBy(p => p.Item!.Code).ThenBy(p => p.CustomerId != null).ThenBy(p => p.Customer!.Name).ThenBy(p => p.Currency).ThenBy(p => p.MinQuantity).ThenBy(p => p.ValidFrom)
            .Select(p => new { p.Id, p.ItemId, p.CustomerId, Customer = p.Customer!.Name, p.MinQuantity, p.Price, p.Currency, p.ValidFrom, p.ValidTo }).ToListAsync()).RequiresOneOf(Permission.CreateOrders, Permission.ManageSalesPrices, Permission.ViewCosts);

        // The price for one customer today, converted when it was agreed in another currency.
        app.MapGet("/sales-prices/find", async (int itemId, int? customerId, decimal quantity, string currency, ErpDb db, PlanningService planning) =>
        {
            var rates = await Rates(db, planning.Today);
            var prices = await db.SalesPrices.Where(p => p.ItemId == itemId).Select(p => new SalesPriceTier(p.Id, p.CustomerId, p.MinQuantity, p.Price, p.Currency, p.ValidFrom, p.ValidTo)).ToListAsync();
            var found = SalesPricing.Find(prices, customerId, quantity, currency, planning.Today, c => rates.TryGetValue(c, out var rate) ? rate : null);
            return new
            {
                Found = found is null ? null : new { found.Price, Own = found.Source.CustomerId is not null, found.Source.MinQuantity, ListPrice = found.Source.Price, ListCurrency = found.Source.Currency, found.Rate },
            };
        }).Requires(Permission.CreateOrders);

        var g = app.MapGroup("/sales-prices").Requires(Permission.ManageSalesPrices);
        g.MapPost("", async (SalesPriceInput r, ErpDb db) =>
        {
            if (r.MinQuantity < 0 || r.Price <= 0 || !await db.Items.AnyAsync(i => i.Id == r.ItemId) || r.CustomerId is not null && !await db.Customers.AnyAsync(c => c.Id == r.CustomerId)) throw new RuleException("price_invalid");
            if (r.LastDay < r.ValidFrom) throw new RuleException("price_dates");
            await OrderEndpoints.CheckCurrency(db, r.Currency);
            var same = await db.SalesPrices.Where(p => p.ItemId == r.ItemId && p.CustomerId == r.CustomerId && p.MinQuantity == r.MinQuantity && p.Currency == r.Currency).ToListAsync();
            RecordEndpoints.Replace(same, r.ValidFrom, p => p.ValidFrom, p => p.ValidTo, (p, to) => p.ValidTo = to);
            db.Add(new SalesPrice { ItemId = r.ItemId, CustomerId = r.CustomerId, MinQuantity = r.MinQuantity, Price = r.Price, Currency = r.Currency, ValidFrom = r.ValidFrom, ValidTo = r.LastDay?.AddDays(1) });
            await db.SaveChangesAsync();
        });
        g.MapPut("/{id:int}", async (int id, PriceEnd r, ErpDb db) =>
        {
            var price = await db.SalesPrices.FindAsync(id) ?? throw new NotFoundException();
            if (r.LastDay < price.ValidFrom) throw new RuleException("price_dates");
            var next = await db.SalesPrices.Where(p => p.ItemId == price.ItemId && p.CustomerId == price.CustomerId && p.MinQuantity == price.MinQuantity && p.Currency == price.Currency && p.Id > id).MinAsync(p => (DateOnly?)p.ValidFrom);
            if (next is not null && (r.LastDay is null || r.LastDay >= next)) throw new RuleException("price_later_exists");
            price.ValidTo = r.LastDay?.AddDays(1);
            await db.SaveChangesAsync();
        });
    }

    /// <summary>One unit of each currency in TRY on a day.</summary>
    public static async Task<Dictionary<string, decimal>> Rates(ErpDb db, DateOnly day)
    {
        var rates = await db.ExchangeRates.Where(r => r.ValidFrom <= day && (r.ValidTo == null || r.ValidTo > day)).ToDictionaryAsync(r => r.Currency, r => r.RateToTry);
        rates["TRY"] = 1;
        return rates;
    }
}
