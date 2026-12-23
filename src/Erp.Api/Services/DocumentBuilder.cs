using System.Globalization;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <summary>Fills the job card and purchase order documents, in Turkish or English.</summary>
public class DocumentBuilder(ErpDb db, PlanningService planning)
{
    private sealed record Language(CultureInfo Culture, bool Turkish)
    {
        public string T(string tr, string en) => Turkish ? tr : en;
        public string Date(DateOnly? d) => d?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? "-";
        public string Number(decimal n, string format = "#,0.####") => n.ToString(format, Culture);
        public string Name(ItemRow i) => Turkish ? i.Name : i.NameEn;
        public string Unit(string u) => !Turkish && u == "adet" ? "pcs" : u;
    }

    private static Language For(string? lang) => lang == "en" ? new(new CultureInfo("en-GB"), false) : new(new CultureInfo("tr-TR"), true);

    public async Task<PrintDocument?> JobCard(int id, string? lang)
    {
        var l = For(lang);
        var job = await db.Jobs.AsNoTracking().Include(j => j.Item!.Department).SingleOrDefaultAsync(j => j.Id == id);
        if (job is null) return null;
        var company = await db.Settings.SingleAsync();
        var date = planning.Today;
        var parts = await (from b in db.BomLines join i in db.Items on b.ComponentId equals i.Id
                           where b.ParentId == job.ItemId && b.ValidFrom <= date && (b.ValidTo == null || b.ValidTo > date) orderby b.Id select new { b, i }).ToListAsync();
        var steps = await db.JobSteps.AsNoTracking().Include(s => s.WorkCenter).Include(s => s.Line).Where(s => s.JobId == id).OrderBy(s => s.Sequence).ToListAsync();
        var item = job.Item!;
        return new PrintDocument(company.CompanyName, company.Address, l.T("İş Emri", "Job Card"), job.Number,
            [
                (l.T("Ürün", "Product"), $"{item.Code}  {l.Name(item)}"),
                (l.T("Miktar", "Quantity"), $"{l.Number(job.Quantity)} {l.Unit(item.StockUnit)}"),
                (l.T("Bölüm", "Department"), item.Department is { } dep ? l.T(dep.Name, dep.NameEn) : "-"),
                (l.T("Başlangıç", "Start"), l.Date(job.PlannedStart)),
                (l.T("Bitiş", "Finish"), l.Date(job.PlannedFinish)),
                (l.T("Sipariş", "For order"), job.MadeFor == "" ? l.T("Stok", "Stock") : job.MadeFor),
            ],
            [
                new(l.T("Malzemeler", "Materials"), [l.T("Kod", "Code"), l.T("Ad", "Name"), l.T("Miktar", "Quantity"), l.T("Birim", "Unit"), l.T("Verildi", "Issued")],
                    [3.5, 6.5, 3, 2, 2], parts.Select(p => new[] { p.i.Code, l.Name(p.i), l.Number(Needed(p.b, p.i, job.Quantity)), l.Unit(p.i.StockUnit), "☐" }).ToList(), [2]),
                new(l.T("İşlemler (alt iş emirleri)", "Steps (sub-jobs)"), [l.T("No", "No"), l.T("İşlem", "Step"), l.T("Yer / hat", "Place / line"), l.T("Planlanan saat", "Planned hours"), l.T("Çalışılan saat", "Hours worked"), l.T("Sağlam adet", "Good pieces"), l.T("Teslim alan", "Taken over by")],
                    [1.1, 4, 4.1, 2, 2, 1.8, 2], steps.Select(x => new[] { x.Sequence.ToString(), l.T(x.Name, x.NameEn),
                        x.WorkCenter is null ? l.T("Fason", "Subcontractor") : l.T(x.WorkCenter.Name, x.WorkCenter.NameEn) + (x.Line is null ? "" : $" / {l.T(x.Line.Name, x.Line.NameEn)}"),
                        x.WorkCenter is null ? $"{x.SubcontractDays} {l.T("gün", "days")}" : l.Number(x.SetupHours + x.RunHoursPerUnit * job.Quantity, "0.0"), "", x.GoodQuantity is { } n ? l.Number(n) : "", "" }).ToList(), [3]),
            ], null, [], [l.T("Teslim eden", "Issued by"), l.T("Çalışan", "Worker"), l.T("Kontrol", "Checked by")]);
    }

    public static decimal Needed(BomLineRow line, ItemRow component, decimal quantity)
    {
        var needed = quantity * line.Quantity * (1 + line.ScrapPct / 100);
        return component.WholeUnits ? Math.Ceiling(needed) : needed;
    }

    public async Task<PrintDocument?> PurchaseOrder(int id, string? lang)
    {
        var l = For(lang);
        var order = await db.PurchaseOrders.AsNoTracking().Include(p => p.Supplier).Include(p => p.Lines).ThenInclude(x => x.Item)
            .Include(p => p.Lines).ThenInclude(x => x.Shipments).AsSplitQuery().SingleOrDefaultAsync(p => p.Id == id);
        if (order is null) return null;
        var company = await db.Settings.SingleAsync();
        var totals = order.Lines.GroupBy(x => x.Currency).Select(g => $"{l.Number(g.Sum(Amount), "#,0.00")} {g.Key}");
        var mode = order.Mode switch { TransportMode.Sea => l.T("Deniz yolu", "Sea"), TransportMode.Air => l.T("Hava yolu", "Air"), _ => l.T("Kara yolu", "Road") };
        return new PrintDocument(company.CompanyName, company.Address, l.T("Satın Alma Siparişi", "Purchase Order"), order.Number,
            [
                (l.T("Tedarikçi", "Supplier"), $"{order.Supplier!.Name} ({order.Supplier.Code})"),
                (l.T("Yer", "Location"), $"{order.Supplier.City}, {order.Supplier.Country}"),
                (l.T("Sipariş tarihi", "Order date"), l.Date(order.OrderDate)),
                (l.T("Teslim şekli", "Delivery terms"), $"{order.Terms} (Incoterms 2020)"),
                (l.T("Taşıma", "Transport"), mode),
            ],
            [
                new(null, [l.T("Kodunuz", "Your code"), l.T("Ürün", "Item"), l.T("Miktar", "Quantity"), l.T("Birim fiyat", "Unit price"), l.T("Tutar", "Amount"), l.T("Varış", "Arrival")],
                    [2.8, 4.8, 2.4, 2.4, 2.5, 2.3],
                    order.Lines.Select(x => new[] { x.SupplierItemCode, $"{l.Name(x.Item!)} ({x.Item!.Code})", $"{l.Number(x.Quantity / x.Item.PurchaseToStock, "#,0.##")} {l.Unit(x.Item.PurchaseUnit)}",
                        $"{l.Number(x.UnitPrice, "#,0.00##")} {x.Currency}", l.Number(Amount(x), "#,0.00"), l.Date(x.Shipments.Min(s => (DateOnly?)s.Eta)) }).ToList(), [2, 3, 4]),
            ],
            l.T("Toplam: ", "Total: ") + string.Join(" + ", totals),
            [l.T("Lütfen siparişi ve varış tarihini yazılı olarak onaylayın.", "Please confirm this order and the arrival date in writing.")],
            [l.T("Onaylayan", "Approved by")]);
    }

    public async Task<PrintDocument?> Quote(int id, string? lang)
    {
        var l = For(lang);
        var q = await db.Quotes.AsNoTracking().Include(x => x.Customer).Include(x => x.Lines).ThenInclude(x => x.Item).SingleOrDefaultAsync(x => x.Id == id);
        if (q is null) return null;
        var company = await db.Settings.SingleAsync();
        return new PrintDocument(company.CompanyName, company.Address, l.T("Fiyat Teklifi", "Quotation"), q.Number,
            [
                (l.T("Müşteri", "Customer"), q.Customer!.Name),
                (l.T("Yer", "Location"), string.Join(", ", new[] { q.Customer.City, q.Customer.Country }.Where(x => x != ""))),
                (l.T("Teklif tarihi", "Date"), l.Date(q.Date)),
                (l.T("Geçerlilik", "Valid until"), l.Date(q.ValidUntil)),
                (l.T("Teslim tarihi", "Delivery date"), l.Date(q.DeliveryDate)),
                (l.T("Teslim şekli", "Delivery terms"), $"{q.Terms} (Incoterms 2020)"),
            ],
            [
                new(null, [l.T("Kod", "Code"), l.T("Ürün", "Product"), l.T("Miktar", "Quantity"), l.T("Birim fiyat", "Unit price"), l.T("Tutar", "Amount")], [3, 5.5, 2.5, 3, 3],
                    q.Lines.OrderBy(x => x.Id).Select(x => new[] { x.Item!.Code, l.Name(x.Item), $"{l.Number(x.Quantity)} {l.Unit(x.Item.StockUnit)}", $"{l.Number(x.UnitPrice, "#,0.00##")} {q.Currency}", l.Number(Math.Round(x.Quantity * x.UnitPrice, 2), "#,0.00") }).ToList(), [2, 3, 4]),
            ],
            l.T("Toplam: ", "Total: ") + $"{l.Number(q.Lines.Sum(x => Math.Round(x.Quantity * x.UnitPrice, 2)), "#,0.00")} {q.Currency}",
            q.Customer.CountryCode == "TR" ? [l.T("Fiyatlara KDV dahil değildir.", "Prices exclude KDV (VAT)."), .. Note(q.Note)] : Note(q.Note),
            [l.T("Hazırlayan", "Prepared by"), l.T("Müşteri onayı", "Accepted by customer")]);
    }

    /// <summary>The account of one customer or supplier, to send to them and agree the balance.</summary>
    public async Task<PrintDocument?> Statement(MoneyService money, int? customerId, int? supplierId, string? lang)
    {
        var l = For(lang);
        var name = customerId is not null ? await db.Customers.Where(c => c.Id == customerId).Select(c => c.Code + "  " + c.Name).SingleOrDefaultAsync()
            : await db.Suppliers.Where(s => s.Id == supplierId).Select(s => s.Code + "  " + s.Name).SingleOrDefaultAsync();
        if (name is null) return null;
        var company = await db.Settings.SingleAsync();
        var book = await money.Load();
        string Money(decimal n) => l.Number(n, "#,0.00");
        string Kind(string k) => k switch
        {
            "Invoice" => l.T("Fatura", "Invoice"), "Bill" => l.T("Borç kaydı", "Bill"), "Payment" => l.T("Ödeme", "Payment"), "Refund" => l.T("İade ödemesi", "Refund"), "Credit" => l.T("İade faturası", "Return invoice"), _ => l.T("Kur çevrimi", "Conversion"),
        };
        var tables = book.Lines.Where(x => x.CustomerId == customerId && x.SupplierId == supplierId).GroupBy(x => x.Currency).OrderBy(g => g.Key).Select(g =>
        {
            var balance = 0m;
            return new DocTable(g.Key, [l.T("Tarih", "Date"), l.T("İşlem", "Entry"), l.T("Belge", "Document"), l.T("Borç", "Owed"), l.T("Ödenen", "Paid"), l.T("Bakiye", "Balance")], [2.3, 3, 4, 2.6, 2.6, 2.5],
                g.Select(x => new[] { l.Date(x.Date), Kind(x.Kind), x.Number, x.Amount > 0 ? Money(x.Amount) : "", x.Amount < 0 ? Money(-x.Amount) : "", Money(balance += x.Amount) }).ToList(), [3, 4, 5]);
        }).ToList();
        return new PrintDocument(company.CompanyName, company.Address, l.T("Cari Hesap Ekstresi", "Account Statement"), "",
            [(customerId is not null ? l.T("Müşteri", "Customer") : l.T("Tedarikçi", "Supplier"), name), (l.T("Tarih", "Date"), l.Date(planning.Today))], tables, null,
            [customerId is not null ? l.T("Artı bakiye, müşterinin bize borcudur.", "A positive balance is what the customer owes us.") : l.T("Artı bakiye, tedarikçiye borcumuzdur.", "A positive balance is what we owe the supplier.")],
            [l.T("Hazırlayan", "Prepared by"), l.T("Mutabıktır", "Agreed")]);
    }

    private static string[] Note(string note) => note == "" ? [] : [note];

    /// <summary>For reading only. The official document is the XML, once the integrator has sealed and sent it.</summary>
    private static string[] StatusNote(EDocument d, Language l) => d.Status switch
    {
        EDocumentStatus.Cancelled => [l.T("İPTAL EDİLDİ.", "CANCELLED.")],
        EDocumentStatus.Accepted or EDocumentStatus.Sent => [$"ETTN: {d.Uuid}"],
        _ => [$"ETTN: {d.Uuid}", l.T("Bilgi amaçlıdır. Henüz Gelir İdaresi Başkanlığı'na gönderilmemiştir, resmî belge yerine geçmez.", "For information only. Not yet sent to the tax administration, so it is not an official document.")],
    };

    public async Task<PrintDocument?> Invoice(int id, string? lang)
    {
        var l = For(lang);
        var d = await db.Invoices.AsNoTracking().Include(x => x.Order!.Customer).Include(x => x.Order!.Item).SingleOrDefaultAsync(x => x.Id == id);
        if (d is null) return null;
        var company = await db.Settings.SingleAsync();
        var c = d.Order!.Customer!;
        var charges = d.CancellationId is null ? null : (await db.Cancellations.AsNoTracking().Include(x => x.Charges).SingleAsync(x => x.Id == d.CancellationId)).Charges;
        var lines = charges?.OrderBy(x => x.Id).Select(x => new UblLine(x.Code, x.Name, x.Quantity, x.Unit, x.UnitPrice, x.VatPct, "")).ToList()
            ?? [new UblLine(d.Order.Item!.Code, l.Name(d.Order.Item), d.Order.Quantity, d.Order.Item.StockUnit, d.Order.UnitPrice, d.Net == 0 ? 0 : Math.Round(d.Vat / d.Net * 100, 2), "")];
        return new PrintDocument(company.CompanyName, company.Address, d.Kind switch { InvoiceKind.EArchive => "e-Arşiv", InvoiceKind.Export => l.T("e-Fatura (ihracat)", "e-Fatura (export)"), _ => "e-Fatura" }, d.Number,
            [
                (l.T("Alıcı", "Buyer"), c.Name),
                (l.T("Adres", "Address"), string.Join(", ", new[] { c.Street, $"{c.PostalCode} {c.District}".Trim(), c.City, c.Country }.Where(x => x != ""))),
                ("VKN / TCKN", c.TaxNumber == "" ? "-" : c.TaxNumber),
                (l.T("Tarih", "Date"), l.Date(DateOnly.FromDateTime(planning.Local(d.IssuedAt)))),
                (l.T("Vade", "Due"), l.Date(d.DueDate)),
                (l.T("Sipariş", "Order"), d.Order.Number + (d.CancellationId is null ? "" : l.T(" (iptal bedeli)", " (cancellation charge)"))),
            ],
            [
                new(null, [l.T("Kod", "Code"), l.T("Açıklama", "Description"), l.T("Miktar", "Quantity"), l.T("Birim fiyat", "Unit price"), "KDV %", l.T("Tutar", "Amount")], [2.8, 5, 2.4, 2.8, 1.4, 2.6],
                    lines.Select(x => new[] { x.Code, x.Name, $"{l.Number(x.Quantity)} {l.Unit(x.Unit)}", $"{l.Number(x.UnitPrice, "#,0.00##")} {d.Currency}", l.Number(d.Kind == InvoiceKind.Export ? 0 : x.VatPct), l.Number(x.Net, "#,0.00") }).ToList(), [2, 3, 4, 5]),
            ],
            $"{l.T("Ara toplam", "Net")}: {l.Number(d.Net, "#,0.00")}   KDV: {l.Number(d.Vat, "#,0.00")}   {l.T("Toplam", "Total")}: {l.Number(d.Total, "#,0.00")} {d.Currency}", StatusNote(d, l), []);
    }

    public async Task<PrintDocument?> Despatch(int id, string? lang)
    {
        var l = For(lang);
        var d = await db.Despatches.AsNoTracking().Include(x => x.Order!.Customer).Include(x => x.Order!.Item).SingleOrDefaultAsync(x => x.Id == id);
        if (d is null) return null;
        var company = await db.Settings.SingleAsync();
        var item = d.Order!.Item!;
        return new PrintDocument(company.CompanyName, company.Address, "e-İrsaliye", d.Number,
            [
                (l.T("Alıcı", "Receiver"), d.Order.Customer!.Name),
                (l.T("Sipariş", "Order"), d.Order.Number),
                (l.T("Sevk zamanı", "Leaves at"), d.LeavesAt.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)),
                (l.T("Sürücü / plaka", "Driver / plate"), d.DriverLastName == "" ? "-" : $"{d.DriverFirstName} {d.DriverLastName} / {d.Plate}"),
                (l.T("Taşıyıcı", "Carrier"), d.CarrierName == "" ? l.T("Kendi aracımız", "Own vehicle") : d.CarrierName),
            ],
            [new(null, [l.T("Kod", "Code"), l.T("Ürün", "Product"), l.T("Miktar", "Quantity")], [4, 9, 4], [[item.Code, l.Name(item), $"{l.Number(d.Order.Quantity)} {l.Unit(item.StockUnit)}"]], [2])],
            null, StatusNote(d, l), [l.T("Teslim eden", "Handed over by"), l.T("Teslim alan", "Received by")]);
    }

    private static decimal Amount(PurchaseOrderLine x) => Math.Round(x.Quantity / x.Item!.PurchaseToStock * x.UnitPrice, 2);
}
