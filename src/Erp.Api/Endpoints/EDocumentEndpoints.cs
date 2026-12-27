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
        app.MapPost("/orders/{id:int}/deliver", async (int id, DespatchInput r, ErpDb db, PlanningService planning, StockService stock, EDocumentService documents, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var order = await Order(id, db);
            if (order.DeliveredOn is not null) throw new RuleException("order_delivered");
            if (order.CancelledOn is not null) throw new RuleException("order_cancelled");
            var open = order.Quantity - order.DeliveredQuantity;
            var quantity = r.Quantity ?? open;
            if (quantity <= 0 || quantity > open || order.Item!.WholeUnits && quantity % 1 != 0) throw new RuleException("delivery_quantity");
            var despatch = await documents.WriteDespatch(order, quantity, r, user.DisplayName());
            order.DeliveredQuantity += quantity;
            if (quantity == open) order.DeliveredOn = planning.Today;
            await db.SaveChangesAsync(); // the movements refer to the despatch note
            await stock.CheckChosen(r.Lots, [order.ItemId]);
            if (!await stock.Take(order.ItemId, quantity, "delivery", order.Number, user.DisplayName(), r.Lots, r.WarehouseId, despatch.Id)) throw new RuleException("stock_short");
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { despatch.Id, despatch.Number };
        }).Requires(Permission.DeliverOrders);

        app.MapGet("/edocuments", async (ErpDb db, PlanningService planning, IEDocumentGateway gateway, ClaimsPrincipal user) =>
        {
            var money = user.Can(Permission.CreateInvoices) || user.Can(Permission.ViewCosts);
            var today = planning.Today;
            // Each delivery gets its own invoice.
            var delivered = (await db.Despatches.Where(d => d.Status != EDocumentStatus.Cancelled && !db.Invoices.Any(i => i.DespatchId == d.Id && i.Status != EDocumentStatus.Cancelled))
                .Select(d => new { d.OrderId, d.Id, d.Number, d.Quantity, d.IssuedAt, Order = d.Order!.Number, Customer = d.Order.Customer!.Name, d.Order.Customer.CountryCode, d.Order.Customer.PaymentDays, d.Order.Currency, d.Order.UnitPrice }).ToListAsync())
                .Select(d => new { d.OrderId, CancellationId = (int?)null, DespatchId = (int?)d.Id, Number = d.Order, Despatch = d.Number, d.Customer, d.CountryCode, d.PaymentDays, Date = DateOnly.FromDateTime(planning.Local(d.IssuedAt)), d.Currency, Net = d.Quantity * d.UnitPrice });
            var cancelled = await db.Cancellations.Where(c => c.Charges.Any() && !db.Invoices.Any(i => i.CancellationId == c.Id && i.Status != EDocumentStatus.Cancelled))
                .Select(c => new { c.OrderId, CancellationId = (int?)c.Id, DespatchId = (int?)null, c.Order!.Number, Despatch = "", Customer = c.Order.Customer!.Name, c.Order.Customer.CountryCode, c.Order.Customer.PaymentDays, c.Date, c.Order.Currency, Net = c.Charges.Sum(x => x.Quantity * x.UnitPrice) }).ToListAsync();
            return new
            {
                gateway.Connected,
                // An invoice is due within 7 days of the delivery.
                ToInvoice = money ? delivered.Concat(cancelled).OrderBy(x => x.Date).Select(x => new { x.OrderId, x.CancellationId, x.DespatchId, x.Number, x.Despatch, x.Customer, x.CountryCode, x.PaymentDays, x.Date, x.Currency, x.Net, LastDay = x.Date.AddDays(7), Late = x.Date.AddDays(7) < today }) : null,
                Invoices = money ? await db.Invoices.OrderByDescending(i => i.Id).Select(i => new
                {
                    i.Id, i.Number, i.Kind, Order = i.Order!.Number, Customer = i.Order.Customer!.Name, i.IssuedAt, i.Currency, i.Net, i.Vat, i.Total, i.ExchangeRate, i.DueDate, i.Status, i.StatusNote, ForCancellation = i.CancellationId != null, i.CreatedBy,
                }).ToListAsync() : null,
                Despatches = await db.Despatches.OrderByDescending(d => d.Id).Select(d => new
                {
                    d.Id, d.Number, Order = d.Order!.Number, Customer = d.Order.Customer!.Name, d.Order.ItemId, d.Quantity, OrderQuantity = d.Order.Quantity, d.IssuedAt, d.LeavesAt, d.Plate, d.CarrierName, d.Status, d.StatusNote, d.CreatedBy,
                    Invoiced = db.Invoices.Any(i => i.DespatchId == d.Id && i.Status != EDocumentStatus.Cancelled),
                }).ToListAsync(),
            };
        });

        async Task<object> InvoiceDelivery(int orderId, int? despatchId, InvoiceInput r, ErpDb db, EDocumentService documents, ClaimsPrincipal user)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var order = await Order(orderId, db);
            var deliveries = await db.Despatches.Where(d => d.OrderId == orderId && d.Status != EDocumentStatus.Cancelled && (despatchId == null || d.Id == despatchId)).OrderBy(d => d.Id).ToListAsync();
            if (deliveries.Count == 0) throw new RuleException("order_not_delivered");
            var invoiced = await db.Invoices.Where(i => i.OrderId == orderId && i.DespatchId != null && i.Status != EDocumentStatus.Cancelled).Select(i => i.DespatchId!.Value).ToListAsync();
            var despatch = deliveries.FirstOrDefault(d => !invoiced.Contains(d.Id)) ?? throw new RuleException("already_invoiced");
            var invoice = await documents.WriteInvoice(order, despatch, null, r, user.DisplayName());
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { invoice.Id, invoice.Number };
        }
        // Without a chosen delivery, the oldest one that has no invoice yet.
        app.MapPost("/orders/{id:int}/invoice", (int id, InvoiceInput r, ErpDb db, EDocumentService documents, ClaimsPrincipal user) => InvoiceDelivery(id, null, r, db, documents, user)).Requires(Permission.CreateInvoices);
        app.MapPost("/orders/{id:int}/despatches/{despatchId:int}/invoice", (int id, int despatchId, InvoiceInput r, ErpDb db, EDocumentService documents, ClaimsPrincipal user) => InvoiceDelivery(id, despatchId, r, db, documents, user)).Requires(Permission.CreateInvoices);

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
            var invoice = await documents.WriteInvoice(await Order(cancellation.OrderId, db), null, cancellation, r, user.DisplayName());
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
        group.MapPost("/cancel", async (int id, ErpDb db, StockService stock, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            await db.LockMoney();
            var doc = await Find(id, db);
            if (doc.Status != EDocumentStatus.Ready) throw new RuleException("edoc_status");
            if (doc is Invoice && await db.Set<PaymentUse>().AnyAsync(u => u.InvoiceId == id)) throw new RuleException("money_linked");
            if (doc is Despatch despatch)
            {
                if (await db.Invoices.AnyAsync(i => i.DespatchId == id && i.Status != EDocumentStatus.Cancelled)) throw new RuleException("already_invoiced");
                if (await db.Returns.AnyAsync(x => x.OrderId == doc.OrderId)) throw new RuleException("already_returned");
                var order = doc.Order!;
                order.DeliveredOn = null;
                order.DeliveredQuantity -= despatch.Quantity;
                await stock.TakeBack(order, despatch, user.DisplayName());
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
