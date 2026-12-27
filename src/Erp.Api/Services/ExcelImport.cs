using Erp.Api.Data;
using Erp.Api.Endpoints;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

public class SheetResult { public required string Sheet { get; init; } public int Added { get; set; } public int Changed { get; set; } public int Same { get; set; } }

/// <param name="Problems">The first ones only; ProblemCount has them all.</param>
public record ImportReport(List<SheetResult> Sheets, List<ImportProblem> Problems, int ProblemCount, List<string> Ignored, bool Saved);

/// <summary>
/// Loads a factory's own records from Excel. All or nothing: with one problem in the file, nothing is saved.
/// A preview does the same work and then takes it back, so what it shows is what happens.
/// Known codes are changed, new ones added, and nothing is deleted.
/// </summary>
public class ExcelImport(ErpDb db, PlanningService planning, StockService stock, BomService boms)
{
    private const int MostShown = 200;
    private enum Outcome { Added, Changed, Same }

    private ExcelReader _file = null!;
    private Dictionary<string, Department> _departments = null!;
    private Dictionary<string, Supplier> _suppliers = null!;
    private Dictionary<string, ItemRow> _items = null!;

    public async Task<ImportReport> Run(byte[] content, bool save, string by)
    {
        _file = new ExcelReader(content);
        var results = new List<SheetResult>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await boms.Lock();
        await db.LockStock();
        db.LogChanges = save;
        _departments = await db.Departments.ToDictionaryAsync(d => d.Code);
        _suppliers = await db.Suppliers.Include(s => s.Routes.OrderBy(r => r.Id)).ToDictionaryAsync(s => s.Code);
        _items = await db.Items.ToDictionaryAsync(i => i.Code);

        await Sheet("departments", Department);
        await Sheet("suppliers", Supplier);
        await Sheet("items", Item);
        if (Rows("bom").Count > 0) await Sheet("bom", await BomRows(by));
        if (Rows("purchasePrices").Count > 0) await PurchasePrices(results);
        if (Rows("salesPrices").Count > 0) await Sheet("salesPrices", await SalesPriceRows());
        if (Rows("stock").Count > 0) await Sheet("stock", await StockRows(by));

        var saved = save && _file.Problems.Count == 0;
        if (saved) await tx.CommitAsync();
        else await tx.RollbackAsync();
        var order = ExcelSheets.All.Select(s => s.Key).ToList();
        return new(results, _file.Problems.OrderBy(p => order.IndexOf(p.Sheet ?? "")).ThenBy(p => p.Row).Take(MostShown).ToList(), _file.Problems.Count, _file.Ignored, saved);

        async Task Sheet(string key, Func<ExcelRow, Task<Outcome>> load) => await Load(results, key, load);
    }

    private List<ExcelRow> Rows(string sheet) => _file.Rows.GetValueOrDefault(sheet) ?? [];

    private async Task Load(List<SheetResult> results, string sheet, Func<ExcelRow, Task<Outcome>> load)
    {
        if (!_file.Rows.TryGetValue(sheet, out var rows)) return;
        var result = new SheetResult { Sheet = sheet };
        results.Add(result);
        foreach (var row in rows)
        {
            try
            {
                switch (await load(row))
                {
                    case Outcome.Added: result.Added++; break;
                    case Outcome.Changed: result.Changed++; break;
                    default: result.Same++; break;
                }
            }
            catch (UnreadException) { } // already reported where it is written
            catch (CellException e) { Problem(row, e.Column, e.Message, e.About); }
            catch (RuleException e) { Problem(row, null, e.Message, e.About); }
        }
        await db.SaveChangesAsync();

        void Problem(ExcelRow row, string? column, string code, string? about)
        {
            _file.Problems.Add(new(sheet, row.Number, column, code, about));
            _file.Unread[sheet].Add(row.Code(ExcelSheets.All.Single(s => s.Key == sheet).Columns[0].Key));
        }
    }

    private sealed class UnreadException : Exception;

    private T Find<T>(Dictionary<string, T> known, string sheet, ExcelRow row, string column)
    {
        var code = row.Code(column);
        if (known.TryGetValue(code, out var found)) return found;
        if (_file.Unread.TryGetValue(sheet, out var unread) && unread.Contains(code)) throw new UnreadException();
        throw new CellException(column, "import_unknown", code);
    }

    private readonly HashSet<string> _seen = [];
    private void Once(string sheet, string column, params object[] key)
    {
        if (!_seen.Add($"{sheet}\n{string.Join('\n', key)}")) throw new CellException(column, "import_twice", string.Join(" · ", key.OfType<string>().Where(k => k != "")));
    }

    /// <summary>A record can stand in two rows, and in the second one it may still be new.</summary>
    private Outcome Changed(params object[] records)
    {
        var states = records.Select(r => db.Entry(r).State).ToList();
        return states.Contains(EntityState.Added) ? Outcome.Added : states.Contains(EntityState.Modified) ? Outcome.Changed : Outcome.Same;
    }

    private async Task<Outcome> Department(ExcelRow row)
    {
        var code = row.Code("code");
        Once("departments", "code", code);
        var old = _departments.GetValueOrDefault(code);
        if (old is null) row.NeedsRequired();
        var d = old ?? new Department { Code = "", Name = "", NameEn = "" };
        await RecordEndpoints.FillDepartment(d, new(code, row.Text("name", d.Name), row.Text("nameEn", d.NameEn), row.Choice("type", d.Type)), db);
        if (old is not null) return Changed(d);
        db.Add(_departments[code] = d);
        return Outcome.Added;
    }

    private readonly HashSet<SupplierRoute> _routesDone = [];

    private async Task<Outcome> Supplier(ExcelRow row)
    {
        var code = row.Code("code");
        Once("suppliers", "code", code, row.Text("mode"), row.Text("terms"));
        var old = _suppliers.GetValueOrDefault(code);
        if (old is null) row.NeedsRequired();
        var s = old ?? new Supplier { Code = "", Name = "", City = "", Country = "" };
        await RecordEndpoints.FillSupplier(s, new(code, row.Text("name", s.Name), row.Text("city", s.City), row.Text("country", s.Country), row.Text("email", s.Email), s.Active, row.Whole("paymentDays", s.PaymentDays)), db);

        string[] routeColumns = ["terms", "transitDays", "customsDays", "currency", "originCharges", "freightPerKg", "forwardingFee", "insurancePct", "customsFeeTry"];
        SupplierRoute? route = null;
        var newRoute = false;
        if (row.Has("mode"))
        {
            var mode = row.Choice("mode", TransportMode.Road);
            var same = s.Routes.Where(r => r.Mode == mode && !_routesDone.Contains(r)).ToList();
            route = same.FirstOrDefault(r => row.Has("terms") && r.Terms == row.Choice("terms", r.Terms)) ?? same.FirstOrDefault();
            newRoute = route is null;
            if (newRoute && !row.Has("transitDays")) throw new CellException("transitDays", "import_required");
            if (newRoute && !row.Has("terms") && ExcelSheets.Plain(s.Country) is not ("turkiye" or "turkey" or "tr")) throw new CellException("terms", "import_required");
            route ??= new SupplierRoute { Terms = Incoterm.DAP };
            await RecordEndpoints.FillRoute(route, new(mode, row.Choice("terms", route.Terms), row.Whole("transitDays", route.TransitDays), row.Whole("customsDays", route.CustomsDays), RecordEndpoints.Code(row.Text("currency", route.Currency)),
                row.Amount("originCharges", route.OriginCharges), row.Amount("freightPerKg", route.FreightPerKg), row.Amount("forwardingFee", route.ForwardingFee), row.Amount("insurancePct", route.InsurancePct), row.Amount("customsFeeTry", route.CustomsFeeTry)), db);
            _routesDone.Add(route);
            if (newRoute) s.Routes.Add(route);
        }
        else if (routeColumns.Any(row.Has)) throw new CellException("mode", "import_required");
        if (old is null)
        {
            db.Add(_suppliers[code] = s);
            return Outcome.Added;
        }
        return newRoute && Changed(s) == Outcome.Same ? Outcome.Changed : route is null || newRoute ? Changed(s) : Changed(s, route);
    }

    private async Task<Outcome> Item(ExcelRow row)
    {
        var code = row.Code("code");
        Once("items", "code", code);
        var old = _items.GetValueOrDefault(code);
        if (old is null) row.NeedsRequired();
        var i = old ?? new ItemRow { Code = "", Name = "", NameEn = "" };
        var type = row.Choice("type", i.Type);
        var department = row.Has("department") ? Find(_departments, "departments", row, "department").Id : i.DepartmentId;
        if (type == ItemType.Make && department is null) throw new CellException("department", "import_required");
        var unit = row.Text("unit", i.StockUnit);
        var whole = row.Yes("whole", old is null || row.Has("unit") && unit != i.StockUnit ? unit is "adet" or "set" or "çift" : i.WholeUnits);
        // A part that was bought in its stock unit still is when that unit changes.
        var purchaseUnit = row.Text("purchaseUnit", i.PurchaseUnit == i.StockUnit ? unit : i.PurchaseUnit);
        if (old is null && purchaseUnit != unit && !row.Has("purchaseToStock")) throw new CellException("purchaseToStock", "import_required");
        var input = new NewItem(code, row.Text("name", i.Name), row.Text("nameEn", i.NameEn), type, department, unit, whole, row.Amount("weight", i.WeightKg), row.Amount("safety", i.SafetyStock), purchaseUnit, row.Amount("purchaseToStock", i.PurchaseToStock),
            row.Whole("inboundDays", i.InboundDays), row.Amount("jobLot", i.JobLotSize), row.Amount("vat", i.VatPct), row.Text("customsCode", i.CustomsCode), i.Active, row.Choice("tracking", i.Tracking), row.Yes("inspect", i.Inspect), row.Text("barcode", i.Barcode), i.HomePlaceId); // shelves are not in the file, so the present one stays
        if (old is not null) await ProductEndpoints.CheckInUse(i, input, db);
        await ProductEndpoints.FillItem(i, input, db);
        if (old is not null) return Changed(i);
        db.Add(_items[code] = i);
        return Outcome.Added;
    }

    private async Task<Func<ExcelRow, Task<Outcome>>> BomRows(string by)
    {
        var today = planning.Today;
        var versions = (await db.BomVersions.Include(v => v.Lines).ToListAsync()).GroupBy(v => v.ItemId).ToDictionary(g => g.Key, g => g.ToList());
        var current = versions.ToDictionary(p => p.Key, p => BomService.On(p.Value, today));
        // Versions that start later count too, because they will be used some day.
        var children = BomService.Lines(versions.Values.SelectMany(v => v)).Where(l => l.ValidTo is null || l.ValidTo > today).GroupBy(l => l.ParentId).ToDictionary(g => g.Key, g => g.Select(l => l.ComponentId).ToHashSet());
        var changed = new HashSet<int>();
        return async row =>
        {
            var (parent, part) = (Find(_items, "items", row, "parent"), Find(_items, "items", row, "component"));
            Once("bom", "component", parent.Code, part.Code);
            if (parent.Type != ItemType.Make) throw new CellException("parent", "bom_parent", parent.Code);
            var old = current.GetValueOrDefault(parent.Id)?.Lines.SingleOrDefault(l => l.ComponentId == part.Id);
            if (old is null) row.NeedsRequired();
            var (quantity, scrap) = (row.Amount("quantity", old?.Quantity ?? 0), row.Amount("scrap", old?.ScrapPct ?? 0));
            ProductEndpoints.CheckLine(quantity, scrap);
            if (old is not null && old.Quantity == quantity && old.ScrapPct == scrap) return Outcome.Same;
            if (old is null && Contains(part.Id, parent.Id)) throw new CellException("component", "bom_loop", part.Code);
            if (!children.TryGetValue(parent.Id, out var below)) children[parent.Id] = below = [];
            below.Add(part.Id);
            // All rows of a product go into one version. One that was in use stays as it was, and its copy gets the changes.
            if (changed.Add(parent.Id)) current[parent.Id] = await boms.Current(parent.Id, by);
            var version = current[parent.Id]!;
            if (version.Lines.SingleOrDefault(l => l.ComponentId == part.Id) is { } line) (line.Quantity, line.ScrapPct) = (quantity, scrap);
            else version.Lines.Add(new BomLineRow { ComponentId = part.Id, Quantity = quantity, ScrapPct = scrap });
            return old is null ? Outcome.Added : Outcome.Changed;
        };

        bool Contains(int item, int wanted)
        {
            var (seen, todo) = (new HashSet<int>(), new Stack<int>([item]));
            while (todo.TryPop(out var id))
            {
                if (id == wanted) return true;
                if (seen.Add(id) && children.TryGetValue(id, out var below)) foreach (var x in below) todo.Push(x);
            }
            return false;
        }
    }

    private async Task PurchasePrices(List<SheetResult> results)
    {
        var today = planning.Today;
        var parts = await db.SupplierParts.Include(p => p.Prices).ToDictionaryAsync(p => (p.ItemId, p.SupplierId));
        var inPlan = parts.Values.Where(p => p.Preferred).ToDictionary(p => p.ItemId);
        var (first, chosen) = (new Dictionary<int, SupplierPart>(), new Dictionary<int, SupplierPart>());
        await Load(results, "purchasePrices", async row =>
        {
            var (item, supplier) = (Find(_items, "items", row, "item"), Find(_suppliers, "suppliers", row, "supplier"));
            var from = row.Amount("from");
            Once("purchasePrices", "from", item.Code, supplier.Code, from.ToString("0.####"));
            if (item.Type != ItemType.Buy) throw new CellException("item", "item_not_bought", item.Code);
            var old = parts.GetValueOrDefault((item.Id, supplier.Id));
            if (old is null) row.NeedsRequired();
            else if (!row.Has("price")) throw new CellException("price", "import_required");
            var part = old ?? new SupplierPart { ItemId = item.Id, SupplierId = supplier.Id, SupplierItemCode = item.Code, ImportVatPct = 20 };
            var route = row.Has("mode") ? supplier.Routes.FirstOrDefault(r => r.Id == part.PreferredRouteId && r.Mode == row.Choice("mode", r.Mode)) ?? supplier.Routes.FirstOrDefault(r => r.Mode == row.Choice("mode", r.Mode))
                : supplier.Routes.FirstOrDefault(r => old is null || r.Id == part.PreferredRouteId);
            if (route is null) throw new CellException("mode", "import_no_route", supplier.Code);
            (part.SupplierItemCode, part.LeadTimeDays, part.MinOrderQty, part.LotSize, part.DutyPct, part.PreferredRouteId) =
                (row.Text("supplierItemCode", part.SupplierItemCode), row.Whole("leadDays", part.LeadTimeDays), row.Amount("minOrder", part.MinOrderQty), row.Amount("lot", part.LotSize), row.Amount("duty", part.DutyPct), route.Id);
            if (part.LeadTimeDays is < 0 or > 1000 || part.MinOrderQty < 0 || part.LotSize < 0 || part.DutyPct < 0) throw new RuleException("supplier_part_invalid");

            var (price, currency, start, lastDay) = (row.Amount("price"), Currency(row), row.Date("validFrom") ?? today, row.Date("lastDay"));
            await ProductEndpoints.CheckPrice(db, from, price, currency);
            if (lastDay < start) throw new CellException("lastDay", "price_dates");
            var tier = part.Prices.Where(p => p.MinQuantity == from).ToList();
            var newPrice = !tier.Any(p => p.ValidFrom <= start && (p.ValidTo is null || p.ValidTo > start) && p.Price == price && p.Currency == currency && (lastDay is null || p.ValidTo == lastDay.Value.AddDays(1)));
            if (newPrice)
            {
                RecordEndpoints.Replace(tier, start, p => p.ValidFrom, p => p.ValidTo, (p, to) => p.ValidTo = to);
                part.Prices.Add(new SupplierPrice { MinQuantity = from, Price = price, Currency = currency, ValidFrom = start, ValidTo = lastDay?.AddDays(1) });
            }
            var toPlan = false;
            if (row.Yes("inPlan"))
            {
                if (chosen.TryGetValue(item.Id, out var other) && other != part) throw new CellException("inPlan", "import_two_in_plan", item.Code);
                chosen[item.Id] = part;
                toPlan = !part.Preferred;
            }
            first.TryAdd(item.Id, part);
            if (old is null)
            {
                db.Add(parts[(item.Id, supplier.Id)] = part);
                return Outcome.Added;
            }
            return newPrice && tier.Count == 0 ? Outcome.Added : newPrice || toPlan ? Outcome.Changed : Changed(part);
        });
        // Only one supplier may be in the plan at any moment, so take the old one out before the new one goes in.
        var moves = first.Select(f => (Old: inPlan.GetValueOrDefault(f.Key), New: chosen.GetValueOrDefault(f.Key) ?? inPlan.GetValueOrDefault(f.Key) ?? f.Value)).Where(m => m.Old != m.New).ToList();
        foreach (var m in moves.Where(m => m.Old is not null)) m.Old!.Preferred = false;
        await db.SaveChangesAsync();
        foreach (var m in moves) m.New.Preferred = true;
        await db.SaveChangesAsync();
    }

    private static string Currency(ExcelRow row) => RecordEndpoints.Code(row.Text("currency", "TRY")) is "TL" or "₺" ? "TRY" : RecordEndpoints.Code(row.Text("currency", "TRY"));

    private async Task<Func<ExcelRow, Task<Outcome>>> SalesPriceRows()
    {
        var prices = (await db.SalesPrices.Where(p => p.CustomerId == null).ToListAsync()).ToLookup(p => (p.ItemId, p.MinQuantity, p.Currency));
        return async row =>
        {
            row.NeedsRequired();
            var item = Find(_items, "items", row, "item");
            var (from, price, currency, start, lastDay) = (row.Amount("from"), row.Amount("price"), Currency(row), row.Date("validFrom") ?? planning.Today, row.Date("lastDay"));
            Once("salesPrices", "from", item.Code, currency, from.ToString("0.####"));
            await ProductEndpoints.CheckPrice(db, from, price, currency);
            if (lastDay < start) throw new CellException("lastDay", "price_dates");
            var tier = prices[(item.Id, from, currency)].ToList();
            if (tier.Any(p => p.ValidFrom <= start && (p.ValidTo is null || p.ValidTo > start) && p.Price == price && (lastDay is null || p.ValidTo == lastDay.Value.AddDays(1)))) return Outcome.Same;
            RecordEndpoints.Replace(tier, start, p => p.ValidFrom, p => p.ValidTo, (p, to) => p.ValidTo = to);
            db.Add(new SalesPrice { ItemId = item.Id, MinQuantity = from, Price = price, Currency = currency, ValidFrom = start, ValidTo = lastDay?.AddDays(1) });
            return tier.Count == 0 ? Outcome.Added : Outcome.Changed;
        };
    }

    private async Task<Func<ExcelRow, Task<Outcome>>> StockRows(string by)
    {
        var onHand = await db.StockMovements.GroupBy(m => m.ItemId).Select(g => new { g.Key, Quantity = g.Sum(m => m.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Quantity);
        return async row =>
        {
            row.NeedsRequired();
            var item = Find(_items, "items", row, "item");
            Once("stock", "item", item.Code);
            var counted = row.Amount("counted");
            if (counted < 0) throw new CellException("counted", "import_number", counted.ToString("0.####"));
            if (item.WholeUnits && counted % 1 != 0) throw new CellException("counted", "import_whole", item.Code);
            var known = onHand.TryGetValue(item.Id, out var before);
            if (counted == before) return Outcome.Same;
            await stock.Count(item, counted, "Excel", by, null);
            return known ? Outcome.Changed : Outcome.Added;
        };
    }
}
