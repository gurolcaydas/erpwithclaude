using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record NewItem(string Code, string Name, string NameEn, ItemType Type, int? DepartmentId, string StockUnit, bool WholeUnits, decimal WeightKg, decimal SafetyStock);
public record NewBomLine(int ParentId, int ComponentId, decimal Quantity, decimal ScrapPct);
public record BomLineChange(decimal Quantity, decimal ScrapPct);
public record NewPrice(decimal MinQuantity, decimal Price, string Currency, DateOnly ValidFrom);
public record NewSupplierPart(int SupplierId, string SupplierItemCode, int RouteId, int LeadTimeDays, decimal MinOrderQty, decimal LotSize, decimal DutyPct, decimal Price, string Currency);
public record PreferredChoice(int RouteId);

public static class ProductEndpoints
{
    private const int MaxPictureBytes = 2 * 1024 * 1024;

    public static void MapProducts(this IEndpointRouteBuilder app)
    {
        app.MapGet("/meta", async (ErpDb db, PlanningService planning) => new
        {
            planning.Today,
            Departments = await db.Departments.OrderBy(d => d.Id).ToListAsync(),
            WorkCenters = await db.WorkCenters.OrderBy(w => w.Id).ToListAsync(),
            Employees = await db.Employees.OrderBy(e => e.Name).ToListAsync(),
            Suppliers = await db.Suppliers.Include(s => s.Routes).OrderBy(s => s.Code).ToListAsync(),
            Currencies = await db.ExchangeRates.Select(r => r.Currency).Distinct().Order().ToListAsync(),
            Company = await db.Settings.Select(s => s.CompanyName).SingleAsync(),
        });

        app.MapGet("/items", async (ErpDb db) => await db.Items.OrderBy(i => i.Code).Select(i => new
        {
            i.Id, i.Code, i.Name, i.NameEn, i.Type, i.DepartmentId, i.StockUnit, i.WholeUnits, i.PurchaseUnit, i.PurchaseToStock, i.WeightKg, i.SafetyStock,
            HasPicture = i.Picture != null,
            OnHand = db.StockMovements.Where(m => m.ItemId == i.Id).Sum(m => m.Quantity),
        }).ToListAsync());

        app.MapPost("/items", async (NewItem r, ErpDb db) =>
        {
            var code = r.Code.Trim().ToUpperInvariant();
            if (code == "" || string.IsNullOrWhiteSpace(r.Name) || r.StockUnit.Trim() == "" || r.WeightKg < 0 || r.SafetyStock < 0) throw new RuleException("item_invalid");
            if (r.Type == ItemType.Make && r.DepartmentId is null) throw new RuleException("department_required");
            if (await db.Items.AnyAsync(i => i.Code == code)) throw new RuleException("code_taken");
            var item = new ItemRow
            {
                Code = code, Name = r.Name.Trim(), NameEn = string.IsNullOrWhiteSpace(r.NameEn) ? r.Name.Trim() : r.NameEn.Trim(), Type = r.Type,
                DepartmentId = r.Type == ItemType.Make ? r.DepartmentId : null, StockUnit = r.StockUnit.Trim(), PurchaseUnit = r.StockUnit.Trim(),
                WholeUnits = r.WholeUnits, WeightKg = r.WeightKg, SafetyStock = r.SafetyStock,
            };
            db.Add(item);
            await db.SaveChangesAsync();
            return new { item.Id };
        }).Requires(Permission.EditProducts);

        app.MapGet("/items/{id:int}/card", async (int id, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var prices = user.Can(Permission.ViewPurchasePrices);
            var today = planning.Today;
            return new
            {
                Movements = await db.StockMovements.Where(m => m.ItemId == id).OrderByDescending(m => m.Id).Take(20)
                    .Select(m => new { m.Quantity, m.Reason, m.Reference, m.CreatedBy, m.At }).ToListAsync(),
                UsedIn = await db.BomLines.Where(b => b.ComponentId == id && b.ValidFrom <= today && (b.ValidTo == null || b.ValidTo > today))
                    .Select(b => new { b.ParentId, b.Quantity }).ToListAsync(),
                Suppliers = await db.SupplierParts.Where(p => p.ItemId == id).OrderByDescending(p => p.Preferred).ThenBy(p => p.Supplier!.Code).Select(p => new
                {
                    p.Id, p.SupplierId, p.SupplierItemCode, p.LeadTimeDays, p.MinOrderQty, p.LotSize, p.DutyPct, p.Preferred, p.PreferredRouteId,
                    Prices = prices ? p.Prices.OrderBy(x => x.MinQuantity).ThenBy(x => x.ValidFrom).ToList() : null,
                }).ToListAsync(),
            };
        });

        app.MapGet("/items/{id:int}/picture", async (int id, ErpDb db) =>
            await db.Pictures.FindAsync(id) is { } p ? Results.File(p.Content, p.ContentType) : Results.NotFound());

        app.MapPut("/items/{id:int}/picture", async (int id, HttpRequest request, ErpDb db) =>
        {
            if (!await db.Items.AnyAsync(i => i.Id == id)) throw new NotFoundException();
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            for (int n; (n = await request.Body.ReadAsync(chunk)) > 0;)
            {
                buffer.Write(chunk, 0, n);
                if (buffer.Length > MaxPictureBytes) throw new RuleException("picture_too_big");
            }
            var content = buffer.ToArray();
            var type = PictureType(content) ?? throw new RuleException("picture_type");
            var picture = await db.Pictures.FindAsync(id);
            if (picture is null) db.Add(new ItemPicture { ItemId = id, Content = content, ContentType = type });
            else (picture.Content, picture.ContentType) = (content, type);
            await db.SaveChangesAsync();
        }).Requires(Permission.EditProducts);

        app.MapGet("/items/{id:int}/bom", async (int id, decimal? quantity, PlanningService planning, ClaimsPrincipal user) =>
        {
            var data = await planning.Load();
            if (data.Items.All(i => i.Id != id)) throw new NotFoundException();
            if (quantity is <= 0) throw new RuleException("quantity_invalid");
            if (user.Can(Permission.ViewCosts))
            {
                try { return new { Tree = new Costing(data, planning.Today).Explode(id, quantity ?? 1), Problem = (string?)null }; }
                catch (MissingCostDataException e) { return new { Tree = Costing.Structure(data, planning.Today, id, quantity ?? 1), Problem = (string?)e.Message }; }
            }
            return new { Tree = Costing.Structure(data, planning.Today, id, quantity ?? 1), Problem = (string?)null };
        });

        app.MapPost("/bom-lines", async (NewBomLine r, ErpDb db, PlanningService planning) =>
        {
            CheckLine(r.Quantity, r.ScrapPct);
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(2)"); // two edits at once could each be fine but form a loop together
            var data = await planning.Load();
            if (data.Items.SingleOrDefault(i => i.Id == r.ParentId)?.Type != ItemType.Make || data.Items.All(i => i.Id != r.ComponentId)) throw new RuleException("bom_parent");
            var bom = new Bom(data.BomLines, planning.Today);
            if (bom.WouldCreateCycle(r.ParentId, r.ComponentId)) throw new RuleException("bom_loop");
            if (bom.Components(r.ParentId).Any(c => c.ComponentId == r.ComponentId)) throw new RuleException("bom_duplicate");
            db.Add(new BomLineRow { ParentId = r.ParentId, ComponentId = r.ComponentId, Quantity = r.Quantity, ScrapPct = r.ScrapPct, ValidFrom = planning.Today });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.EditProducts);

        app.MapPut("/bom-lines/{id:int}", async (int id, BomLineChange r, ErpDb db, PlanningService planning) =>
        {
            CheckLine(r.Quantity, r.ScrapPct);
            var line = await OpenLine(db, id);
            line.ValidTo = planning.Today;
            db.Add(new BomLineRow { ParentId = line.ParentId, ComponentId = line.ComponentId, Quantity = r.Quantity, ScrapPct = r.ScrapPct, ValidFrom = planning.Today });
            await db.SaveChangesAsync();
        }).Requires(Permission.EditProducts);

        app.MapDelete("/bom-lines/{id:int}", async (int id, ErpDb db, PlanningService planning) =>
        {
            (await OpenLine(db, id)).ValidTo = planning.Today;
            await db.SaveChangesAsync();
        }).Requires(Permission.EditProducts);

        app.MapPost("/items/{id:int}/suppliers", async (int id, NewSupplierPart r, ErpDb db, PlanningService planning) =>
        {
            var item = await db.Items.FindAsync(id) ?? throw new NotFoundException();
            if (item.Type != ItemType.Buy) throw new RuleException("item_not_bought");
            if (string.IsNullOrWhiteSpace(r.SupplierItemCode) || r.LeadTimeDays < 0 || r.MinOrderQty < 0 || r.LotSize < 0 || r.DutyPct < 0) throw new RuleException("supplier_part_invalid");
            if (!await db.Set<SupplierRoute>().AnyAsync(x => x.Id == r.RouteId && x.SupplierId == r.SupplierId)) throw new RuleException("route_invalid");
            if (await db.SupplierParts.AnyAsync(p => p.ItemId == id && p.SupplierId == r.SupplierId)) throw new RuleException("supplier_duplicate");
            await CheckPrice(db, 0, r.Price, r.Currency);
            db.Add(new SupplierPart
            {
                ItemId = id, SupplierId = r.SupplierId, SupplierItemCode = r.SupplierItemCode.Trim(), PreferredRouteId = r.RouteId, LeadTimeDays = r.LeadTimeDays,
                MinOrderQty = r.MinOrderQty, LotSize = r.LotSize, DutyPct = r.DutyPct, ImportVatPct = 20, Preferred = !await db.SupplierParts.AnyAsync(p => p.ItemId == id),
                Prices = [new SupplierPrice { Price = r.Price, Currency = r.Currency, ValidFrom = planning.Today }],
            });
            await db.SaveChangesAsync();
        }).Requires(Permission.EditProducts);

        app.MapPost("/supplier-parts/{id:int}/prices", async (int id, NewPrice r, ErpDb db) =>
        {
            await CheckPrice(db, r.MinQuantity, r.Price, r.Currency);
            var prices = await db.Set<SupplierPrice>().Where(p => p.SupplierPartId == id && p.MinQuantity == r.MinQuantity).ToListAsync();
            if (prices.Any(p => p.ValidFrom > r.ValidFrom)) throw new RuleException("price_later_exists");
            foreach (var old in prices.Where(p => p.ValidTo is null || p.ValidTo > r.ValidFrom)) old.ValidTo = r.ValidFrom;
            db.Add(new SupplierPrice { SupplierPartId = id, MinQuantity = r.MinQuantity, Price = r.Price, Currency = r.Currency, ValidFrom = r.ValidFrom });
            await db.SaveChangesAsync();
        }).Requires(Permission.EditProducts);

        app.MapPost("/supplier-parts/{id:int}/prefer", async (int id, PreferredChoice r, ErpDb db) =>
        {
            var part = await db.SupplierParts.FindAsync(id) ?? throw new NotFoundException();
            if (!await db.Set<SupplierRoute>().AnyAsync(x => x.Id == r.RouteId && x.SupplierId == part.SupplierId)) throw new RuleException("route_invalid");
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.SupplierParts.Where(p => p.ItemId == part.ItemId && p.Id != id).ExecuteUpdateAsync(p => p.SetProperty(x => x.Preferred, false));
            (part.Preferred, part.PreferredRouteId) = (true, r.RouteId);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.EditProducts);

        // Every supplier and route for one item, with the full cost at our door and the arrival date if ordered today.
        app.MapGet("/items/{id:int}/options", async (int id, decimal quantity, DateOnly? neededBy, ErpDb db, PlanningService planning) =>
        {
            if (quantity <= 0) throw new RuleException("quantity_invalid");
            var data = await planning.Load();
            var item = data.Items.SingleOrDefault(i => i.Id == id) ?? throw new NotFoundException();
            var costing = new Costing(data, planning.Today);
            var calendar = new WorkCalendar(data.Holidays, data.WorkingSaturdays);
            var parts = await db.SupplierParts.AsNoTracking().Where(p => p.ItemId == id).Include(p => p.Supplier!.Routes).Include(p => p.Prices).ToListAsync();
            return parts.SelectMany(p => p.Supplier!.Routes.Select(r => (Part: p, Option: PlanningService.Option(p, r)))).Select(x =>
            {
                var o = x.Option;
                var ordered = o.OrderQuantity(quantity);
                var days = o.LeadTimeDays + o.TransitDays + o.CustomsDays + item.InboundDays;
                var arrival = calendar.NextWorkingDay(planning.Today.AddDays(days));
                LandedCost? landed = null;
                string? problem = null;
                try { landed = costing.Landed(o, ordered); }
                catch (MissingCostDataException e) { problem = e.Message; }
                return new
                {
                    o.SupplierPartId, o.RouteId, o.SupplierCode, o.SupplierName, o.Mode, o.Terms, TotalDays = days, OrderQuantity = ordered,
                    ArrivalIfOrderedToday = arrival, OnTime = neededBy is null || arrival <= neededBy, Landed = landed,
                    UnitCostTry = landed?.Cost.Total / ordered, Problem = problem,
                    InPlan = x.Part.Preferred && x.Part.PreferredRouteId == o.RouteId,
                };
            }).OrderBy(x => x.UnitCostTry ?? decimal.MaxValue).ToList();
        }).Requires(Permission.ViewPurchasePrices);
    }

    private static void CheckLine(decimal quantity, decimal scrap)
    {
        if (quantity <= 0 || scrap is < 0 or > 100) throw new RuleException("bom_line_invalid");
    }

    private static async Task CheckPrice(ErpDb db, decimal minQuantity, decimal price, string currency)
    {
        if (minQuantity < 0 || price <= 0) throw new RuleException("price_invalid");
        if (currency != "TRY" && !await db.ExchangeRates.AnyAsync(r => r.Currency == currency)) throw new RuleException("currency_unknown");
    }

    private static async Task<BomLineRow> OpenLine(ErpDb db, int id) =>
        await db.BomLines.SingleOrDefaultAsync(b => b.Id == id && b.ValidTo == null) ?? throw new NotFoundException();

    /// <summary>Decided from the content, not from what the browser claims.</summary>
    private static string? PictureType(byte[] b) =>
        b.AsSpan().StartsWith((byte[])[0x89, 0x50, 0x4E, 0x47]) ? "image/png"
        : b.AsSpan().StartsWith((byte[])[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : b.Length > 12 && b.AsSpan().StartsWith("RIFF"u8) && b.AsSpan(8).StartsWith("WEBP"u8) ? "image/webp" : null;
}
