using Erp.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <summary>Goods of one batch on one shelf.</summary>
public record Spot(int? LotId, int PlaceId, decimal Quantity);

/// <summary>Moves goods in and out of stock, with their shelf and their batch or serial numbers. Callers hold the stock lock and save.</summary>
public class StockService(ErpDb db, PlanningService planning)
{
    private const int MostSerials = 1000;

    /// <summary>New goods. An item that needs a check waits on hold instead of entering the stock.</summary>
    /// <param name="place">Null means the shelf where the item normally lies.</param>
    public async Task Put(ItemRow item, decimal quantity, InspectionSource source, string reference, string by, string supplierNumber = "", int? purchaseLine = null, int? place = null)
    {
        var lots = await NewLots(item, quantity, reference, supplierNumber);
        if (item.Inspect) await Hold(item.Id, quantity, source, reference, lots, purchaseLine);
        else Add(item.Id, quantity, lots, source == InspectionSource.Job ? "job_output" : "receipt", reference, by, await Shelf(item, place));
    }

    public async Task Hold(int itemId, decimal quantity, InspectionSource source, string reference, List<(Lot Lot, decimal Quantity)> lots, int? purchaseLine = null) => db.Add(new Inspection
    {
        Number = $"QC-{await db.NextNumber("inspection_no")}", ItemId = itemId, Source = source, Reference = reference, PurchaseOrderLineId = purchaseLine, Quantity = quantity, CreatedOn = planning.Today,
        Lots = lots.Select(l => new InspectionLot { LotId = l.Lot.Id, Quantity = l.Quantity }).ToList(),
    });

    /// <summary>Chosen batches first, then stock without a number, then the oldest. False when there is not enough.</summary>
    /// <param name="warehouse">Only take goods from this warehouse.</param>
    public async Task<bool> Take(int itemId, decimal quantity, string reason, string reference, string by, IReadOnlyList<int>? chosen = null, int? warehouse = null, int? despatch = null)
    {
        var stock = await Spots(itemId);
        if (warehouse is not null)
        {
            var places = await db.Places.Where(p => p.WarehouseId == warehouse).Select(p => p.Id).ToListAsync();
            stock = stock.Where(s => places.Contains(s.PlaceId)).ToList();
        }
        if (Pick(stock, quantity, chosen) is not { } picked) return false;
        foreach (var s in picked) Move(itemId, -s.Quantity, s.LotId, s.PlaceId, reason, reference, by, despatch);
        return true;
    }

    /// <summary>Puts goods on another shelf. They keep their numbers.</summary>
    public async Task<bool> Transfer(int itemId, decimal quantity, int from, int to, string reference, string by, IReadOnlyList<int>? chosen = null)
    {
        if (Pick((await Spots(itemId)).Where(s => s.PlaceId == from).ToList(), quantity, chosen) is not { } picked) return false;
        foreach (var s in picked)
        {
            Move(itemId, -s.Quantity, s.LotId, from, "transfer", reference, by);
            Move(itemId, s.Quantity, s.LotId, to, "transfer", reference, by);
        }
        return true;
    }

    private static List<Spot>? Pick(List<Spot> stock, decimal quantity, IReadOnlyList<int>? chosen)
    {
        if (stock.Sum(s => s.Quantity) < quantity) return null;
        var picked = new List<Spot>();
        foreach (var s in stock.Where(s => s.Quantity > 0).OrderBy(s => s.LotId is { } id && chosen is not null && chosen.Contains(id) ? 0 : 1).ThenBy(s => s.LotId ?? 0).ThenBy(s => s.PlaceId))
        {
            if (quantity <= 0) break;
            var part = Math.Min(quantity, s.Quantity);
            picked.Add(s with { Quantity = part });
            quantity -= part;
        }
        return picked;
    }

    /// <summary>The place a person chose, or else the usual one. Refuses places that are closed.</summary>
    public async Task<int> Shelf(ItemRow item, int? chosen)
    {
        var id = chosen ?? item.HomePlaceId ?? StockPlace.Default;
        if (await db.Places.AnyAsync(p => p.Id == id && p.Active && p.Warehouse!.Active)) return id;
        return chosen is null ? StockPlace.Default : throw new RuleException("place_invalid");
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

    /// <summary>Undoes a delivery that never left. The goods go back to their shelves with the same numbers.</summary>
    public async Task TakeBack(CustomerOrder order, Despatch despatch, string by)
    {
        // Deliveries from before partial shipping have no link, but such an order had only one at a time.
        var left = await db.StockMovements.Where(m => m.Reference == order.Number && m.ItemId == order.ItemId && (m.Reason == "delivery" || m.Reason == "delivery_cancelled") && (m.DespatchId == despatch.Id || m.DespatchId == null))
            .GroupBy(m => new { m.LotId, m.PlaceId, m.DespatchId }).Select(g => new { g.Key, Quantity = -g.Sum(m => m.Quantity) }).ToListAsync();
        foreach (var x in left.Where(x => x.Quantity > 0)) Move(order.ItemId, x.Quantity, x.Key.LotId, x.Key.PlaceId, "delivery_cancelled", order.Number, by, x.Key.DespatchId);
    }

    public async Task<List<(int? LotId, decimal Quantity)>> Delivered(CustomerOrder order) =>
        (await db.StockMovements.Where(m => m.Reference == order.Number && m.ItemId == order.ItemId && (m.Reason == "delivery" || m.Reason == "delivery_cancelled"))
            .GroupBy(m => m.LotId).Select(g => new { g.Key, Quantity = -g.Sum(m => m.Quantity) }).ToListAsync()).Where(x => x.Quantity > 0).Select(x => (x.Key, x.Quantity)).ToList();

    /// <summary>Sets what is really there: of the whole item, of one batch, on one shelf, or both.</summary>
    public async Task Count(ItemRow item, decimal counted, string reason, string by, int? lotId, int? place = null)
    {
        var all = await Spots(item.Id);
        if (lotId is not null && !await db.Lots.AnyAsync(l => l.Id == lotId && l.ItemId == item.Id)) throw new NotFoundException();
        var stock = all.Where(s => (lotId is null || s.LotId == lotId) && (place is null || s.PlaceId == place)).ToList();
        var difference = counted - stock.Sum(s => s.Quantity);
        // One serial number is one piece, wherever it lies.
        if (lotId is not null && item.Tracking == Tracking.Serial && all.Where(s => s.LotId == lotId).Sum(s => s.Quantity) + difference > 1) throw new RuleException("count_invalid");
        if (difference < 0) foreach (var s in Pick(stock, -difference, null)!) Move(item.Id, -s.Quantity, s.LotId, s.PlaceId, "count", reason, by);
        else if (difference > 0 && lotId is not null) Move(item.Id, difference, lotId, stock.FirstOrDefault(s => s.Quantity > 0)?.PlaceId ?? await Shelf(item, place), "count", reason, by);
        else if (difference > 0) Add(item.Id, difference, await NewLots(item, difference, reason, ""), "count", reason, by, await Shelf(item, place));
    }

    /// <summary>Adds what a finished count found too much or too little on one shelf. Goods that moved since the count stay moved.</summary>
    public async Task Adjust(ItemRow item, decimal difference, int? lotId, int place, string reference, string by)
    {
        if (difference == 0) return;
        if (difference > 0 && lotId is null)
        {
            Add(item.Id, difference, await NewLots(item, difference, reference, ""), "count", reference, by, place);
            return;
        }
        var spots = await Spots(item.Id);
        if (difference < 0 && spots.Where(s => s.LotId == lotId && s.PlaceId == place).Sum(s => s.Quantity) + difference < 0) throw new RuleException("count_moved", item.Code);
        if (item.Tracking == Tracking.Serial && spots.Where(s => s.LotId == lotId).Sum(s => s.Quantity) + difference > 1) throw new RuleException("count_moved", item.Code);
        Move(item.Id, difference, lotId, place, "count", reference, by);
    }

    public void Add(int itemId, decimal quantity, List<(Lot Lot, decimal Quantity)> lots, string reason, string reference, string by, int place)
    {
        if (lots.Count == 0) Move(itemId, quantity, null, place, reason, reference, by);
        foreach (var l in lots) Move(itemId, l.Quantity, l.Lot.Id, place, reason, reference, by);
    }

    public void Move(int itemId, decimal quantity, int? lotId, int place, string reason, string reference, string by, int? despatch = null) =>
        db.Add(new StockMovement { ItemId = itemId, Quantity = quantity, LotId = lotId, PlaceId = place, DespatchId = despatch, Reason = reason, Reference = reference, CreatedBy = by, At = planning.Now });

    /// <summary>What is saved. Movements added since the last save are not in it.</summary>
    public async Task<List<Spot>> Spots(int itemId) =>
        (await db.StockMovements.Where(m => m.ItemId == itemId).GroupBy(m => new { m.LotId, m.PlaceId }).Select(g => new { g.Key, Quantity = g.Sum(m => m.Quantity) }).ToListAsync()).Select(x => new Spot(x.Key.LotId, x.Key.PlaceId, x.Quantity)).ToList();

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
