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
        var steps = await (from s in db.RoutingSteps join w in db.WorkCenters on s.WorkCenterId equals w.Id into wc from w in wc.DefaultIfEmpty()
                           where s.ItemId == job.ItemId orderby s.Sequence select new { s, w }).ToListAsync();
        var item = job.Item!;
        return new PrintDocument(company.CompanyName, company.CompanyAddress, l.T("İş Emri", "Job Card"), job.Number,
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
                new(l.T("İşlemler", "Steps"), [l.T("No", "No"), l.T("İşlem", "Step"), l.T("İş merkezi", "Work centre"), l.T("Planlanan saat", "Planned hours"), l.T("Çalışılan saat", "Hours worked")],
                    [1.2, 5.3, 4.5, 3, 3], steps.Select(x => new[] { x.s.Sequence.ToString(), l.T(x.s.Name, x.s.NameEn),
                        x.w is null ? l.T("Fason", "Subcontractor") : l.T(x.w.Name, x.w.NameEn),
                        x.w is null ? $"{x.s.SubcontractDays} {l.T("gün", "days")}" : l.Number(x.s.SetupHours + x.s.RunHoursPerUnit * job.Quantity, "0.0"), "" }).ToList(), [3]),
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
        return new PrintDocument(company.CompanyName, company.CompanyAddress, l.T("Satın Alma Siparişi", "Purchase Order"), order.Number,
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

    private static decimal Amount(PurchaseOrderLine x) => Math.Round(x.Quantity / x.Item!.PurchaseToStock * x.UnitPrice, 2);
}
