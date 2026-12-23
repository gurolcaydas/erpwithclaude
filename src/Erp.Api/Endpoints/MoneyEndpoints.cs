using System.Security.Claims;
using Erp.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record BillInput(string Number, int? CustomerId, int? SupplierId, int? PurchaseOrderId, DateOnly Date, DateOnly DueDate, string Currency, decimal Net, decimal Vat, string Note);
/// <param name="Kind">Invoice or Bill.</param>
/// <param name="Amount">Settled, in the currency of the invoice or bill.</param>
/// <param name="Taken">Taken from the payment, in its currency.</param>
public record UseInput(string Kind, int Id, decimal Amount, decimal Taken);
public record PaymentInput(bool Incoming, int? CustomerId, int? SupplierId, DateOnly Date, decimal Amount, string Currency, PaymentMethod Method, string Reference, string Note, List<UseInput> Uses);
public record PaymentCancel(string Reason);
/// <param name="Reference">The number of the return invoice the customer wrote.</param>
public record ReturnCredit(decimal Amount, DateOnly Date, string Reference);

/// <summary>What customers owe us and what we owe suppliers. It keeps records and never moves money.</summary>
public static class MoneyEndpoints
{
    private const int ForecastWeeks = 8;

    public static void MapMoney(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/money").Requires(Permission.ManageMoney);

        g.MapGet("", async (ErpDb db, MoneyService money, PlanningService planning) =>
        {
            var book = await money.Load();
            var today = planning.Today;
            var rates = await db.ExchangeRates.Where(r => r.ValidFrom <= today && (r.ValidTo == null || r.ValidTo > today)).ToDictionaryAsync(r => r.Currency, r => r.RateToTry);
            rates["TRY"] = 1;
            var open = book.Documents.Where(d => d.Open > 0).ToList();
            var accounts = book.Lines.GroupBy(l => (l.CustomerId, l.SupplierId, l.Currency)).Select(x =>
            {
                var own = open.Where(d => (d.CustomerId, d.SupplierId, d.Currency) == x.Key).ToList();
                return new
                {
                    x.Key.CustomerId, x.Key.SupplierId, x.Key.Currency, Balance = x.Sum(l => l.Amount), Open = own.Sum(d => d.Open), Overdue = own.Where(d => d.DaysLate > 0).Sum(d => d.Open),
                    Advance = book.Payments.Where(p => (p.CustomerId, p.SupplierId, p.Currency) == x.Key).Sum(p => book.Free.GetValueOrDefault(p.Id)),
                    LongestLate = own.Select(d => d.DaysLate).DefaultIfEmpty(0).Max(),
                };
            }).Where(a => a.Balance != 0 || a.Open != 0 || a.Advance != 0).ToList();

            decimal Sum(IEnumerable<MoneyDocument> list) => Math.Round(list.Sum(d => d.Open * rates.GetValueOrDefault(d.Currency)), 2);
            object Side(bool customers)
            {
                var own = open.Where(d => d.CustomerId is not null == customers).ToList();
                return new { Open = Sum(own), Overdue = Sum(own.Where(d => d.DaysLate > 0)), Next7Days = Sum(own.Where(d => d.DaysLate == 0 && d.DueDate < today.AddDays(7))) };
            }
            var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            var received = await db.PurchaseOrders.AsNoTracking().Include(p => p.Supplier).Include(p => p.Lines).ThenInclude(l => l.Shipments).AsSplitQuery().ToListAsync();
            var sentBack = await db.Inspections.Where(i => i.PurchaseOrderLineId != null && i.Action == RejectAction.ReturnToSupplier).GroupBy(i => i.PurchaseOrderLineId!.Value).Select(x => new { x.Key, Quantity = x.Sum(i => i.Rejected) }).ToDictionaryAsync(x => x.Key, x => x.Quantity);
            var billed = book.Documents.Where(d => d.PurchaseOrderId is not null).GroupBy(d => (d.PurchaseOrderId!.Value, d.Currency)).ToDictionary(x => x.Key, x => x.Sum(d => d.Net));
            return new
            {
                Customers = Side(true), Suppliers = Side(false), Accounts = accounts, book.Documents,
                Payments = book.Payments.Select(p => new
                {
                    p.Id, p.Number, p.Incoming, p.CustomerId, p.SupplierId, Party = p.Customer?.Name ?? p.Supplier!.Name, p.Date, p.Amount, p.Currency, p.Method, p.Reference, p.Note, p.CreatedBy, p.CancelledOn, p.CancelReason,
                    Free = book.Free.GetValueOrDefault(p.Id),
                    Uses = p.Uses.Select(u => new { u.Id, MoneyService.Key(u).Kind, Document = book.Documents.First(d => (d.Kind, d.Id) == MoneyService.Key(u)).Number, u.Amount, u.Taken }),
                }),
                // By due date. Overdue money is counted in the first week.
                Forecast = Enumerable.Range(0, ForecastWeeks).Select(w =>
                {
                    var from = monday.AddDays(7 * w);
                    var due = open.Where(d => (w == 0 || d.DueDate >= from) && d.DueDate < from.AddDays(7)).ToList();
                    return new { WeekStart = from, In = Sum(due.Where(d => d.CustomerId is not null)), Out = Sum(due.Where(d => d.SupplierId is not null)) };
                }),
                Rates = rates, MissingRates = open.Select(d => d.Currency).Distinct().Where(c => !rates.ContainsKey(c)),
                // Goods that arrived and were not sent back, less what the supplier has billed for them.
                ToBill = received.SelectMany(p => p.Lines.GroupBy(l => l.Currency).Select(x => new
                {
                    PurchaseOrderId = p.Id, p.Number, p.SupplierId, Supplier = p.Supplier!.Name, p.Supplier.PaymentDays, Currency = x.Key,
                    Net = Math.Round(x.Sum(l => (l.Shipments.Sum(s => s.ReceivedQuantity) - sentBack.GetValueOrDefault(l.Id)) * l.UnitPrice), 2) - billed.GetValueOrDefault((p.Id, x.Key)),
                })).Where(x => x.Net > 0),
            };
        });

        g.MapGet("/statement", async (int? customerId, int? supplierId, MoneyService money) =>
            (await money.Load()).Lines.Where(l => l.CustomerId == customerId && l.SupplierId == supplierId).Select(l => new { l.Date, l.Kind, l.Number, l.Currency, l.Amount }));
        g.MapGet("/statement/document.{format}", async (string format, int? customerId, int? supplierId, string? lang, MoneyService money, DocumentBuilder documents) =>
            SupplyEndpoints.File(await documents.Statement(money, customerId, supplierId, lang), format));

        g.MapPost("/bills", async (BillInput r, ErpDb db, ClaimsPrincipal user) =>
        {
            await using var tx = await Begin(db);
            var bill = new Bill { Number = "", Currency = "", CreatedBy = user.DisplayName() };
            await Fill(bill, r, db);
            db.Add(bill);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { bill.Id };
        });
        g.MapPut("/bills/{id:int}", async (int id, BillInput r, ErpDb db) =>
        {
            await using var tx = await Begin(db);
            await Fill(await Unpaid(id, db), r, db);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        });
        g.MapPost("/bills/{id:int}/cancel", async (int id, ErpDb db, PlanningService planning) =>
        {
            await using var tx = await Begin(db);
            (await Unpaid(id, db)).CancelledOn = planning.Today;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        });

        g.MapPost("/payments", async (PaymentInput r, ErpDb db, MoneyService money, PlanningService planning, ClaimsPrincipal user) =>
        {
            await using var tx = await Begin(db);
            if (r.Amount <= 0 || !Cents(r.Amount) || r.Date > planning.Today) throw new RuleException("payment_invalid");
            await CheckParty(r.CustomerId, r.SupplierId, db);
            await OrderEndpoints.CheckCurrency(db, r.Currency);
            var payment = new Payment
            {
                Number = $"PM-{await db.NextNumber("payment_no")}", Incoming = r.Incoming, CustomerId = r.CustomerId, SupplierId = r.SupplierId, Date = r.Date, Amount = r.Amount, Currency = r.Currency,
                Method = r.Method, Reference = r.Reference.Trim(), Note = r.Note.Trim(), CreatedBy = user.DisplayName(),
            };
            Use(payment, r.Uses, await money.Load(), r.Amount);
            db.Add(payment);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { payment.Id, payment.Number };
        });

        // Lowers what the customer owes for goods that came back: first on the order's own invoice, the rest stays as an advance.
        g.MapPost("/returns/{id:int}/credit", async (int id, ReturnCredit r, ErpDb db, MoneyService money, PlanningService planning, ClaimsPrincipal user) =>
        {
            await using var tx = await Begin(db);
            var back = await db.Returns.Include(x => x.Order).SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            if (back.PaymentId is not null && await db.Payments.AnyAsync(p => p.Id == back.PaymentId && p.CancelledOn == null)) throw new RuleException("already_credited");
            var book = await money.Load();
            var number = await db.Invoices.Where(i => i.OrderId == back.OrderId && i.CancellationId == null).Select(i => i.Id).ToListAsync();
            var invoice = book.Documents.SingleOrDefault(d => d.Kind == "Invoice" && number.Contains(d.Id)) ?? throw new RuleException("order_not_invoiced");
            if (r.Amount <= 0 || !Cents(r.Amount) || r.Amount > invoice.Total || r.Date > planning.Today || string.IsNullOrWhiteSpace(r.Reference)) throw new RuleException("credit_invalid");
            var payment = new Payment
            {
                Number = $"PM-{await db.NextNumber("payment_no")}", Incoming = true, CustomerId = back.Order!.CustomerId, Date = r.Date, Amount = r.Amount, Currency = invoice.Currency,
                Method = PaymentMethod.ReturnInvoice, Reference = r.Reference.Trim(), Note = back.Number, CreatedBy = user.DisplayName(),
            };
            var used = Math.Min(r.Amount, invoice.Open);
            if (used > 0) Use(payment, [new("Invoice", invoice.Id, used, used)], book, r.Amount);
            db.Add(payment);
            await db.SaveChangesAsync();
            back.PaymentId = payment.Id;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        });

        // An advance is settled later, when the invoice exists.
        g.MapPost("/payments/{id:int}/uses", async (int id, List<UseInput> r, ErpDb db, MoneyService money) =>
        {
            await using var tx = await Begin(db);
            var payment = await db.Payments.SingleOrDefaultAsync(p => p.Id == id && p.CancelledOn == null) ?? throw new NotFoundException();
            var book = await money.Load();
            Use(payment, r, book, book.Free.GetValueOrDefault(id));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        });
        g.MapDelete("/uses/{id:int}", async (int id, ErpDb db) =>
        {
            await using var tx = await Begin(db);
            db.Remove(await db.Set<PaymentUse>().FindAsync(id) ?? throw new NotFoundException());
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        });
        // Entered by mistake, or a cheque that bounced. The entry stays visible and its invoices are open again.
        g.MapPost("/payments/{id:int}/cancel", async (int id, PaymentCancel r, ErpDb db, PlanningService planning) =>
        {
            await using var tx = await Begin(db);
            if (string.IsNullOrWhiteSpace(r.Reason)) throw new RuleException("cancel_reason");
            var payment = await db.Payments.Include(p => p.Uses).SingleOrDefaultAsync(p => p.Id == id && p.CancelledOn == null) ?? throw new NotFoundException();
            db.RemoveRange(payment.Uses);
            (payment.CancelledOn, payment.CancelReason) = (planning.Today, r.Reason.Trim());
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        });
    }

    private static async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> Begin(ErpDb db)
    {
        var tx = await db.Database.BeginTransactionAsync();
        await db.LockMoney();
        return tx;
    }

    private static bool Cents(decimal n) => decimal.Round(n, 2) == n;

    private static async Task CheckParty(int? customer, int? supplier, ErpDb db)
    {
        if (customer is null == supplier is null || customer is not null && !await db.Customers.AnyAsync(c => c.Id == customer) || supplier is not null && !await db.Suppliers.AnyAsync(s => s.Id == supplier)) throw new RuleException("party_invalid");
    }

    private static async Task<Bill> Unpaid(int id, ErpDb db)
    {
        var bill = await db.Bills.SingleOrDefaultAsync(b => b.Id == id && b.CancelledOn == null) ?? throw new NotFoundException();
        return await db.Set<PaymentUse>().AnyAsync(u => u.BillId == id) ? throw new RuleException("money_linked") : bill;
    }

    private static async Task Fill(Bill b, BillInput r, ErpDb db)
    {
        var number = r.Number.Trim();
        if (number == "" || r.Net < 0 || r.Vat < 0 || r.Net + r.Vat <= 0 || !Cents(r.Net) || !Cents(r.Vat) || r.DueDate < r.Date) throw new RuleException("bill_invalid");
        await CheckParty(r.CustomerId, r.SupplierId, db);
        await OrderEndpoints.CheckCurrency(db, r.Currency);
        if (r.PurchaseOrderId is not null && !await db.PurchaseOrders.AnyAsync(p => p.Id == r.PurchaseOrderId && p.SupplierId == r.SupplierId)) throw new RuleException("bill_invalid");
        if (r.SupplierId is not null && await db.Bills.AnyAsync(x => x.Id != b.Id && x.SupplierId == r.SupplierId && x.Number == number && x.CancelledOn == null)) throw new RuleException("bill_exists");
        (b.Number, b.CustomerId, b.SupplierId, b.PurchaseOrderId, b.Date, b.DueDate) = (number, r.CustomerId, r.SupplierId, r.PurchaseOrderId, r.Date, r.DueDate);
        (b.Currency, b.Net, b.Vat, b.Total, b.Note) = (r.Currency, r.Net, r.Vat, r.Net + r.Vat, r.Note.Trim());
    }

    private static void Use(Payment p, List<UseInput> uses, MoneyBook book, decimal free)
    {
        if (uses.Count > 0 && !MoneyService.Settles(p)) throw new RuleException("use_invalid");
        if (uses.DistinctBy(u => (u.Kind, u.Id)).Count() != uses.Count) throw new RuleException("use_invalid");
        foreach (var u in uses)
        {
            var d = book.Documents.SingleOrDefault(d => (d.Kind, d.Id) == (u.Kind, u.Id));
            if (d is null || d.CustomerId != p.CustomerId || d.SupplierId != p.SupplierId || u.Amount <= 0 || u.Taken <= 0 || !Cents(u.Amount) || !Cents(u.Taken) || d.Currency == p.Currency && u.Amount != u.Taken) throw new RuleException("use_invalid");
            if (u.Amount > d.Open) throw new RuleException("use_too_much", d.Number);
            p.Uses.Add(new PaymentUse { InvoiceId = u.Kind == "Invoice" ? u.Id : null, BillId = u.Kind == "Bill" ? u.Id : null, Amount = u.Amount, Taken = u.Taken });
        }
        if (uses.Sum(u => u.Taken) > free) throw new RuleException("payment_short");
    }
}
