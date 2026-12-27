using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record WarehouseInput(string Code, string Name, string NameEn, bool Active = true);
public record PlaceInput(string Code, bool Active = true);
/// <param name="Lots">Batch or serial numbers to move first.</param>
public record TransferInput(int ItemId, decimal Quantity, int FromPlaceId, int ToPlaceId, List<int>? Lots = null);
public record NewCount(int WarehouseId);
public record CountedLine(int Id, decimal? Counted);
public record FoundLine(int ItemId, int PlaceId, decimal Counted, int? LotId = null);

/// <summary>Where the goods lie: warehouses, shelves, moves between them, and counting them.</summary>
public static class WarehouseEndpoints
{
    public static void MapWarehouses(this IEndpointRouteBuilder app)
    {
        // Everything on every shelf, with its numbers.
        app.MapGet("/stock-places", async (ErpDb db) =>
        {
            var rows = await db.StockMovements.GroupBy(m => new { m.ItemId, m.PlaceId, m.LotId }).Select(g => new { g.Key.ItemId, g.Key.PlaceId, g.Key.LotId, Quantity = g.Sum(m => m.Quantity) }).Where(x => x.Quantity != 0).ToListAsync();
            var lots = await db.Lots.Where(l => db.StockMovements.Where(m => m.LotId == l.Id).Sum(m => m.Quantity) != 0).ToDictionaryAsync(l => l.Id, l => l.Number);
            return rows.OrderBy(x => x.PlaceId).ThenBy(x => x.ItemId).ThenBy(x => x.LotId).Select(x => new { x.ItemId, x.PlaceId, x.LotId, Lot = x.LotId is { } l ? lots.GetValueOrDefault(l) : null, x.Quantity });
        });

        app.MapPost("/warehouses", async (WarehouseInput r, ErpDb db) =>
        {
            var w = new Warehouse { Code = "", Name = "", NameEn = "", Places = [new()] };
            await Fill(w, r, db);
            db.Add(w);
            await db.SaveChangesAsync();
            return new { w.Id };
        }).Requires(Permission.MoveStock);
        app.MapPut("/warehouses/{id:int}", async (int id, WarehouseInput r, ErpDb db) =>
        {
            var w = await db.Warehouses.Include(x => x.Places).SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            if (!r.Active && w.Active)
            {
                if (w.Places.Any(p => p.Id == StockPlace.Default)) throw new RuleException("place_default");
                foreach (var p in w.Places) await Empty(p.Id, db);
            }
            await Fill(w, r, db);
            await db.SaveChangesAsync();
        }).Requires(Permission.MoveStock);
        app.MapPost("/warehouses/{id:int}/places", async (int id, PlaceInput r, ErpDb db) =>
        {
            if (!await db.Warehouses.AnyAsync(w => w.Id == id)) throw new NotFoundException();
            var place = new StockPlace { WarehouseId = id };
            await FillPlace(place, r, db);
            db.Add(place);
            await db.SaveChangesAsync();
            return new { place.Id };
        }).Requires(Permission.MoveStock);
        app.MapPut("/places/{id:int}", async (int id, PlaceInput r, ErpDb db) =>
        {
            var place = await db.Places.FindAsync(id) ?? throw new NotFoundException();
            if (place.Code == "") throw new RuleException("place_default"); // the place without a code always exists
            if (!r.Active && place.Active) await Empty(id, db);
            await FillPlace(place, r, db);
            await db.SaveChangesAsync();
        }).Requires(Permission.MoveStock);

        app.MapGet("/transfers", async (ErpDb db) => await db.StockMovements.Where(m => m.Reason == "transfer").GroupBy(m => new { m.Reference, m.ItemId }).Select(g => new
        {
            Number = g.Key.Reference, g.Key.ItemId, Last = g.Max(m => m.Id), At = g.Min(m => m.At), By = g.Min(m => m.CreatedBy), Quantity = g.Where(m => m.Quantity > 0).Sum(m => m.Quantity),
            From = g.Where(m => m.Quantity < 0).Min(m => m.PlaceId), To = g.Where(m => m.Quantity > 0).Min(m => m.PlaceId),
        }).OrderByDescending(x => x.Last).Take(100).ToListAsync());

        app.MapPost("/transfers", async (TransferInput r, ErpDb db, StockService stock, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var item = await db.Items.FindAsync(r.ItemId) ?? throw new NotFoundException();
            if (r.Quantity <= 0 || item.WholeUnits && r.Quantity % 1 != 0 || r.FromPlaceId == r.ToPlaceId) throw new RuleException("transfer_invalid");
            await stock.Shelf(item, r.ToPlaceId);
            await stock.CheckChosen(r.Lots, [item.Id]);
            var number = $"TR-{await db.NextNumber("transfer_no")}";
            if (!await stock.Transfer(item.Id, r.Quantity, r.FromPlaceId, r.ToPlaceId, number, user.DisplayName(), r.Lots)) throw new RuleException("stock_short");
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { Number = number };
        }).Requires(Permission.MoveStock);

        app.MapGet("/counts", async (ErpDb db) => await db.CountSheets.OrderByDescending(c => c.Id).Take(100).Select(c => new
        {
            c.Id, c.Number, c.WarehouseId, c.StartedOn, c.FinishedOn, c.CancelledOn, c.CreatedBy, c.FinishedBy, Lines = c.Lines.Count, Counted = c.Lines.Count(l => l.Counted != null), Different = c.Lines.Count(l => l.Counted != null && l.Counted != l.Expected),
        }).ToListAsync());

        app.MapGet("/counts/{id:int}", async (int id, ErpDb db) => await db.CountSheets.Where(c => c.Id == id).Select(c => new
        {
            c.Id, c.Number, c.WarehouseId, c.StartedOn, c.FinishedOn, c.CancelledOn, c.CreatedBy, c.FinishedBy,
            Lines = c.Lines.OrderBy(l => l.Place!.Code).ThenBy(l => l.Item!.Code).ThenBy(l => l.LotId).Select(l => new { l.Id, l.ItemId, l.PlaceId, Place = l.Place!.Code, l.LotId, Lot = l.Lot == null ? null : l.Lot.Number, l.Expected, l.Counted, l.CountedBy }).ToList(),
        }).SingleOrDefaultAsync() is { } sheet ? Results.Ok(sheet) : Results.NotFound());

        app.MapPost("/counts", async (NewCount r, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            if (!await db.Warehouses.AnyAsync(w => w.Id == r.WarehouseId && w.Active)) throw new RuleException("place_invalid");
            if (await db.CountSheets.AnyAsync(c => c.WarehouseId == r.WarehouseId && c.FinishedOn == null && c.CancelledOn == null)) throw new RuleException("count_open");
            var there = await db.StockMovements.Where(m => db.Places.Any(p => p.Id == m.PlaceId && p.WarehouseId == r.WarehouseId)).GroupBy(m => new { m.ItemId, m.PlaceId, m.LotId }).Select(g => new { g.Key.ItemId, g.Key.PlaceId, g.Key.LotId, Quantity = g.Sum(m => m.Quantity) }).Where(x => x.Quantity != 0).ToListAsync();
            // An empty home shelf is on the list too: something may lie there that nobody wrote down.
            var homes = await db.Items.Where(i => i.Active && i.Tracking != Tracking.Serial && db.Places.Any(p => p.Id == i.HomePlaceId && p.WarehouseId == r.WarehouseId)).Select(i => new { i.Id, PlaceId = i.HomePlaceId!.Value }).ToListAsync();
            var sheet = new CountSheet
            {
                Number = $"SC-{await db.NextNumber("count_no")}", WarehouseId = r.WarehouseId, StartedOn = planning.Today, CreatedBy = user.DisplayName(),
                Lines = [.. there.Select(x => new CountLine { ItemId = x.ItemId, PlaceId = x.PlaceId, LotId = x.LotId, Expected = x.Quantity }),
                    .. homes.Where(h => !there.Any(x => x.ItemId == h.Id && x.PlaceId == h.PlaceId)).Select(h => new CountLine { ItemId = h.Id, PlaceId = h.PlaceId })],
            };
            db.Add(sheet);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { sheet.Id, sheet.Number };
        }).Requires(Permission.AdjustStock);

        app.MapPut("/counts/{id:int}", async (int id, List<CountedLine> lines, ErpDb db, StockService stock, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var sheet = await OpenSheet(db, id);
            foreach (var r in lines)
            {
                var line = sheet.Lines.SingleOrDefault(l => l.Id == r.Id) ?? throw new NotFoundException();
                if (r.Counted == line.Counted) continue;
                await Counted(line, line.Item!, r.Counted, stock, user);
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.AdjustStock);

        // Something lies where the records know nothing about it.
        app.MapPost("/counts/{id:int}/lines", async (int id, FoundLine r, ErpDb db, StockService stock, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var sheet = await OpenSheet(db, id);
            var item = await db.Items.FindAsync(r.ItemId) ?? throw new NotFoundException();
            if (!await db.Places.AnyAsync(p => p.Id == r.PlaceId && p.WarehouseId == sheet.WarehouseId)) throw new RuleException("place_invalid");
            if (r.LotId is not null && !await db.Lots.AnyAsync(l => l.Id == r.LotId && l.ItemId == r.ItemId)) throw new NotFoundException();
            if (sheet.Lines.Any(l => l.ItemId == r.ItemId && l.PlaceId == r.PlaceId && l.LotId == r.LotId)) throw new RuleException("count_duplicate");
            var line = new CountLine { ItemId = r.ItemId, PlaceId = r.PlaceId, LotId = r.LotId };
            await Counted(line, item, r.Counted, stock, user);
            sheet.Lines.Add(line);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.AdjustStock);

        app.MapPost("/counts/{id:int}/finish", async (int id, ErpDb db, PlanningService planning, StockService stock, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var sheet = await OpenSheet(db, id);
            if (sheet.Lines.All(l => l.Counted is null)) throw new RuleException("count_empty");
            // What is missing first: a piece that lies on another shelf than written may then be added there.
            foreach (var l in sheet.Lines.Where(l => l.Counted is not null).OrderBy(l => l.Counted - l.Expected))
            {
                await stock.Adjust(l.Item!, l.Counted!.Value - l.Expected, l.LotId, l.PlaceId, sheet.Number, user.DisplayName());
                await db.SaveChangesAsync();
            }
            (sheet.FinishedOn, sheet.FinishedBy) = (planning.Today, user.DisplayName());
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.AdjustStock);

        app.MapPost("/counts/{id:int}/cancel", async (int id, ErpDb db, PlanningService planning) =>
        {
            (await OpenSheet(db, id)).CancelledOn = planning.Today;
            await db.SaveChangesAsync();
        }).Requires(Permission.AdjustStock);

        app.MapGet("/counts/{id:int}/document.{format}", async (int id, string format, string? lang, DocumentBuilder documents) => SupplyEndpoints.File(await documents.CountList(id, lang), format));
    }

    private static async Task<CountSheet> OpenSheet(ErpDb db, int id)
    {
        var sheet = await db.CountSheets.Include(c => c.Lines).ThenInclude(l => l.Item).SingleOrDefaultAsync(c => c.Id == id) ?? throw new NotFoundException();
        return sheet.FinishedOn is null && sheet.CancelledOn is null ? sheet : throw new RuleException("count_closed");
    }

    private static async Task Counted(CountLine line, ItemRow item, decimal? counted, StockService stock, ClaimsPrincipal user)
    {
        if (counted < 0 || item.WholeUnits && counted % 1 != 0 || item.Tracking == Tracking.Serial && line.LotId is not null && counted > 1) throw new RuleException("count_invalid");
        line.Expected = (await stock.Spots(line.ItemId)).Where(s => s.LotId == line.LotId && s.PlaceId == line.PlaceId).Sum(s => s.Quantity);
        (line.Counted, line.CountedBy) = (counted, counted is null ? "" : user.DisplayName());
    }

    private static async Task Empty(int placeId, ErpDb db)
    {
        if (await db.StockMovements.Where(m => m.PlaceId == placeId).GroupBy(m => new { m.ItemId, m.LotId }).AnyAsync(g => g.Sum(m => m.Quantity) != 0)) throw new RuleException("place_not_empty");
    }

    private static async Task Fill(Warehouse w, WarehouseInput r, ErpDb db)
    {
        var code = r.Code.Trim().ToUpperInvariant();
        if (code == "" || string.IsNullOrWhiteSpace(r.Name)) throw new RuleException("record_invalid");
        if (await db.Warehouses.AnyAsync(x => x.Code == code && x.Id != w.Id)) throw new RuleException("code_taken");
        (w.Code, w.Name, w.NameEn, w.Active) = (code, r.Name.Trim(), string.IsNullOrWhiteSpace(r.NameEn) ? r.Name.Trim() : r.NameEn.Trim(), r.Active);
    }

    private static async Task FillPlace(StockPlace p, PlaceInput r, ErpDb db)
    {
        var code = r.Code.Trim().ToUpperInvariant();
        if (code == "") throw new RuleException("record_invalid");
        if (await db.Places.AnyAsync(x => x.Code == code && x.WarehouseId == p.WarehouseId && x.Id != p.Id)) throw new RuleException("code_taken");
        (p.Code, p.Active) = (code, r.Active);
    }
}
