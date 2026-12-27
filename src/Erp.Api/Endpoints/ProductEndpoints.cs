using System.Security.Claims;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record NewItem(string Code, string Name, string NameEn, ItemType Type, int? DepartmentId, string StockUnit, bool WholeUnits, decimal WeightKg, decimal SafetyStock,
    string PurchaseUnit = "", decimal PurchaseToStock = 1, int InboundDays = 0, decimal JobLotSize = 0, decimal VatPct = 20, string CustomsCode = "", bool Active = true, Tracking Tracking = Tracking.None, bool Inspect = false, string Barcode = "", int? HomePlaceId = null);
public record NewBomLine(int ParentId, int ComponentId, decimal Quantity, decimal ScrapPct, int? VersionId = null);
public record BomLineChange(decimal Quantity, decimal ScrapPct);
/// <param name="CopyFrom">Start with the parts of this version instead of the one that is valid then.</param>
public record NewBomVersion(DateOnly ValidFrom, string Note, int? CopyFrom = null);
public record BomVersionChange(DateOnly ValidFrom, string Note);
/// <param name="LastDay">Last day the price holds. Empty means until a new price is entered.</param>
public record NewPrice(decimal MinQuantity, decimal Price, string Currency, DateOnly ValidFrom, DateOnly? LastDay = null);
public record PriceEnd(DateOnly? LastDay);
public record SupplierPartChange(string SupplierItemCode, int LeadTimeDays, decimal MinOrderQty, decimal LotSize, decimal DutyPct, decimal ImportVatPct);
public record RoutingStepInput(int Sequence, string Name, string NameEn, int? WorkCenterId, decimal SetupHours, decimal RunHoursPerUnit, decimal SubcontractPriceTry, int SubcontractDays, int? SupplierId = null);
/// <param name="PlaceId">Counts one shelf instead of all of them.</param>
/// <param name="LotId">Counts one batch instead of the whole item.</param>
public record StockCount(decimal Counted, string Reason, int? LotId = null, int? PlaceId = null);
public record NewSupplierPart(int SupplierId, string SupplierItemCode, int RouteId, int LeadTimeDays, decimal MinOrderQty, decimal LotSize, decimal DutyPct, decimal Price, string Currency, DateOnly? LastDay = null);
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
            WorkCenters = (await db.WorkCenters.AsNoTracking().Include(w => w.Lines).ThenInclude(l => l.Shifts).ThenInclude(s => s.Shift).Include(w => w.Lines).ThenInclude(l => l.Days).AsSplitQuery().OrderBy(w => w.Id).ToListAsync())
                .Select(w => new
                {
                    w.Id, w.Code, w.Name, w.NameEn, w.DepartmentId,
                    Lines = w.Lines.OrderBy(l => l.Code).Select(l => new
                    {
                        l.Id, l.Code, l.Name, l.NameEn, l.WorkCenterId, l.Stations, l.Active, l.HoursPerDay, ShiftIds = l.Shifts.Select(s => s.ShiftId),
                        Days = l.Days.Where(d => d.Date >= planning.Today).OrderBy(d => d.Date).Select(d => new { d.Date, d.Hours, d.Note }),
                    }),
                }),
            Shifts = await db.Shifts.OrderBy(s => s.Start).ToListAsync(),
            Customers = await db.Customers.OrderBy(c => c.Name).Select(c => new { c.Id, c.Code, c.Name, c.Country, c.CountryCode, c.Active, c.PaymentDays, c.Currency }).ToListAsync(),
            Units = Ubl.Units.Keys,
            Employees = await db.Employees.OrderBy(e => e.Name).ToListAsync(),
            Suppliers = await db.Suppliers.Include(s => s.Routes).OrderBy(s => s.Code).ToListAsync(),
            Currencies = await db.ExchangeRates.Select(r => r.Currency).Distinct().Order().ToListAsync(),
            Rates = await PriceEndpoints.Rates(db, planning.Today),
            Warehouses = await db.Warehouses.OrderBy(w => w.Id).Select(w => new { w.Id, w.Code, w.Name, w.NameEn, w.Active, Places = w.Places.OrderBy(p => p.Code).Select(p => new { p.Id, p.Code, p.Active }).ToList() }).ToListAsync(),
            Company = await db.Settings.Select(s => s.CompanyName).SingleAsync(),
        });

        app.MapGet("/items", async (ErpDb db) => await db.Items.OrderBy(i => i.Code).Select(i => new
        {
            i.Id, i.Code, i.Name, i.NameEn, i.Type, i.DepartmentId, i.StockUnit, i.WholeUnits, i.PurchaseUnit, i.PurchaseToStock, i.WeightKg, i.SafetyStock,
            i.InboundDays, i.JobLotSize, i.VatPct, i.CustomsCode, i.Active, i.Tracking, i.Inspect, i.Barcode, i.HomePlaceId,
            OnHold = db.Inspections.Where(x => x.ItemId == i.Id && x.DoneOn == null).Sum(x => x.Quantity),
            HasPicture = i.Picture != null,
            OnHand = db.StockMovements.Where(m => m.ItemId == i.Id).Sum(m => m.Quantity),
        }).ToListAsync());

        app.MapPost("/items", async (NewItem r, ErpDb db) =>
        {
            var item = new ItemRow { Code = "", Name = "", NameEn = "", Type = r.Type };
            await FillItem(item, r, db);
            db.Add(item);
            await db.SaveChangesAsync();
            return new { item.Id };
        }).Requires(Permission.EditProducts);

        app.MapPut("/items/{id:int}", async (int id, NewItem r, ErpDb db) =>
        {
            var item = await db.Items.FindAsync(id) ?? throw new NotFoundException();
            await CheckInUse(item, r, db);
            await FillItem(item, r, db);
            await db.SaveChangesAsync();
        }).Requires(Permission.EditProducts);

        // Says what is really on the shelf. The difference is written as a movement.
        app.MapPost("/items/{id:int}/count", async (int id, StockCount r, ErpDb db, StockService stock, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.LockStock();
            var item = await db.Items.FindAsync(id) ?? throw new NotFoundException();
            if (r.Counted < 0 || item.WholeUnits && r.Counted % 1 != 0 || string.IsNullOrWhiteSpace(r.Reason)) throw new RuleException("count_invalid");
            await stock.Count(item, r.Counted, r.Reason.Trim(), user.DisplayName(), r.LotId, r.PlaceId);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.AdjustStock);

        // The steps are the sub-jobs a job passes through, such as line, paint shop, packaging.
        app.MapPost("/items/{id:int}/steps", async (int id, RoutingStepInput r, ErpDb db) =>
        {
            if ((await db.Items.FindAsync(id))?.Type != ItemType.Make) throw new RuleException("bom_parent");
            var step = new RoutingStepRow { ItemId = id, Name = "", NameEn = "" };
            await FillStep(step, r, db);
        }).Requires(Permission.EditProducts);
        app.MapPut("/steps/{id:int}", async (int id, RoutingStepInput r, ErpDb db) => await FillStep(await db.RoutingSteps.FindAsync(id) ?? throw new NotFoundException(), r, db)).Requires(Permission.EditProducts);
        app.MapDelete("/steps/{id:int}", async (int id, ErpDb db) =>
        {
            db.Remove(await db.RoutingSteps.FindAsync(id) ?? throw new NotFoundException());
            await db.SaveChangesAsync();
        }).Requires(Permission.EditProducts);

        app.MapGet("/items/{id:int}/card", async (int id, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var prices = user.Can(Permission.ViewPurchasePrices);
            var today = planning.Today;
            return new
            {
                Movements = await db.StockMovements.Where(m => m.ItemId == id).OrderByDescending(m => m.Id).Take(20)
                    .Select(m => new { m.Quantity, Lot = db.Lots.Where(l => l.Id == m.LotId).Select(l => l.Number).SingleOrDefault(), m.PlaceId, m.Reason, m.Reference, m.CreatedBy, m.At }).ToListAsync(),
                Places = (await db.StockMovements.Where(m => m.ItemId == id).GroupBy(m => new { m.PlaceId, m.LotId }).Select(g => new { g.Key.PlaceId, g.Key.LotId, Quantity = g.Sum(m => m.Quantity) }).Where(x => x.Quantity != 0).ToListAsync())
                    .GroupBy(x => x.PlaceId).Select(g => new { PlaceId = g.Key, Quantity = g.Sum(x => x.Quantity), Lots = g.Count(x => x.LotId != null) }).OrderBy(x => x.PlaceId),
                Checks = await db.QualityChecks.Where(c => c.ItemId == id).OrderBy(c => c.Sequence).ThenBy(c => c.Id).ToListAsync(),
                Steps = await db.RoutingSteps.Where(s => s.ItemId == id).OrderBy(s => s.Sequence).Select(s => new
                {
                    s.Id, s.Sequence, s.Name, s.NameEn, s.WorkCenterId, s.SetupHours, s.RunHoursPerUnit, SubcontractPriceTry = user.Can(Permission.ViewCosts) ? s.SubcontractPriceTry : (decimal?)null, s.SubcontractDays, s.SupplierId,
                }).ToListAsync(),
                UsedIn = BomService.Lines(await db.BomVersions.AsNoTracking().Include(v => v.Lines).ToListAsync()).Where(b => b.ComponentId == id && Validity.Covers(b.ValidFrom, b.ValidTo, today))
                    .Select(b => new { b.ParentId, b.Quantity }),
                Suppliers = await db.SupplierParts.Where(p => p.ItemId == id).OrderByDescending(p => p.Preferred).ThenBy(p => p.Supplier!.Code).Select(p => new
                {
                    p.Id, p.SupplierId, p.SupplierItemCode, p.LeadTimeDays, p.MinOrderQty, p.LotSize, p.DutyPct, p.ImportVatPct, p.Preferred, p.PreferredRouteId,
                    Prices = prices ? p.Prices.OrderBy(x => x.MinQuantity).ThenBy(x => x.ValidFrom).ToList() : null,
                }).ToListAsync(),
            };
        });

        app.MapGet("/items/{id:int}/picture", async (int id, ErpDb db) =>
            await db.Pictures.FindAsync(id) is { } p ? Results.File(p.Content, p.ContentType) : Results.NotFound());

        app.MapPut("/items/{id:int}/picture", async (int id, HttpRequest request, ErpDb db) =>
        {
            if (!await db.Items.AnyAsync(i => i.Id == id)) throw new NotFoundException();
            var content = await ReadFile(request, MaxPictureBytes, "picture_too_big");
            var type = PictureType(content) ?? throw new RuleException("picture_type");
            var picture = await db.Pictures.FindAsync(id);
            if (picture is null) db.Add(new ItemPicture { ItemId = id, Content = content, ContentType = type });
            else (picture.Content, picture.ContentType) = (content, type);
            await db.SaveChangesAsync();
        }).Requires(Permission.EditProducts);

        app.MapGet("/items/{id:int}/bom", async (int id, decimal? quantity, int? versionId, ErpDb db, PlanningService planning, ClaimsPrincipal user) =>
        {
            var data = await planning.Load();
            if (data.Items.All(i => i.Id != id)) throw new NotFoundException();
            if (quantity is <= 0) throw new RuleException("quantity_invalid");
            if (versionId is not null)
                data = BomService.With(data, await db.BomVersions.AsNoTracking().Include(v => v.Lines).SingleOrDefaultAsync(v => v.Id == versionId && v.ItemId == id) ?? throw new NotFoundException());
            if (user.Can(Permission.ViewCosts))
            {
                try { return new { Tree = new Costing(data, planning.Today).Explode(id, quantity ?? 1), Problem = (string?)null }; }
                catch (MissingCostDataException e) { return new { Tree = Costing.Structure(data, planning.Today, id, quantity ?? 1), Problem = (string?)e.Message }; }
            }
            return new { Tree = Costing.Structure(data, planning.Today, id, quantity ?? 1), Problem = (string?)null };
        });

        // Every version with what changed against the one before, and the jobs made to it.
        app.MapGet("/items/{id:int}/bom-versions", async (int id, ErpDb db, PlanningService planning, BomService boms) =>
        {
            var versions = await boms.Versions(id);
            var today = BomService.On(versions, planning.Today);
            var jobs = (await db.Jobs.Where(j => j.ItemId == id && j.BomVersionId != null).OrderByDescending(j => j.Id).Select(j => new { j.BomVersionId, j.Number, j.Status, j.Quantity, j.PlannedStart }).ToListAsync()).ToLookup(j => j.BomVersionId);
            return versions.Select((v, i) =>
            {
                var before = (i == 0 ? [] : versions[i - 1].Lines).ToDictionary(l => l.ComponentId);
                var now = v.Lines.ToDictionary(l => l.ComponentId);
                return new
                {
                    v.Id, v.Number, v.ValidFrom, LastDay = i + 1 < versions.Count ? versions[i + 1].ValidFrom.AddDays(-1) : (DateOnly?)null, v.Note, v.CreatedBy, v.CreatedAt,
                    Current = v.Id == today?.Id, CanChange = v.ValidFrom >= planning.Today && !jobs[v.Id].Any(), Jobs = jobs[v.Id],
                    Changes = i == 0 ? [] : before.Keys.Union(now.Keys).Select(c => (Id: c, Old: before.GetValueOrDefault(c), New: now.GetValueOrDefault(c)))
                        .Where(c => (c.Old?.Quantity, c.Old?.ScrapPct) != (c.New?.Quantity, c.New?.ScrapPct))
                        .Select(c => new { ComponentId = c.Id, OldQuantity = c.Old?.Quantity, NewQuantity = c.New?.Quantity, OldScrap = c.Old?.ScrapPct, NewScrap = c.New?.ScrapPct }).ToArray(),
                };
            }).Reverse();
        });

        app.MapPost("/items/{id:int}/bom-versions", async (int id, NewBomVersion r, ErpDb db, PlanningService planning, BomService boms, ClaimsPrincipal user) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await boms.Lock();
            if ((await db.Items.FindAsync(id))?.Type != ItemType.Make) throw new RuleException("bom_parent");
            if (r.ValidFrom < planning.Today) throw new RuleException("bom_version_past");
            var version = await boms.Start(id, r.ValidFrom, r.Note, user.DisplayName(), r.CopyFrom);
            foreach (var l in version.Lines) await boms.CheckLoop(id, l.ComponentId);
            await tx.CommitAsync();
            return new { version.Id, version.Number };
        }).Requires(Permission.EditProducts);

        app.MapPut("/bom-versions/{id:int}", async (int id, BomVersionChange r, ErpDb db, PlanningService planning, BomService boms) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await boms.Lock();
            var version = await db.BomVersions.FindAsync(id) ?? throw new NotFoundException();
            if (r.ValidFrom != version.ValidFrom)
            {
                if (!await boms.CanChange(version)) throw new RuleException("bom_version_old");
                if (r.ValidFrom < planning.Today) throw new RuleException("bom_version_past");
            }
            (version.ValidFrom, version.Note) = (r.ValidFrom, r.Note.Trim());
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.EditProducts);

        // Only a version that nothing was made to yet.
        app.MapDelete("/bom-versions/{id:int}", async (int id, ErpDb db, BomService boms) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await boms.Lock();
            var version = await db.BomVersions.FindAsync(id) ?? throw new NotFoundException();
            if (!await boms.CanChange(version)) throw new RuleException("bom_version_old");
            db.Remove(version);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }).Requires(Permission.EditProducts);

        // Without a version, today's list is changed. If it was already in use, that starts a new version from today.
        app.MapPost("/bom-lines", async (NewBomLine r, ErpDb db, PlanningService planning, BomService boms, ClaimsPrincipal user) =>
        {
            CheckLine(r.Quantity, r.ScrapPct);
            await using var tx = await db.Database.BeginTransactionAsync();
            await boms.Lock();
            if ((await db.Items.FindAsync(r.ParentId))?.Type != ItemType.Make || !await db.Items.AnyAsync(i => i.Id == r.ComponentId)) throw new RuleException("bom_parent");
            await boms.CheckLoop(r.ParentId, r.ComponentId);
            var version = r.VersionId is null ? await boms.Current(r.ParentId, user.DisplayName())
                : await boms.Changeable(await db.BomVersions.Include(v => v.Lines).SingleOrDefaultAsync(v => v.Id == r.VersionId && v.ItemId == r.ParentId) ?? throw new NotFoundException(), user.DisplayName());
            if (version.Lines.Any(l => l.ComponentId == r.ComponentId)) throw new RuleException("bom_duplicate");
            version.Lines.Add(new BomLineRow { ComponentId = r.ComponentId, Quantity = r.Quantity, ScrapPct = r.ScrapPct });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { VersionId = version.Id, version.Number };
        }).Requires(Permission.EditProducts);

        async Task<object> ChangeLine(int id, BomLineChange? r, ErpDb db, BomService boms, ClaimsPrincipal user)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await boms.Lock();
            var old = await db.BomLines.Include(l => l.Version!.Lines).SingleOrDefaultAsync(l => l.Id == id) ?? throw new NotFoundException();
            var version = await boms.Changeable(old.Version!, user.DisplayName());
            var line = version.Lines.Single(l => l.ComponentId == old.ComponentId);
            if (r is null) db.Remove(line);
            else (line.Quantity, line.ScrapPct) = (r.Quantity, r.ScrapPct);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return new { VersionId = version.Id, version.Number };
        }
        app.MapPut("/bom-lines/{id:int}", (int id, BomLineChange r, ErpDb db, BomService boms, ClaimsPrincipal user) =>
        {
            CheckLine(r.Quantity, r.ScrapPct);
            return ChangeLine(id, r, db, boms, user);
        }).Requires(Permission.EditProducts);
        app.MapDelete("/bom-lines/{id:int}", (int id, ErpDb db, BomService boms, ClaimsPrincipal user) => ChangeLine(id, null, db, boms, user)).Requires(Permission.EditProducts);

        app.MapPost("/items/{id:int}/suppliers", async (int id, NewSupplierPart r, ErpDb db, PlanningService planning) =>
        {
            var item = await db.Items.FindAsync(id) ?? throw new NotFoundException();
            if (item.Type != ItemType.Buy) throw new RuleException("item_not_bought");
            if (string.IsNullOrWhiteSpace(r.SupplierItemCode) || r.LeadTimeDays < 0 || r.MinOrderQty < 0 || r.LotSize < 0 || r.DutyPct < 0) throw new RuleException("supplier_part_invalid");
            if (!await db.Set<SupplierRoute>().AnyAsync(x => x.Id == r.RouteId && x.SupplierId == r.SupplierId)) throw new RuleException("route_invalid");
            if (await db.SupplierParts.AnyAsync(p => p.ItemId == id && p.SupplierId == r.SupplierId)) throw new RuleException("supplier_duplicate");
            await CheckPrice(db, 0, r.Price, r.Currency);
            if (r.LastDay < planning.Today) throw new RuleException("price_dates");
            db.Add(new SupplierPart
            {
                ItemId = id, SupplierId = r.SupplierId, SupplierItemCode = r.SupplierItemCode.Trim(), PreferredRouteId = r.RouteId, LeadTimeDays = r.LeadTimeDays,
                MinOrderQty = r.MinOrderQty, LotSize = r.LotSize, DutyPct = r.DutyPct, ImportVatPct = 20, Preferred = !await db.SupplierParts.AnyAsync(p => p.ItemId == id),
                Prices = [new SupplierPrice { Price = r.Price, Currency = r.Currency, ValidFrom = planning.Today, ValidTo = r.LastDay?.AddDays(1) }],
            });
            await db.SaveChangesAsync();
        }).Requires(Permission.EditProducts);

        app.MapPost("/supplier-parts/{id:int}/prices", async (int id, NewPrice r, ErpDb db) =>
        {
            await CheckPrice(db, r.MinQuantity, r.Price, r.Currency);
            if (r.LastDay < r.ValidFrom) throw new RuleException("price_dates");
            var prices = await db.Set<SupplierPrice>().Where(p => p.SupplierPartId == id && p.MinQuantity == r.MinQuantity).ToListAsync();
            RecordEndpoints.Replace(prices, r.ValidFrom, p => p.ValidFrom, p => p.ValidTo, (p, to) => p.ValidTo = to);
            db.Add(new SupplierPrice { SupplierPartId = id, MinQuantity = r.MinQuantity, Price = r.Price, Currency = r.Currency, ValidFrom = r.ValidFrom, ValidTo = r.LastDay?.AddDays(1) });
            await db.SaveChangesAsync();
        }).Requires(Permission.EditProducts);

        app.MapPut("/prices/{id:int}", async (int id, PriceEnd r, ErpDb db) =>
        {
            var price = await db.Set<SupplierPrice>().FindAsync(id) ?? throw new NotFoundException();
            var next = await db.Set<SupplierPrice>().Where(p => p.SupplierPartId == price.SupplierPartId && p.MinQuantity == price.MinQuantity && p.Id != id && p.ValidFrom >= price.ValidFrom && p.Id > id)
                .MinAsync(p => (DateOnly?)p.ValidFrom);
            if (r.LastDay < price.ValidFrom) throw new RuleException("price_dates");
            if (next is not null && (r.LastDay is null || r.LastDay >= next)) throw new RuleException("price_later_exists");
            price.ValidTo = r.LastDay?.AddDays(1);
            await db.SaveChangesAsync();
        }).Requires(Permission.EditProducts);

        // Prices that have run out, or will within 30 days, with nothing after them.
        app.MapGet("/prices/expiring", async (ErpDb db, PlanningService planning) =>
        {
            var today = planning.Today;
            var limit = today.AddDays(30);
            var parts = await db.SupplierParts.AsNoTracking().Include(p => p.Supplier).Include(p => p.Prices).Where(p => p.Supplier!.Active && p.Item!.Active).ToListAsync();
            return parts.SelectMany(p => p.Prices.GroupBy(x => x.MinQuantity).Select(g => (Part: p, MinQuantity: g.Key, End: g.Any(x => x.ValidTo is null) ? null : g.Max(x => x.ValidTo))))
                .Where(x => x.End is { } end && end <= limit).OrderBy(x => x.End)
                .Select(x => new { x.Part.Id, x.Part.ItemId, Supplier = x.Part.Supplier!.Name, x.MinQuantity, LastDay = x.End!.Value.AddDays(-1), Expired = x.End <= today, x.Part.Preferred });
        }).Requires(Permission.ViewPurchasePrices);

        app.MapPut("/supplier-parts/{id:int}", async (int id, SupplierPartChange r, ErpDb db) =>
        {
            var part = await db.SupplierParts.FindAsync(id) ?? throw new NotFoundException();
            if (string.IsNullOrWhiteSpace(r.SupplierItemCode) || r.LeadTimeDays is < 0 or > 1000 || r.MinOrderQty < 0 || r.LotSize < 0 || r.DutyPct < 0 || r.ImportVatPct < 0) throw new RuleException("supplier_part_invalid");
            (part.SupplierItemCode, part.LeadTimeDays, part.MinOrderQty, part.LotSize, part.DutyPct, part.ImportVatPct) = (r.SupplierItemCode.Trim(), r.LeadTimeDays, r.MinOrderQty, r.LotSize, r.DutyPct, r.ImportVatPct);
            await db.SaveChangesAsync();
        }).Requires(Permission.EditProducts);

        app.MapPost("/supplier-parts/{id:int}/prefer", async (int id, PreferredChoice r, ErpDb db) =>
        {
            var part = await db.SupplierParts.FindAsync(id) ?? throw new NotFoundException();
            if (!await db.Set<SupplierRoute>().AnyAsync(x => x.Id == r.RouteId && x.SupplierId == part.SupplierId)) throw new RuleException("route_invalid");
            await using var tx = await db.Database.BeginTransactionAsync();
            foreach (var other in await db.SupplierParts.Where(p => p.ItemId == part.ItemId && p.Id != id && p.Preferred).ToListAsync()) other.Preferred = false;
            await db.SaveChangesAsync(); // before the next one is set, because only one may be in the plan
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
            var parts = await db.SupplierParts.AsNoTracking().Where(p => p.ItemId == id && p.Supplier!.Active).Include(p => p.Supplier!.Routes).Include(p => p.Prices).ToListAsync();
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

    internal static async Task CheckInUse(ItemRow item, NewItem r, ErpDb db)
    {
        // Stock, prices and BOMs are written in this unit, so changing it would change what they mean.
        if (item.StockUnit != r.StockUnit.Trim() && (await db.StockMovements.AnyAsync(m => m.ItemId == item.Id) || await db.BomLines.AnyAsync(b => b.ComponentId == item.Id))) throw new RuleException("unit_in_use");
        if (item.Type != r.Type && (await db.BomVersions.AnyAsync(b => b.ItemId == item.Id) || await db.SupplierParts.AnyAsync(p => p.ItemId == item.Id) || await db.Jobs.AnyAsync(j => j.ItemId == item.Id))) throw new RuleException("type_in_use");
    }

    internal static async Task FillItem(ItemRow i, NewItem r, ErpDb db)
    {
        var code = r.Code.Trim().ToUpperInvariant();
        var unit = r.StockUnit.Trim();
        var customs = r.CustomsCode.Replace(".", "").Replace(" ", "");
        if (code == "" || string.IsNullOrWhiteSpace(r.Name) || r.WeightKg < 0 || r.SafetyStock < 0 || r.PurchaseToStock <= 0 || r.InboundDays is < 0 or > 365 || r.JobLotSize < 0 || r.VatPct is < 0 or > 100) throw new RuleException("item_invalid");
        if (!Ubl.Units.ContainsKey(unit)) throw new RuleException("unit_unknown", unit);
        if (customs != "" && (customs.Length != 12 || !customs.All(char.IsAsciiDigit))) throw new RuleException("customs_code", code);
        if (r.Type == ItemType.Make && r.DepartmentId is null) throw new RuleException("department_required");
        if (r.Type == ItemType.Make && (await db.Departments.FindAsync(r.DepartmentId) ?? throw new NotFoundException()).Type != DepartmentType.Production) throw new RuleException("department_production");
        if (await db.Items.AnyAsync(x => x.Id != i.Id && x.Code == code)) throw new RuleException("code_taken");
        (i.Code, i.Name, i.NameEn, i.Type) = (code, r.Name.Trim(), string.IsNullOrWhiteSpace(r.NameEn) ? r.Name.Trim() : r.NameEn.Trim(), r.Type);
        (i.DepartmentId, i.StockUnit, i.WholeUnits, i.WeightKg, i.SafetyStock) = (r.Type == ItemType.Make ? r.DepartmentId : null, unit, r.WholeUnits, r.WeightKg, r.SafetyStock);
        (i.Tracking, i.Inspect, i.Barcode) = (r.Tracking, r.Inspect, r.Barcode.Trim());
        if (i.Tracking == Tracking.Serial && !i.WholeUnits) throw new RuleException("serial_whole");
        (i.PurchaseUnit, i.PurchaseToStock) = string.IsNullOrWhiteSpace(r.PurchaseUnit) ? (unit, 1) : (r.PurchaseUnit.Trim(), r.PurchaseToStock);
        if (r.HomePlaceId is not null && !await db.Places.AnyAsync(p => p.Id == r.HomePlaceId)) throw new RuleException("place_invalid");
        i.HomePlaceId = r.HomePlaceId;
        (i.InboundDays, i.JobLotSize, i.VatPct, i.CustomsCode, i.Active) = (r.InboundDays, r.JobLotSize, r.VatPct, customs, r.Active);
    }

    private static async Task FillStep(RoutingStepRow s, RoutingStepInput r, ErpDb db)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.Sequence <= 0 || r.SetupHours < 0 || r.RunHoursPerUnit < 0 || r.SubcontractPriceTry < 0 || r.SubcontractDays is < 0 or > 365) throw new RuleException("step_invalid");
        if (await db.RoutingSteps.AnyAsync(x => x.ItemId == s.ItemId && x.Id != s.Id && x.Sequence == r.Sequence)) throw new RuleException("step_number");
        await using var tx = await db.Database.BeginTransactionAsync();
        (s.Sequence, s.Name, s.NameEn, s.WorkCenterId) = (r.Sequence, r.Name.Trim(), string.IsNullOrWhiteSpace(r.NameEn) ? r.Name.Trim() : r.NameEn.Trim(), r.WorkCenterId);
        (s.SetupHours, s.RunHoursPerUnit, s.SubcontractPriceTry, s.SubcontractDays) = r.WorkCenterId is null ? (0m, 0m, r.SubcontractPriceTry, r.SubcontractDays) : (r.SetupHours, r.RunHoursPerUnit, 0m, 0);
        if (r.SupplierId is not null && !await db.Suppliers.AnyAsync(x => x.Id == r.SupplierId)) throw new RuleException("step_invalid");
        s.SupplierId = r.WorkCenterId is null ? r.SupplierId : null;
        if (s.Id == 0) db.Add(s);
        await db.SaveChangesAsync();
        await RecordEndpoints.CheckLines(db);
        await tx.CommitAsync();
    }

    internal static void CheckLine(decimal quantity, decimal scrap)
    {
        if (quantity <= 0 || scrap is < 0 or > 100) throw new RuleException("bom_line_invalid");
    }

    internal static async Task CheckPrice(ErpDb db, decimal minQuantity, decimal price, string currency)
    {
        if (minQuantity < 0 || price <= 0) throw new RuleException("price_invalid");
        if (currency != "TRY" && !await db.ExchangeRates.AnyAsync(r => r.Currency == currency)) throw new RuleException("currency_unknown");
    }

    internal static async Task<byte[]> ReadFile(HttpRequest request, int most, string tooBig)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        for (int n; (n = await request.Body.ReadAsync(chunk)) > 0;)
        {
            buffer.Write(chunk, 0, n);
            if (buffer.Length > most) throw new RuleException(tooBig);
        }
        return buffer.ToArray();
    }

    /// <summary>Decided from the content, not from what the browser claims.</summary>
    private static string? PictureType(byte[] b) =>
        b.AsSpan().StartsWith((byte[])[0x89, 0x50, 0x4E, 0x47]) ? "image/png"
        : b.AsSpan().StartsWith((byte[])[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : b.Length > 12 && b.AsSpan().StartsWith("RIFF"u8) && b.AsSpan(8).StartsWith("WEBP"u8) ? "image/webp" : null;
}
