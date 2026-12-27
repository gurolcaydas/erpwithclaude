using Erp.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

/// <summary>Finds what a scanned code belongs to, and prints the stickers.</summary>
public static class ScanEndpoints
{
    private const int MostLabels = 1000;

    public static void MapScan(this IEndpointRouteBuilder app)
    {
        app.MapGet("/scan", async (string code, ErpDb db) =>
        {
            var find = code.Trim().ToUpper();
            if (find == "") return [];
            var found = new List<object>();
            // Our own numbers are unique. A supplier's number can belong to several things, so all matches are shown.
            found.AddRange(await db.Lots.Where(l => l.Number.ToUpper() == find || l.SupplierNumber.ToUpper() == find).OrderByDescending(l => l.Id).Take(20)
                .Select(l => new { Kind = "lot", l.Id, l.Number, l.ItemId, Quantity = db.StockMovements.Where(m => m.LotId == l.Id).Sum(m => m.Quantity) }).ToListAsync());
            found.AddRange(await db.Items.Where(i => i.Code.ToUpper() == find || i.Barcode.ToUpper() == find || db.SupplierParts.Any(p => p.ItemId == i.Id && p.SupplierItemCode.ToUpper() == find))
                .Select(i => new { Kind = "item", i.Id, Number = i.Code, ItemId = i.Id, Quantity = db.StockMovements.Where(m => m.ItemId == i.Id).Sum(m => m.Quantity) }).ToListAsync());
            found.AddRange(await db.Jobs.Where(j => j.Number == find).Select(j => new { Kind = "job", j.Id, j.Number, j.ItemId, j.Quantity, Open = j.Status == JobStatus.Released }).ToListAsync());
            found.AddRange(await db.Shipments.Where(s => s.Reference == find || s.Line!.PurchaseOrder!.Number == find).OrderBy(s => s.Id)
                .Select(s => new { Kind = "shipment", s.Id, Number = s.Reference, s.Line!.ItemId, Quantity = s.Quantity - s.ReceivedQuantity, Open = s.ArrivedOn == null && s.CancelledOn == null }).ToListAsync());
            found.AddRange(await db.Orders.Where(o => o.Number == find || db.Despatches.Any(d => d.OrderId == o.Id && d.Number == find))
                .Select(o => new { Kind = "order", o.Id, o.Number, o.ItemId, Quantity = o.Quantity - (o.DeliveredOn == null ? o.DeliveredQuantity : 0), Open = o.DeliveredOn == null && o.CancelledOn == null }).ToListAsync());
            found.AddRange(await db.Subcontracts.Where(s => s.Number == find).Select(s => new { Kind = "subcontract", s.Id, s.Number, s.JobStep!.Job!.ItemId, Quantity = s.Quantity - s.GoodQuantity - s.ScrapQuantity, Open = s.ClosedOn == null && s.CancelledOn == null }).ToListAsync());
            found.AddRange(await db.Inspections.Where(i => i.Number == find || i.DoneOn == null && i.Reference == find).Select(i => new { Kind = "inspection", i.Id, i.Number, i.ItemId, i.Quantity, Open = i.DoneOn == null }).ToListAsync());
            return found;
        });

        // source: every number that came with one shipment or was made by one job.
        app.MapGet("/labels.pdf", async (int? itemId, int? lotId, string? source, int? jobId, int? copies, string? lang, ErpDb db) =>
        {
            if (copies is < 1 or > 200) throw new RuleException("copies_invalid");
            var english = lang == "en";
            string Name(ItemRow i) => english ? i.NameEn : i.Name;
            List<Label> labels = [];
            if (itemId is not null && await db.Items.FindAsync(itemId) is { } item) labels = [new(item.Code, Name(item), "")];
            else if (jobId is not null && await db.Jobs.Include(j => j.Item).SingleOrDefaultAsync(j => j.Id == jobId) is { } job) labels = [new(job.Number, Name(job.Item!), $"{job.Quantity:0.##} {job.Item!.StockUnit}")];
            else if (lotId is not null || source is not null)
                labels = (await db.Lots.Include(l => l.Item).Where(l => lotId != null ? l.Id == lotId : l.Source == source).OrderBy(l => l.Id).Take(MostLabels).ToListAsync())
                    .Select(l => new Label(l.Number, Name(l.Item!), $"{l.Item!.Code}  {l.CreatedOn:dd.MM.yyyy}{(l.SupplierNumber == "" ? "" : "\n" + l.SupplierNumber)}")).ToList();
            if (labels.Count == 0) throw new NotFoundException();
            return Results.File(Labels.Pdf(labels.SelectMany(l => Enumerable.Repeat(l, copies ?? 1))), "application/pdf");
        });
    }
}
