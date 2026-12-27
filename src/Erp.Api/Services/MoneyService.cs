using Erp.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <param name="SubcontractId">Set instead of the purchase order for work done by a subcontractor.</param>
public record Unbilled(int? PurchaseOrderId, int? SubcontractId, string Number, int SupplierId, string Supplier, int PaymentDays, string Currency, decimal Net);

/// <summary>An invoice or bill with what is still open on it. DaysLate counts from the due date while something is open.</summary>
public record MoneyDocument(string Kind, int Id, string Number, int? CustomerId, int? SupplierId, DateOnly Date, DateOnly DueDate, string Currency, decimal Net, decimal Vat, decimal Total, decimal Open, int DaysLate,
    string Order, int? PurchaseOrderId, string Note);
/// <summary>One line of an account. Positive raises the debt, negative lowers it: what customers owe us, or what we owe suppliers.</summary>
public record AccountLine(int? CustomerId, int? SupplierId, DateOnly Date, string Kind, string Number, string Currency, decimal Amount);
public record MoneyBook(IReadOnlyList<MoneyDocument> Documents, IReadOnlyList<AccountLine> Lines, IReadOnlyList<Payment> Payments, IReadOnlyDictionary<int, decimal> Free);

/// <summary>Works out who owes what from invoices, bills and payments. Nothing is stored twice, so the balances cannot drift.</summary>
public class MoneyService(ErpDb db, PlanningService planning)
{
    public async Task<MoneyBook> Load()
    {
        var today = planning.Today;
        // A rejected invoice is not owed. Money already used on it becomes an advance again.
        var invoices = await db.Invoices.AsNoTracking().Where(i => i.Status != EDocumentStatus.Cancelled && i.Status != EDocumentStatus.Rejected)
            .Select(i => new { i.Id, i.Number, i.Order!.CustomerId, Order = i.Order.Number, i.IssuedAt, i.DueDate, i.Currency, i.Net, i.Vat, i.Total }).ToListAsync();
        var bills = await db.Bills.AsNoTracking().Where(b => b.CancelledOn == null).ToListAsync();
        var purchases = await db.PurchaseOrders.Select(p => new { p.Id, p.Number }).ToDictionaryAsync(p => p.Id, p => p.Number);
        var payments = await db.Payments.AsNoTracking().Include(p => p.Uses).Include(p => p.Customer).Include(p => p.Supplier).OrderByDescending(p => p.Date).ThenByDescending(p => p.Id).ToListAsync();

        var known = invoices.Select(i => ("Invoice", i.Id)).Concat(bills.Select(b => ("Bill", b.Id))).ToHashSet();
        foreach (var p in payments) p.Uses.RemoveAll(u => !known.Contains(Key(u)));
        var paid = payments.SelectMany(p => p.Uses).GroupBy(Key).ToDictionary(g => g.Key, g => g.Sum(u => u.Amount));

        MoneyDocument Document(string kind, int id, string number, int? customer, int? supplier, DateOnly date, DateOnly due, string currency, decimal net, decimal vat, decimal total, string order, int? purchase, string note)
        {
            var open = total - paid.GetValueOrDefault((kind, id));
            return new(kind, id, number, customer, supplier, date, due, currency, net, vat, total, open, open > 0 && due < today ? today.DayNumber - due.DayNumber : 0, order, purchase, note);
        }
        var documents = invoices.Select(i =>
            {
                var date = DateOnly.FromDateTime(planning.Local(i.IssuedAt));
                return Document("Invoice", i.Id, i.Number, i.CustomerId, null, date, i.DueDate ?? date, i.Currency, i.Net, i.Vat, i.Total, i.Order, null, "");
            })
            .Concat(bills.Select(b => Document("Bill", b.Id, b.Number, b.CustomerId, b.SupplierId, b.Date, b.DueDate, b.Currency, b.Net, b.Vat, b.Total,
                b.PurchaseOrderId is { } po ? purchases[po] : "", b.PurchaseOrderId, b.Note)))
            .OrderBy(d => d.DueDate).ThenBy(d => d.Id).ToList();
        var currency = documents.ToDictionary(d => (d.Kind, d.Id), d => d.Currency);

        var live = payments.Where(p => p.CancelledOn is null).ToList();
        var lines = documents.Select(d => new AccountLine(d.CustomerId, d.SupplierId, d.Date, d.Kind, d.Number, d.Currency, d.Total)).ToList();
        foreach (var p in live)
        {
            var settles = Settles(p);
            lines.Add(new(p.CustomerId, p.SupplierId, p.Date, p.Method == PaymentMethod.ReturnInvoice ? "Credit" : settles ? "Payment" : "Refund", p.Number, p.Currency, settles ? -p.Amount : p.Amount));
            // Paid in another currency: the money leaves one account and settles the other.
            foreach (var u in p.Uses.Where(u => currency[Key(u)] != p.Currency))
            {
                lines.Add(new(p.CustomerId, p.SupplierId, p.Date, "Conversion", p.Number, p.Currency, u.Taken));
                lines.Add(new(p.CustomerId, p.SupplierId, p.Date, "Conversion", p.Number, currency[Key(u)], -u.Amount));
            }
        }
        return new(documents, lines.OrderBy(l => l.Date).ToList(), payments, live.Where(Settles).ToDictionary(p => p.Id, p => p.Amount - p.Uses.Sum(u => u.Taken)));
    }

    /// <summary>Goods that arrived and were not sent back, and work that came back from subcontractors, less what was billed for them.</summary>
    public async Task<List<Unbilled>> ToBill(MoneyBook book)
    {
        var received = await db.PurchaseOrders.AsNoTracking().Include(p => p.Supplier).Include(p => p.Lines).ThenInclude(l => l.Shipments).Include(p => p.Lines).ThenInclude(l => l.Item).AsSplitQuery().ToListAsync();
        var sentBack = await db.Inspections.Where(i => i.PurchaseOrderLineId != null && i.Action == RejectAction.ReturnToSupplier).GroupBy(i => i.PurchaseOrderLineId!.Value).Select(x => new { x.Key, Quantity = x.Sum(i => i.Rejected) }).ToDictionaryAsync(x => x.Key, x => x.Quantity);
        var billed = book.Documents.Where(d => d.PurchaseOrderId is not null).GroupBy(d => (d.PurchaseOrderId!.Value, d.Currency)).ToDictionary(x => x.Key, x => x.Sum(d => d.Net));
        var work = (await db.Subcontracts.AsNoTracking().Include(s => s.Supplier).Where(s => s.CancelledOn == null && s.GoodQuantity + s.ScrapQuantity > 0).ToListAsync())
            .Select(s => new Unbilled(null, s.Id, s.Number, s.SupplierId, s.Supplier!.Name, s.Supplier.PaymentDays, s.Currency, Math.Round((s.GoodQuantity + s.ScrapQuantity) * s.UnitPrice, 2)));
        var workBilled = (await db.Bills.Where(b => b.SubcontractId != null && b.CancelledOn == null).GroupBy(b => b.SubcontractId!.Value).Select(x => new { x.Key, Net = x.Sum(b => b.Net) }).ToListAsync()).ToDictionary(x => x.Key, x => x.Net);
        return received.SelectMany(p => p.Lines.GroupBy(l => l.Currency).Select(x => new Unbilled(p.Id, null, p.Number, p.SupplierId, p.Supplier!.Name, p.Supplier.PaymentDays, x.Key,
            Math.Round(x.Sum(l => (l.Shipments.Sum(s => s.ReceivedQuantity) - sentBack.GetValueOrDefault(l.Id)) / l.Item!.PurchaseToStock * l.UnitPrice), 2) - billed.GetValueOrDefault((p.Id, x.Key)))))
            .Concat(work.Select(w => w with { Net = w.Net - workBilled.GetValueOrDefault(w.SubcontractId!.Value) })).Where(x => x.Net > 0).ToList();
    }

    /// <summary>Money from a customer or to a supplier lowers a debt. The other way round it is a refund.</summary>
    public static bool Settles(Payment p) => p.Incoming == (p.CustomerId is not null);
    public static (string Kind, int Id) Key(PaymentUse u) => u.InvoiceId is { } i ? ("Invoice", i) : ("Bill", u.BillId!.Value);
}
