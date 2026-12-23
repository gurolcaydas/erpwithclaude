using System.Security.Claims;
using System.Text;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public static class EDocumentEndpoints
{
    public static void MapEDocuments(this IEndpointRouteBuilder app)
    {
        // Leaves the stock and gets its e-İrsaliye in one step, so goods never go out without a document.
        app.MapPost("/orders/{id:int}/deliver", async (int id, DespatchInput r, ErpDb db, PlanningService planning, EDocumentService documents, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var order = await Order(id, db);
            if (order.DeliveredOn is not null) throw new RuleException("order_delivered");
            if (order.CancelledOn is not null) throw new RuleException("order_cancelled");
            if (await planning.StockOf(order.ItemId) < order.Quantity) throw new RuleException("stock_short");
            var despatch = await documents.WriteDespatch(order, r, user.DisplayName());
            order.DeliveredOn = planning.Today;
            db.Add(new StockMovement { ItemId = order.ItemId, Quantity = -order.Quantity, Reason = "delivery", Reference = order.Number, CreatedBy = user.DisplayName(), At = planning.Now });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { despatch.Id, despatch.Number };
        }).Requires(Permission.DeliverOrders);

        app.MapGet("/edocuments", async (ErpDb db, PlanningService planning, IEDocumentGateway gateway, ClaimsPrincipal user) =>
        {
            var money = user.Can(Permission.CreateInvoices) || user.Can(Permission.ViewCosts);
            var today = planning.Today;
            var delivered = await db.Orders.Where(o => o.DeliveredOn != null && !db.Invoices.Any(i => i.OrderId == o.Id && i.CancellationId == null && i.Status != EDocumentStatus.Cancelled))
                .Select(o => new { OrderId = o.Id, CancellationId = (int?)null, o.Number, Customer = o.Customer!.Name, o.Customer.CountryCode, o.Customer.PaymentDays, Date = o.DeliveredOn!.Value, o.Currency, Net = o.Quantity * o.UnitPrice }).ToListAsync();
            var cancelled = await db.Cancellations.Where(c => c.Charges.Any() && !db.Invoices.Any(i => i.CancellationId == c.Id && i.Status != EDocumentStatus.Cancelled))
                .Select(c => new { c.OrderId, CancellationId = (int?)c.Id, c.Order!.Number, Customer = c.Order.Customer!.Name, c.Order.Customer.CountryCode, c.Order.Customer.PaymentDays, c.Date, c.Order.Currency, Net = c.Charges.Sum(x => x.Quantity * x.UnitPrice) }).ToListAsync();
            return new
            {
                gateway.Connected,
                // An invoice is due within 7 days of the delivery.
                ToInvoice = money ? delivered.Concat(cancelled).OrderBy(x => x.Date).Select(x => new { x.OrderId, x.CancellationId, x.Number, x.Customer, x.CountryCode, x.PaymentDays, x.Date, x.Currency, x.Net, LastDay = x.Date.AddDays(7), Late = x.Date.AddDays(7) < today }) : null,
                Invoices = money ? await db.Invoices.OrderByDescending(i => i.Id).Select(i => new
                {
                    i.Id, i.Number, i.Kind, Order = i.Order!.Number, Customer = i.Order.Customer!.Name, i.IssuedAt, i.Currency, i.Net, i.Vat, i.Total, i.ExchangeRate, i.DueDate, i.Status, i.StatusNote, ForCancellation = i.CancellationId != null, i.CreatedBy,
                }).ToListAsync() : null,
                Despatches = await db.Despatches.OrderByDescending(d => d.Id).Select(d => new
                {
                    d.Id, d.Number, Order = d.Order!.Number, Customer = d.Order.Customer!.Name, d.IssuedAt, d.LeavesAt, d.Plate, d.CarrierName, d.Status, d.StatusNote, d.CreatedBy,
                    Invoiced = db.Invoices.Any(i => i.OrderId == d.OrderId && i.CancellationId == null && i.Status != EDocumentStatus.Cancelled),
                }).ToListAsync(),
            };
        });

        app.MapPost("/orders/{id:int}/invoice", async (int id, InvoiceInput r, ErpDb db, EDocumentService documents, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var order = await Order(id, db);
            if (order.DeliveredOn is null) throw new RuleException("order_not_delivered");
            if (await db.Invoices.AnyAsync(i => i.OrderId == id && i.CancellationId == null && i.Status != EDocumentStatus.Cancelled)) throw new RuleException("already_invoiced");
            var invoice = await documents.WriteInvoice(order, null, r, user.DisplayName());
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { invoice.Id, invoice.Number };
        }).Requires(Permission.CreateInvoices);

        // Finance checks the charges here before they become an invoice.
        app.MapPut("/cancellations/{id:int}/charges", async (int id, List<ChargeInput> r, ErpDb db) =>
        {
            var c = await Uninvoiced(id, db);
            c.Charges.Clear();
            c.Charges.AddRange(OrderEndpoints.Charges(r));
            await db.SaveChangesAsync();
        }).Requires(Permission.CreateInvoices);

        app.MapPost("/cancellations/{id:int}/invoice", async (int id, InvoiceInput r, ErpDb db, EDocumentService documents, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var cancellation = await Uninvoiced(id, db);
            var invoice = await documents.WriteInvoice(await Order(cancellation.OrderId, db), cancellation, r, user.DisplayName());
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { invoice.Id, invoice.Number };
        }).Requires(Permission.CreateInvoices);

        Map(app.MapGroup("/invoices/{id:int}").Requires(Permission.CreateInvoices), async (id, db) => await db.Invoices.Include(i => i.Order!.Customer).SingleOrDefaultAsync(i => i.Id == id));
        Map(app.MapGroup("/despatches/{id:int}").Requires(Permission.DeliverOrders), async (id, db) => await db.Despatches.Include(i => i.Order!.Customer).SingleOrDefaultAsync(i => i.Id == id));
        app.MapGet("/invoices/{id:int}/document.{format}", async (int id, string format, string? lang, DocumentBuilder documents) => SupplyEndpoints.File(await documents.Invoice(id, lang), format)).Requires(Permission.CreateInvoices);
        app.MapGet("/despatches/{id:int}/document.{format}", async (int id, string format, string? lang, DocumentBuilder documents) => SupplyEndpoints.File(await documents.Despatch(id, lang), format)).Requires(Permission.DeliverOrders);
    }

    private static void Map(RouteGroupBuilder group, Func<int, ErpDb, Task<EDocument?>> find)
    {
        async Task<EDocument> Find(int id, ErpDb db) => await find(id, db) ?? throw new NotFoundException();
        group.MapGet("/xml", async (int id, ErpDb db) => await Find(id, db) is var d ? Results.File(Encoding.UTF8.GetBytes(d.Xml), "application/xml", $"{d.Number}.xml") : null);
        group.MapPost("/send", async (int id, ErpDb db, EDocumentService documents, CancellationToken cancel) => await documents.Send(await Find(id, db), cancel));
        group.MapPost("/refresh", async (int id, ErpDb db, EDocumentService documents, CancellationToken cancel) => await documents.Refresh(await Find(id, db), cancel));

        // Only before sending. The number stays used, so the series has no gap.
        group.MapPost("/cancel", async (int id, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            await db.LockMoney();
            var doc = await Find(id, db);
            if (doc.Status != EDocumentStatus.Ready) throw new RuleException("edoc_status");
            if (doc is Invoice && await db.Set<PaymentUse>().AnyAsync(u => u.InvoiceId == id)) throw new RuleException("money_linked");
            if (doc is Despatch)
            {
                if (await db.Invoices.AnyAsync(i => i.OrderId == doc.OrderId && i.CancellationId == null && i.Status != EDocumentStatus.Cancelled)) throw new RuleException("already_invoiced");
                var order = doc.Order!;
                order.DeliveredOn = null;
                db.Add(new StockMovement { ItemId = order.ItemId, Quantity = order.Quantity, Reason = "delivery_cancelled", Reference = order.Number, CreatedBy = user.DisplayName(), At = planning.Now });
            }
            doc.Status = EDocumentStatus.Cancelled;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        });
    }

    private static async Task<CustomerOrder> Order(int id, ErpDb db) =>
        await db.Orders.Include(o => o.Customer).Include(o => o.Item).SingleOrDefaultAsync(o => o.Id == id) ?? throw new NotFoundException();

    private static async Task<OrderCancellation> Uninvoiced(int id, ErpDb db)
    {
        var c = await db.Cancellations.Include(x => x.Charges).SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
        return await db.Invoices.AnyAsync(i => i.CancellationId == id && i.Status != EDocumentStatus.Cancelled) ? throw new RuleException("already_invoiced") : c;
    }
}
