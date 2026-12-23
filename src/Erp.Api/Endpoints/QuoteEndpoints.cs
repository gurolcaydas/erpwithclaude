using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record QuoteLineInput(int ItemId, decimal Quantity, decimal UnitPrice);
public record QuoteInput(int CustomerId, DateOnly ValidUntil, string Currency, DateOnly DeliveryDate, int DeliveryDays, Incoterm Terms, decimal OriginCharges, decimal Freight,
    decimal Insurance, decimal ImportDutyPct, decimal ImportFees, string Note, List<QuoteLineInput> Lines);
public record QuotePriceRequest(QuoteInput Quote, decimal TargetMarginPct);
public record QuoteStatusChange(QuoteStatus Status);

public static class QuoteEndpoints
{
    public static void MapQuotes(this IEndpointRouteBuilder app)
    {
        var quotes = app.MapGroup("/quotes").Requires(Permission.CreateOrders);

        quotes.MapGet("", async (ErpDb db) => await db.Quotes.OrderByDescending(q => q.Id).Select(q => new
        {
            q.Id, q.Number, q.CustomerId, Customer = q.Customer!.Name, q.Status, q.Date, q.ValidUntil, q.Currency, q.DeliveryDate, q.DeliveryDays, q.Terms,
            q.OriginCharges, q.Freight, q.Insurance, q.ImportDutyPct, q.ImportFees, q.Note, q.CreatedBy, Email = q.Customer.Email,
            Lines = q.Lines.OrderBy(l => l.Id).Select(l => new { l.ItemId, l.Quantity, l.UnitPrice }).ToList(),
            Orders = db.Orders.Where(o => o.QuoteId == q.Id).OrderBy(o => o.Id).Select(o => o.Number).ToList(),
        }).AsSplitQuery().ToListAsync());

        // Cost, suggested price and possible date, without saving anything.
        quotes.MapPost("/price", async (QuotePriceRequest r, PlanningService planning, ClaimsPrincipal user) =>
        {
            var q = r.Quote;
            if (q.Lines.Count == 0 || q.Lines.Any(l => l.Quantity <= 0 || l.UnitPrice < 0) || r.TargetMarginPct is < 0 or >= 100) throw new RuleException("quote_invalid");
            var data = await planning.Load();
            if (q.Lines.Any(l => data.Items.All(i => i.Id != l.ItemId))) throw new RuleException("quote_invalid");
            var before = Planner.Run(data, planning.Today);
            // The new lines wait behind the orders we already promised.
            var last = data.Orders.Select(o => o.PromisedDate).Append(q.DeliveryDate).Max();
            var asked = q.Lines.Select((l, i) => new OrderDemand(-1 - i, $"?{i + 1}", "", l.ItemId, l.Quantity, l.UnitPrice, q.Currency, q.DeliveryDate, q.DeliveryDate, q.DeliveryDays, 0, 0,
                new DeliveryCharges(q.Terms, q.Currency, 0, 0, 0, 0, 0))).ToList();
            var onDate = Planner.Run(data with { Orders = [.. data.Orders, .. asked] }, planning.Today);
            var behind = Planner.Run(data with { Orders = [.. data.Orders, .. asked.Select(o => o with { PromisedDate = last.AddDays(1) })] }, planning.Today, null);
            try
            {
                var costing = new Costing(data, planning.Today);
                var rate = costing.ToTry(1, q.Currency);
                var costs = q.Lines.Select(l => costing.Cost(l.ItemId, l.Quantity).Total).ToList();
                var charges = costing.Selling(new DeliveryCharges(q.Terms, q.Currency, q.OriginCharges, q.Freight, q.Insurance, 0, q.ImportFees), 0).Total;
                var duty = q.Terms.SellerPaysImport() ? q.ImportDutyPct / 100 : 0;
                if (1 - r.TargetMarginPct / 100 - duty <= 0) throw new RuleException("quote_margin");
                return new
                {
                    Lines = q.Lines.Select((l, i) =>
                    {
                        var cost = costs[i] + (costs.Sum() == 0 ? 0 : charges * costs[i] / costs.Sum());
                        var revenue = l.Quantity * l.UnitPrice * rate;
                        return new
                        {
                            CostTry = cost, UnitCost = Math.Round(cost / l.Quantity / rate, 2),
                            SuggestedPrice = Math.Ceiling(cost / (1 - r.TargetMarginPct / 100 - duty) / l.Quantity / rate * 100) / 100,
                            MarginPct = revenue == 0 ? (decimal?)null : (revenue * (1 - duty) - cost) / revenue * 100,
                        };
                    }).ToList(),
                    ExpectedDate = onDate.Orders.Where(o => o.OrderId < 0).Max(o => o.ExpectedDate),
                    // Dates that hold if every order we already have goes first.
                    SafeDate = behind.Orders.Where(o => o.OrderId < 0).Max(o => o.ExpectedDate),
                    Delays = onDate.Orders.Join(before.Orders, a => a.OrderId, b => b.OrderId, (a, b) => new { a.Number, a.Customer, Before = b.ExpectedDate, After = a.ExpectedDate }).Where(x => x.After > x.Before).ToList(),
                };
            }
            catch (MissingCostDataException e) { throw new RuleException("price_missing", e.Message); }
        }).Requires(Permission.ViewCosts);

        quotes.MapPost("", async (QuoteInput r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var quote = new Quote { Number = $"QT-{await db.NextNumber("quote_no")}", Date = planning.Today, Currency = r.Currency, CreatedBy = user.DisplayName() };
            await Fill(quote, r, db, planning.Today);
            db.Add(quote);
            await db.SaveChangesAsync();
            return new { quote.Id, quote.Number };
        });

        quotes.MapPut("/{id:int}", async (int id, QuoteInput r, ErpDb db, PlanningService planning) =>
        {
            var quote = await Find(id, db);
            if (quote.Status != QuoteStatus.Draft) throw new RuleException("quote_not_draft");
            quote.Lines.Clear();
            await Fill(quote, r, db, planning.Today);
            await db.SaveChangesAsync();
        });

        // Back to Draft opens a sent quote for changes.
        quotes.MapPost("/{id:int}/status", async (int id, QuoteStatusChange r, ErpDb db) =>
        {
            var quote = await Find(id, db);
            if (quote.Status == QuoteStatus.Accepted || r.Status == QuoteStatus.Accepted) throw new RuleException("quote_accepted");
            quote.Status = r.Status;
            await db.SaveChangesAsync();
        });

        quotes.MapPost("/{id:int}/accept", async (int id, ErpDb db, PlanningService planning) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var quote = await Find(id, db);
            if (quote.Status is QuoteStatus.Accepted or QuoteStatus.Declined) throw new RuleException("quote_accepted");
            if (quote.ValidUntil < planning.Today) throw new RuleException("quote_expired");
            var total = quote.Lines.Sum(l => l.Quantity * l.UnitPrice);
            var orders = new List<CustomerOrder>();
            foreach (var l in quote.Lines.OrderBy(l => l.Id))
            {
                var share = l.Quantity * l.UnitPrice / total;
                orders.Add(new CustomerOrder
                {
                    Number = $"SO-{await db.NextNumber("order_no")}", CustomerId = quote.CustomerId, QuoteId = id, OrderDate = planning.Today, ItemId = l.ItemId, Quantity = l.Quantity, UnitPrice = l.UnitPrice,
                    Currency = quote.Currency, RequestedDate = quote.DeliveryDate, PromisedDate = quote.DeliveryDate, DeliveryDays = quote.DeliveryDays, Terms = quote.Terms,
                    OriginCharges = Math.Round(quote.OriginCharges * share, 2), Freight = Math.Round(quote.Freight * share, 2), Insurance = Math.Round(quote.Insurance * share, 2),
                    ImportDutyPct = quote.ImportDutyPct, ImportFees = Math.Round(quote.ImportFees * share, 2),
                });
            }
            db.AddRange(orders);
            quote.Status = QuoteStatus.Accepted;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { Orders = orders.Select(o => o.Number) };
        });

        quotes.MapGet("/{id:int}/document.{format}", async (int id, string format, string? lang, DocumentBuilder documents) => SupplyEndpoints.File(await documents.Quote(id, lang), format));
    }

    private static async Task<Quote> Find(int id, ErpDb db) => await db.Quotes.Include(q => q.Lines).SingleOrDefaultAsync(q => q.Id == id) ?? throw new NotFoundException();

    private static async Task Fill(Quote q, QuoteInput r, ErpDb db, DateOnly today)
    {
        if (r.Lines.Count == 0 || r.Lines.Any(l => l.Quantity <= 0 || l.UnitPrice <= 0) || r.ValidUntil < today || r.DeliveryDate < today || r.DeliveryDays is < 0 or > 365
            || r.OriginCharges < 0 || r.Freight < 0 || r.Insurance < 0 || r.ImportDutyPct < 0 || r.ImportFees < 0) throw new RuleException("quote_invalid");
        if (!await db.Customers.AnyAsync(c => c.Id == r.CustomerId)) throw new RuleException("quote_invalid");
        var ids = r.Lines.Select(l => l.ItemId).Distinct().ToList();
        if (await db.Items.CountAsync(i => ids.Contains(i.Id)) != ids.Count) throw new RuleException("quote_invalid");
        await OrderEndpoints.CheckCurrency(db, r.Currency);
        (q.CustomerId, q.ValidUntil, q.Currency, q.DeliveryDate, q.DeliveryDays, q.Terms, q.Note) = (r.CustomerId, r.ValidUntil, r.Currency, r.DeliveryDate, r.DeliveryDays, r.Terms, r.Note.Trim());
        (q.OriginCharges, q.Freight, q.Insurance, q.ImportDutyPct, q.ImportFees) = (r.OriginCharges, r.Freight, r.Insurance, r.ImportDutyPct, r.ImportFees);
        foreach (var l in r.Lines) q.Lines.Add(new QuoteLine { ItemId = l.ItemId, Quantity = l.Quantity, UnitPrice = l.UnitPrice });
    }
}
