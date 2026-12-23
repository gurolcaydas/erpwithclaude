using Erp.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <summary>Moves goods in and out of stock, with their batch or serial numbers. Callers hold the stock lock and save.</summary>
public class StockService(ErpDb db, PlanningService planning)
{
    private const int MostSerials = 1000;

    /// <summary>New goods. An item that needs a check waits on hold instead of entering the stock.</summary>
    public async Task Put(ItemRow item, decimal quantity, InspectionSource source, string reference, string by, string supplierNumber = "", int? purchaseLine = null)
    {
        var lots = await NewLots(item, quantity, reference, supplierNumber);
        if (item.Inspect) await Hold(item.Id, quantity, source, reference, lots, purchaseLine);
        else Add(item.Id, quantity, lots, source == InspectionSource.Job ? "job_output" : "receipt", reference, by);
    }

    public async Task Hold(int itemId, decimal quantity, InspectionSource source, string reference, List<(Lot Lot, decimal Quantity)> lots, int? purchaseLine = null) => db.Add(new Inspection
    {
        Number = $"QC-{await db.NextNumber("inspection_no")}", ItemId = itemId, Source = source, Reference = reference, PurchaseOrderLineId = purchaseLine, Quantity = quantity, CreatedOn = planning.Today,
        Lots = lots.Select(l => new InspectionLot { LotId = l.Lot.Id, Quantity = l.Quantity }).ToList(),
    });

    /// <summary>Chosen batches first, then stock without a number, then the oldest. False when there is not enough.</summary>
    public async Task<bool> Take(int itemId, decimal quantity, string reason, string reference, string by, IReadOnlyList<int>? chosen = null)
    {
        var stock = await ByLot(itemId);
        var order = stock.Where(s => s.Quantity > 0).OrderBy(s => s.LotId is { } id && chosen is not null && chosen.Contains(id) ? 0 : 1).ThenBy(s => s.LotId ?? 0).ToList();
        if (stock.Sum(s => s.Quantity) < quantity) return false;
        foreach (var s in order)
        {
            if (quantity <= 0) break;
            var part = Math.Min(quantity, s.Quantity);
            Move(itemId, -part, s.LotId, reason, reference, by);
            quantity -= part;
        }
        return true;
    }

    /// <summary>A scanned number that is not on the shelf means the wrong goods were picked, so stop before anything is written.</summary>
    public async Task CheckChosen(IReadOnlyList<int>? chosen, IEnumerable<int> items)
    {
        if (chosen is null or []) return;
        var allowed = items.ToHashSet();
        var lots = await db.Lots.Where(l => chosen.Contains(l.Id)).Select(l => new { l.Id, l.Number, l.ItemId, Left = db.StockMovements.Where(m => m.LotId == l.Id).Sum(m => m.Quantity) }).ToListAsync();
        if (lots.Count != chosen.Distinct().Count()) throw new NotFoundException();
        if (lots.FirstOrDefault(l => l.Left <= 0 || !allowed.Contains(l.ItemId)) is { } wrong) throw new RuleException("lot_unavailable", wrong.Number);
    }

    /// <summary>Undoes a delivery that never left, with the same numbers.</summary>
    public async Task TakeBack(CustomerOrder order, string by)
    {
        foreach (var x in await Delivered(order)) Move(order.ItemId, x.Quantity, x.LotId, "delivery_cancelled", order.Number, by);
    }

    public async Task<List<(int? LotId, decimal Quantity)>> Delivered(CustomerOrder order) =>
        (await db.StockMovements.Where(m => m.Reference == order.Number && m.ItemId == order.ItemId && (m.Reason == "delivery" || m.Reason == "delivery_cancelled"))
            .GroupBy(m => m.LotId).Select(g => new { g.Key, Quantity = -g.Sum(m => m.Quantity) }).ToListAsync()).Where(x => x.Quantity > 0).Select(x => (x.Key, x.Quantity)).ToList();

    public async Task Count(ItemRow item, decimal counted, string reason, string by, int? lotId)
    {
        var stock = await ByLot(item.Id);
        if (lotId is not null)
        {
            if (!await db.Lots.AnyAsync(l => l.Id == lotId && l.ItemId == item.Id)) throw new NotFoundException();
            if (item.Tracking == Tracking.Serial && counted > 1) throw new RuleException("count_invalid");
            var change = counted - stock.Where(s => s.LotId == lotId).Sum(s => s.Quantity);
            if (change != 0) Move(item.Id, change, lotId, "count", reason, by);
            return;
        }
        var difference = counted - stock.Sum(s => s.Quantity);
        if (difference < 0) await Take(item.Id, -difference, "count", reason, by);
        else if (difference > 0) Add(item.Id, difference, await NewLots(item, difference, reason, ""), "count", reason, by);
    }

    public void Add(int itemId, decimal quantity, List<(Lot Lot, decimal Quantity)> lots, string reason, string reference, string by)
    {
        if (lots.Count == 0) Move(itemId, quantity, null, reason, reference, by);
        foreach (var l in lots) Move(itemId, l.Quantity, l.Lot.Id, reason, reference, by);
    }

    public void Move(int itemId, decimal quantity, int? lotId, string reason, string reference, string by) =>
        db.Add(new StockMovement { ItemId = itemId, Quantity = quantity, LotId = lotId, Reason = reason, Reference = reference, CreatedBy = by, At = planning.Now });

    private async Task<List<(int? LotId, decimal Quantity)>> ByLot(int itemId) =>
        (await db.StockMovements.Where(m => m.ItemId == itemId).GroupBy(m => m.LotId).Select(g => new { g.Key, Quantity = g.Sum(m => m.Quantity) }).ToListAsync()).Select(x => (x.Key, x.Quantity)).ToList();

    private async Task<List<(Lot, decimal)>> NewLots(ItemRow item, decimal quantity, string source, string supplierNumber)
    {
        if (item.Tracking == Tracking.None) return [];
        if (item.Tracking == Tracking.Serial && (quantity % 1 != 0 || quantity > MostSerials)) throw new RuleException("serial_quantity");
        var lots = new List<(Lot, decimal)>();
        var (letter, count) = item.Tracking == Tracking.Serial ? ("S", (int)quantity) : ("L", 1);
        for (var i = 0; i < count; i++)
        {
            var lot = new Lot { ItemId = item.Id, Number = $"{letter}{await db.NextNumber("lot_no")}", SupplierNumber = supplierNumber.Trim(), Source = source, CreatedOn = planning.Today };
            lots.Add((lot, item.Tracking == Tracking.Serial ? 1 : quantity));
        }
        db.AddRange(lots.Select(l => l.Item1));
        await db.SaveChangesAsync(); // movements refer to them by id
        return lots;
    }
}
