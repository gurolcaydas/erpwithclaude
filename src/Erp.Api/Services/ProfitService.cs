using ClosedXML.Excel;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <summary>Where the product cost comes from: the jobs made for the order, the price lists and rates of the delivery day, or both for a part each. Missing when neither is known.</summary>
public enum CostBasis { Jobs, Partly, Calculated, Missing }

/// <param name="Name">The order, product or customer.</param>
/// <param name="ProductTry">Null when a price or rate is missing. The rest of the row is then empty too.</param>
/// <param name="ManagementTry">Its part of the management and sales departments, in proportion to the sales.</param>
/// <param name="ProfitTry">Before the costs that belong to no sale: overhead in no job and idle wages.</param>
/// <param name="Unknown">Sales of orders without a known cost. They are in no other amount of the row.</param>
public record ProfitRow(string Name, string NameEn, string Customer, decimal Quantity, decimal SalesTry, decimal? ProductTry, decimal DeliveryTry, decimal ManagementTry, decimal? ProfitTry, CostBasis? Basis, decimal Unknown)
{
    public decimal? Pct => ProfitTry is { } p && SalesTry - Unknown is not 0 and var known ? p / known * 100 : null;
}

/// <param name="NotChargedTry">Production and support costs in no job. Negative when the jobs were charged more than was spent.</param>
/// <param name="IdleWagesTry">Production wages for hours on no job.</param>
/// <param name="ManagementLeftTry">Management costs that no sale could carry, because nothing was sold.</param>
public record ProfitReport(DateOnly From, DateOnly To, List<ProfitRow> Products, List<ProfitRow> Customers, List<ProfitRow> Orders, ProfitRow Total, decimal NotChargedTry, decimal IdleWagesTry, decimal ManagementLeftTry, List<string> Problems)
{
    /// <summary>What the company really kept. Null when no sale has a known cost.</summary>
    public decimal? NetTry => (Orders.Count == 0 ? 0 : Total.ProfitTry) - NotChargedTry - IdleWagesTry - ManagementLeftTry;
    public decimal? NetPct => NetTry is { } n && Total.SalesTry - Total.Unknown is not 0 and var known ? n / known * 100 : null;
}

/// <summary>What is left of each sale when every cost is counted.</summary>
public class ProfitService(ErpDb db, PlanningService planning, JobCostService jobs, CostService costs)
{
    private sealed record Sale(CustomerOrder Order, decimal Quantity, SaleResult Result, CostBasis Basis);

    public async Task<ProfitReport> Load(int months)
    {
        if (months is < 1 or > 24) throw new RuleException("quantity_invalid");
        var today = planning.Today;
        var from = CostService.Month(today).AddMonths(1 - months);
        var data = await planning.Load();
        var picture = await costs.Load(from, today, data);
        var problems = picture.Problems.ToList();
        var rates = await db.ExchangeRates.AsNoTracking().ToListAsync();

        // The same deliveries as in the sales report. Orders from before despatch notes were kept count as one delivery.
        var since = TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), PlanningService.Istanbul);
        var delivered = (await db.Despatches.AsNoTracking().Include(d => d.Order!.Customer).Include(d => d.Order!.Item).Where(d => d.Status != EDocumentStatus.Cancelled && d.IssuedAt >= since).ToListAsync())
            .Select(d => (Order: d.Order!, d.Quantity, On: DateOnly.FromDateTime(planning.Local(d.IssuedAt)), Credit: 0m, Kept: 0m))
            .Concat((await db.Orders.AsNoTracking().Include(o => o.Customer).Include(o => o.Item).Where(o => o.DeliveredOn >= from && !db.Despatches.Any(d => d.OrderId == o.Id && d.Status != EDocumentStatus.Cancelled)).ToListAsync())
                .Select(o => (Order: o, o.Quantity, On: o.DeliveredOn!.Value, Credit: 0m, Kept: 0m))).ToList();
        // Goods the customer sent back lower the sales when we credit them. What went back into stock costs this order nothing.
        var back = await db.Returns.AsNoTracking().Include(r => r.Order!.Customer).Include(r => r.Order!.Item).Join(db.Payments.Where(p => p.CancelledOn == null && p.Date >= from), r => r.PaymentId, p => p.Id, (r, p) => new { Return = r, Payment = p }).ToListAsync();
        foreach (var b in back)
        {
            var order = b.Return.Order!;
            var vat = await db.Invoices.Where(i => i.OrderId == order.Id && i.CancellationId == null && i.Total > 0).Select(i => (decimal?)(i.Net / i.Total)).FirstOrDefaultAsync() ?? 1;
            var kept = await db.StockMovements.Where(m => m.Reason == "customer_return" && m.Reference == b.Return.Number).SumAsync(m => m.Quantity);
            delivered.Add((order, 0, b.Payment.Date, CostService.Try(b.Payment.Amount * vat, b.Payment.Currency, b.Payment.Date, rates, problems), kept));
        }

        var made = await MadeFor(delivered.Select(d => d.Order.Number).ToHashSet(), data);
        var sales = delivered.GroupBy(d => d.Order.Id).Select(g =>
        {
            var order = g.First().Order;
            var revenue = g.Sum(d => CostService.Try(d.Quantity * order.UnitPrice, order.Currency, d.On, rates, problems) - d.Credit);
            var (basis, unit) = UnitCost(order, g.Max(d => d.On), made[order.Number].Where(j => j.Job.ItemId == order.ItemId).ToList());
            decimal delivery = 0;
            try
            {
                foreach (var d in g.Where(d => d.Quantity > 0))
                {
                    var part = d.Quantity / order.Quantity;
                    delivery += new Costing(data, d.On).Selling(new(order.Terms, order.Currency, order.OriginCharges * part, order.Freight * part, order.Insurance * part, order.ImportDutyPct, order.ImportFees * part),
                        CostService.Try(d.Quantity * order.UnitPrice, order.Currency, d.On, rates, problems)).Total;
                }
            }
            catch (MissingCostDataException) { (basis, unit) = (CostBasis.Missing, null); }
            return new Sale(order, g.Sum(d => d.Quantity), new(revenue, unit * g.Sum(d => d.Quantity - d.Kept), delivery), basis);
        }).ToList();

        var all = sales.Sum(s => s.Result.Revenue);
        ProfitRow Row(IReadOnlyCollection<Sale> own, string name, string nameEn, string customer, CostBasis? basis = null)
        {
            var known = own.Where(s => s.Result.Product is not null).ToList();
            var management = SaleResult.ManagementPart(picture.ManagementTry, own.Sum(s => s.Result.Revenue), all);
            // Management costs of a sale that cannot be calculated are left out with it.
            var counted = SaleResult.ManagementPart(picture.ManagementTry, known.Sum(s => s.Result.Revenue), all);
            return new(name, nameEn, customer, own.Sum(s => s.Quantity), own.Sum(s => s.Result.Revenue), known.Count == 0 ? null : known.Sum(s => s.Result.Product), known.Sum(s => s.Result.Delivery), counted,
                known.Count == 0 ? null : known.Sum(s => s.Result.Before) - counted, basis, own.Except(known).Sum(s => s.Result.Revenue));
        }
        List<ProfitRow> Group<T>(Func<Sale, T> key, Func<Sale, (string, string)> name) =>
            sales.GroupBy(key).Select(g => Row(g.ToList(), name(g.First()).Item1, name(g.First()).Item2, "")).OrderByDescending(r => r.SalesTry).ToList();
        return new(from, today, Group(s => s.Order.ItemId, s => ($"{s.Order.Item!.Code} · {s.Order.Item.Name}", $"{s.Order.Item.Code} · {s.Order.Item.NameEn}")), Group(s => s.Order.CustomerId, s => (s.Order.Customer!.Name, s.Order.Customer.Name)),
            sales.OrderByDescending(s => s.Order.Id).Select(s => Row([s], s.Order.Number, s.Order.Number, s.Order.Customer!.Name, s.Basis)).ToList(), Row(sales, "", "", ""), picture.NotCharged, picture.IdleWages, all > 0 ? 0 : picture.ManagementTry, problems.Distinct().ToList());

        (CostBasis, decimal?) UnitCost(CustomerOrder order, DateOnly on, List<JobResult> own)
        {
            var good = own.Sum(j => j.Good);
            var real = good > 0 ? own.Sum(j => j.Cost!.Total) / good : 0;
            if (good >= order.Quantity) return (CostBasis.Jobs, real);
            try
            {
                var calculated = new Costing(data, on).Cost(order.ItemId, order.Quantity).Total / order.Quantity;
                return good > 0 ? (CostBasis.Partly, (real * good + calculated * (order.Quantity - good)) / order.Quantity) : (CostBasis.Calculated, calculated);
            }
            catch (MissingCostDataException) { return (CostBasis.Missing, null); }
        }
    }

    /// <summary>Finished jobs by the orders they were made for. A job without hours or parts would make the order look too cheap, so it is left out.</summary>
    private async Task<ILookup<string, JobResult>> MadeFor(HashSet<string> orders, PlanningData data)
    {
        var ids = (await db.Jobs.Where(j => j.Status == JobStatus.Completed && j.MadeFor != "").Select(j => new { j.Id, j.MadeFor }).ToListAsync()).Where(j => PlanningService.Orders(j.MadeFor).Any(orders.Contains)).Select(j => j.Id).ToList();
        var needParts = data.BomLines.Select(l => l.ParentId).ToHashSet();
        return (await jobs.Results(db.Jobs.Where(j => ids.Contains(j.Id)), data)).Where(j => j is { Cost: not null, NoTime: false, Good: > 0 } && (j.Job.MaterialCostTry > 0 || !needParts.Contains(j.Job.ItemId)))
            .SelectMany(j => PlanningService.Orders(j.Job.MadeFor).Distinct().Select(o => (Order: o, Job: j))).ToLookup(x => x.Order, x => x.Job);
    }

    public static byte[] Excel(ProfitReport r, bool english)
    {
        string T(string tr, string en) => english ? en : tr;
        using var book = new XLWorkbook();
        Page(T("Ürünler", "Products"), T("Ürün", "Product"), r.Products, false);
        Page(T("Müşteriler", "Customers"), T("Müşteri", "Customer"), r.Customers, false);
        Page(T("Siparişler", "Orders"), T("Sipariş", "Order"), r.Orders, true);
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();

        void Page(string title, string first, List<ProfitRow> rows, bool orders)
        {
            var page = book.AddWorksheet(title);
            List<string> heads = [first, T("Miktar", "Quantity"), T("Satış (TRY)", "Sales (TRY)"), T("Ürün maliyeti", "Product cost"), T("Teslimat", "Delivery"), T("Yönetim ve satış payı", "Management and sales"), T("Kâr", "Profit"), T("Kâr %", "Profit %"), T("Maliyeti bilinmeyen satış", "Sales without a known cost")];
            if (orders) heads.AddRange([T("Müşteri", "Customer"), T("Maliyet kaynağı", "Cost from")]);
            for (var c = 0; c < heads.Count; c++) page.Cell(1, c + 1).Value = heads[c];
            page.Row(1).Style.Font.SetBold();
            page.SheetView.FreezeRows(1);
            var at = 1;
            foreach (var x in orders ? rows : rows.Append(r.Total with { Name = T("Toplam", "Total"), NameEn = "Total" }))
            {
                // Set as text, so a name that starts with = stays a name.
                page.Cell(++at, 1).SetValue(english ? x.NameEn : x.Name);
                decimal?[] numbers = [x.Quantity, x.SalesTry, x.ProductTry, x.DeliveryTry, x.ManagementTry, x.ProfitTry, x.Pct, x.Unknown];
                for (var c = 0; c < numbers.Length; c++) if (numbers[c] is { } n) page.Cell(at, c + 2).Value = Math.Round(n, 2);
                if (!orders) continue;
                page.Cell(at, 10).SetValue(x.Customer);
                page.Cell(at, 11).SetValue(x.Basis switch { CostBasis.Jobs => T("İş emirleri", "Jobs"), CostBasis.Partly => T("Kısmen iş emirleri", "Partly jobs"), CostBasis.Calculated => T("Hesaplanan", "Calculated"), _ => T("Bilinmiyor", "Not known") });
            }
            if (!orders)
            {
                (string, decimal?)[] below = [(T("Hiçbir işe yansımayan gider", "Costs in no job"), -r.NotChargedTry), (T("Üretimde boş geçen saatlerin ücreti", "Idle wages in production"), -r.IdleWagesTry), (T("Yönetim ve satış", "Management and sales"), -r.ManagementLeftTry), (T("Net kâr", "Net profit"), r.NetTry)];
                foreach (var (name, amount) in below.Where(b => b.Item2 != 0))
                {
                    page.Cell(++at, 1).SetValue(name);
                    if (amount is { } a) page.Cell(at, 7).Value = Math.Round(a, 2);
                }
                if (r.NetPct is { } pct) page.Cell(at, 8).Value = Math.Round(pct, 2);
                page.Row(at).Style.Font.SetBold();
            }
            page.Range(2, 3, Math.Max(2, at), 10).Style.NumberFormat.Format = "#,##0.00";
            page.Columns().AdjustToContents(8d, 60d);
        }
    }
}
