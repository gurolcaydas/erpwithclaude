using Erp.Core;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Data;

/// <summary>
/// An invented bicycle factory for trying the software. All names, prices, wages and rates are made up.
/// Dates count from the day it is loaded. Only runs on an empty database, and only when Demo:Password is set.
/// </summary>
public static class DemoData
{
    /// <summary>For starting with a factory's own data: one administrator, the fixed holidays, and nothing else.</summary>
    public static async Task SeedEmpty(ErpDb db, PlanningService planning, IPasswordHasher<AppUser> hasher, string password)
    {
        if (await db.Items.AnyAsync() || await db.Users.AnyAsync()) return;
        var user = new AppUser { Email = "admin@demo.local", Name = "Yönetici", Role = Role.Admin };
        user.PasswordHash = hasher.HashPassword(user, password);
        db.AddRange(user, new Settings { CompanyName = "Şirketim / My company", OvertimePct = 50 });
        db.AddRange(Department.Offices());
        AddHolidays(db, planning.Today);
        await db.SaveChangesAsync();
    }

    private static void AddHolidays(ErpDb db, DateOnly today)
    {
        // Fixed-date holidays only. The two religious holidays move every year and have to be entered.
        for (var year = today.Year; year <= today.Year + 1; year++)
            foreach (var (month, dayOfMonth, name) in new[] { (1, 1, "Yılbaşı"), (4, 23, "Ulusal Egemenlik ve Çocuk Bayramı"), (5, 1, "Emek ve Dayanışma Günü"), (5, 19, "Gençlik ve Spor Bayramı"),
                         (7, 15, "Demokrasi ve Millî Birlik Günü"), (8, 30, "Zafer Bayramı"), (10, 29, "Cumhuriyet Bayramı") })
                db.Add(new Holiday { Date = new DateOnly(year, month, dayOfMonth), Name = name });
    }

    public static async Task Seed(ErpDb db, PlanningService planning, IPasswordHasher<AppUser> hasher, string password)
    {
        if (await db.Items.AnyAsync() || await db.Users.AnyAsync()) return;
        db.LogChanges = false;
        await using var tx = await db.Database.BeginTransactionAsync();
        var today = planning.Today;
        var start = today.AddYears(-1);
        const string by = "Demo";

        foreach (var (role, name) in new[] { (Role.Admin, "Demo Yönetici"), (Role.Planning, "Demo Planlama"), (Role.Production, "Demo Üretim"), (Role.SupplyChain, "Demo Tedarik"),
                     (Role.Sales, "Demo Satış"), (Role.Warehouse, "Demo Depo"), (Role.Finance, "Demo Finans"), (Role.Quality, "Demo Kalite"), (Role.Maintenance, "Demo Bakım") })
        {
            var user = new AppUser { Email = $"{role.ToString().ToLowerInvariant()}@demo.local", Name = name, Role = role, ApprovalLimitTry = role switch { Role.SupplyChain => 250000, Role.Finance => 1000000, _ => 0 } };
            user.PasswordHash = hasher.HashPassword(user, password);
            db.Add(user);
        }
        db.Add(new Settings { CompanyName = "Demo Bisiklet A.Ş. (örnek veri / sample data)", TaxNumber = "1234567890", TaxOffice = "Örnek", Street = "Örnek Sanayi Bölgesi 1. Cadde No:1", District = "Nilüfer", City = "Bursa", PostalCode = "16140", Email = "muhasebe@demo.example", OverheadPct = 25, OvertimePct = 50, ApprovalFromTry = 150000 });
        db.AddRange(new ExchangeRateRow { Currency = "USD", RateToTry = 45, ValidFrom = start }, new ExchangeRateRow { Currency = "EUR", RateToTry = 52, ValidFrom = start });
        AddHolidays(db, today);

        var wheels = new Department { Code = "WHEEL", Name = "Tekerlek Bölümü", NameEn = "Wheel division" };
        var frames = new Department { Code = "FRAME", Name = "Kadro Bölümü", NameEn = "Frame division" };
        var main = new Department { Code = "MAIN", Name = "Ana Üretim", NameEn = "Main production" };
        var paint = new Department { Code = "PAINT", Name = "Boyahane", NameEn = "Paint shop" };
        var packing = new Department { Code = "PACK", Name = "Paketleme", NameEn = "Packaging" };
        db.AddRange(wheels, frames, main, paint, packing);
        var offices = Department.Offices();
        db.AddRange(offices);
        Department Office(string code) => offices.Single(d => d.Code == code);
        var day = new Shift { Name = "Gündüz", NameEn = "Day", Start = new(8, 0), End = new(16, 30), BreakMinutes = 30 };
        var evening = new Shift { Name = "Akşam", NameEn = "Evening", Start = new(16, 30), End = new(0, 30), BreakMinutes = 30, ExtraPayPct = 10 };
        var night = new Shift { Name = "Gece", NameEn = "Night", Start = new(0, 30), End = new(8, 0), BreakMinutes = 30, ExtraPayPct = 20 };
        var shortDay = new Shift { Name = "Kısa gün", NameEn = "Short day", Start = new(8, 0), End = new(14, 30), BreakMinutes = 30 };
        db.AddRange(day, evening, night, shortDay);
        await db.SaveChangesAsync();

        WorkCenterRow Center(string code, string tr, string en, Department d, params (string Code, string Tr, string En, Shift[] Shifts)[] lines) => new()
        {
            Code = code, Name = tr, NameEn = en, DepartmentId = d.Id,
            Lines = lines.Select(l => new ProductionLine { Code = l.Code, Name = l.Tr, NameEn = l.En, Shifts = l.Shifts.Select(s => new LineShift { ShiftId = s.Id }).ToList() }).ToList(),
        };
        var building = Center("WC-WHEEL", "Tekerlek örme", "Wheel building", wheels, ("WHEEL-1", "Tekerlek hattı 1", "Wheel line 1", [day]), ("WHEEL-2", "Tekerlek hattı 2", "Wheel line 2", [shortDay]));
        var welding = Center("WC-WELD", "Kaynak", "Welding", frames, ("WELD-1", "Kaynak hattı 1", "Welding line 1", [day]), ("WELD-2", "Kaynak hattı 2", "Welding line 2", [day]));
        var assembly = Center("WC-ASSY", "Montaj", "Assembly", main, ("ASSY-1", "Montaj hattı 1", "Assembly line 1", [day, evening]), ("ASSY-2", "Montaj hattı 2", "Assembly line 2", [day]));
        var painting = Center("WC-PAINT", "Boyahane", "Paint shop", paint, ("PAINT-1", "Boya kabini 1", "Paint booth 1", [day]));
        var wrapping = Center("WC-PACK", "Paketleme", "Packaging", packing, ("PACK-1", "Paketleme hattı 1", "Packing line 1", [day]));
        db.AddRange(building, welding, assembly, painting, wrapping);
        await db.SaveChangesAsync();
        db.AddRange(new[] { (building, 420m, 60m), (welding, 480m, 180m), (assembly, 400m, 40m), (painting, 430m, 150m), (wrapping, 380m, 20m) }
            .Select(r => new WorkCenterRateRow { WorkCenterId = r.Item1.Id, LabourPerHourTry = r.Item2, MachinePerHourTry = r.Item3, ValidFrom = start }));

        var i = 0;
        foreach (var (name, dep, cost) in new[] { ("Örnek Çalışan 1", wheels, 72000m), ("Örnek Çalışan 2", wheels, 78000m), ("Örnek Çalışan 3", frames, 88000m), ("Örnek Çalışan 4", frames, 84000m),
                     ("Örnek Çalışan 5", main, 70000m), ("Örnek Çalışan 6", main, 74000m), ("Örnek Çalışan 7", main, 76000m),
                     ("Örnek Çalışan 8", paint, 80000m), ("Örnek Çalışan 9", packing, 68000m),
                     ("Örnek Çalışan 10", Office("WARE"), 80000m), ("Örnek Çalışan 11", Office("MGMT"), 95000m) })
        {
            var e = new Employee { Code = $"E-{++i:00}", Name = name, DepartmentId = dep.Id };
            db.Add(e);
            await db.SaveChangesAsync();
            db.Add(new EmployeePay { EmployeeId = e.Id, MonthlyCostTry = cost, WorkedHoursPerMonth = 180, ValidFrom = start });
        }

        // What finance approved for an hour of work, and who carries the support departments.
        var opening = new DateOnly(start.Year, start.Month, 1);
        db.AddRange(new[] { (wheels, 115m), (frames, 170m), (main, 105m), (paint, 150m), (packing, 90m) }.Select(r => new OverheadRateRow { DepartmentId = r.Item1.Id, PerHourTry = r.Item2, ValidFrom = opening, ApprovedBy = by }));
        db.AddRange(new[] { ("WARE", wheels, 25m), ("WARE", frames, 25m), ("WARE", main, 35m), ("WARE", paint, 10m), ("WARE", packing, 5m), ("MAINT", frames, 50m), ("MAINT", paint, 50m) }
            .Select(s => new CostShareRow { FromDepartmentId = Office(s.Item1).Id, ToDepartmentId = s.Item2.Id, Pct = s.Item3, ValidFrom = opening }));
        for (var n = 1; n <= 7; n++)
        {
            var month = new DateOnly(today.Year, today.Month, 1).AddMonths(-n);
            void Spent(ExpenseKind kind, string note, params (Department Department, decimal Amount)[] parts) =>
                db.AddRange(parts.Select(p => new CostEntry { DepartmentId = p.Department.Id, Kind = kind, Date = month.AddMonths(1).AddDays(-1), Amount = p.Amount, Note = note, CreatedBy = by }));
            Spent(ExpenseKind.Rent, "Fabrika kirası", (wheels, 10000), (frames, 12000), (main, 14000), (paint, 8000), (packing, 4000), (Office("WARE"), 8000), (Office("MGMT"), 4000));
            Spent(ExpenseKind.Depreciation, "Makine amortismanı", (wheels, 3000), (frames, 12000), (main, 3000), (paint, 11000), (packing, 1000));
            Spent(ExpenseKind.Maintenance, "Bakım malzemesi", (Office("MAINT"), 2400 + 300 * (n % 3)));
        }

        ItemRow Make(string code, string tr, string en, Department d, decimal kg, decimal safety = 0) =>
            new() { Code = code, Name = tr, NameEn = en, Type = ItemType.Make, DepartmentId = d.Id, WeightKg = kg, SafetyStock = safety };
        ItemRow Buy(string code, string tr, string en, decimal kg, decimal safety = 0) => new() { Code = code, Name = tr, NameEn = en, Type = ItemType.Buy, WeightKg = kg, SafetyStock = safety, InboundDays = 1 };
        var city = Make("BIKE-CITY", "Şehir bisikleti", "City bike", main, 14);
        var cargo = Make("BIKE-CARGO", "Kargo bisikleti", "Cargo bike", main, 24);
        var wheelF = Make("WHEEL-F", "Ön tekerlek", "Front wheel", wheels, 1.6m, 10);
        var wheelR = Make("WHEEL-R", "Arka tekerlek", "Rear wheel", wheels, 2.0m, 10);
        var frameP = Make("FRAME-P", "Boyalı kadro", "Painted frame", frames, 3.4m);
        var frameW = Make("FRAME-W", "Kaynaklı kadro", "Welded frame", frames, 3.3m);
        var rim = Buy("RIM-28", "Jant 28\"", "Rim 28\"", 0.6m);
        var hubF = Buy("HUB-F", "Ön göbek", "Front hub", 0.2m);
        var hubR = Buy("HUB-R", "Arka göbek", "Rear hub", 0.4m);
        var spoke = Buy("SPOKE", "Jant teli", "Spoke", 0.007m, 500);
        var tyre = Buy("TYRE-28", "Dış lastik 28\"", "Tyre 28\"", 0.6m);
        var tube = Buy("TUBE-28", "İç lastik 28\"", "Inner tube 28\"", 0.15m);
        var steel = Buy("STEEL-32", "Çelik boru Ø32", "Steel tube Ø32", 0.8m);
        (steel.StockUnit, steel.WholeUnits, steel.PurchaseUnit, steel.PurchaseToStock) = ("m", false, "kg", 1.25m);
        var shell = Buy("BB-SHELL", "Orta göbek yuvası", "Bottom bracket shell", 0.15m);
        var drive = Buy("DRIVE-7", "7 vites aktarma seti", "7-speed drivetrain set", 2.1m);
        var brake = Buy("BRAKE-SET", "Fren seti", "Brake set", 0.7m);
        var saddle = Buy("SADDLE", "Sele", "Saddle", 0.5m);
        var bar = Buy("HANDLEBAR", "Gidon", "Handlebar", 0.8m);
        var box = Buy("CARGO-BOX", "Kargo kasası", "Cargo box", 7m);
        db.AddRange(city, cargo, wheelF, wheelR, frameP, frameW, rim, hubF, hubR, spoke, tyre, tube, steel, shell, drive, brake, saddle, bar, box);
        await db.SaveChangesAsync();
        foreach (var item in db.Items.Local.ToList())
        {
            var file = Path.Combine(AppContext.BaseDirectory, "Assets", "pictures", item.Code + ".png");
            if (File.Exists(file)) db.Add(new ItemPicture { ItemId = item.Id, Content = await File.ReadAllBytesAsync(file), ContentType = "image/png" });
        }

        void Version(ItemRow parent, int number, DateOnly from, string note, params (ItemRow Item, decimal Quantity, decimal Scrap)[] lines) => db.Add(new BomVersion
        {
            ItemId = parent.Id, Number = number, ValidFrom = from, Note = note, CreatedBy = by, CreatedAt = planning.Now, Lines = lines.Select(l => new BomLineRow { ComponentId = l.Item.Id, Quantity = l.Quantity, ScrapPct = l.Scrap }).ToList(),
        });
        void Bom(ItemRow parent, params (ItemRow Item, decimal Quantity, decimal Scrap)[] lines) => Version(parent, 1, start, "", lines);
        Bom(city, (frameP, 1, 0), (wheelF, 1, 0), (wheelR, 1, 0), (drive, 1, 0), (brake, 1, 0), (saddle, 1, 0), (bar, 1, 0));
        Bom(cargo, (frameP, 1, 0), (wheelF, 2, 0), (wheelR, 1, 0), (drive, 1, 0), (brake, 1, 0), (saddle, 1, 0), (bar, 1, 0), (box, 1, 0));
        Bom(wheelF, (rim, 1, 2), (hubF, 1, 0), (spoke, 36, 2), (tyre, 1, 0), (tube, 1, 0));
        Version(wheelF, 2, today.AddDays(-75), "32 delikli göbeğe geçildi, jant firesi azaldı", (rim, 1, 1), (hubF, 1, 0), (spoke, 32, 2), (tyre, 1, 0), (tube, 1, 0));
        Bom(wheelR, (rim, 1, 1), (hubR, 1, 0), (spoke, 36, 2), (tyre, 1, 0), (tube, 1, 0));
        Bom(frameP, (frameW, 1, 0));
        Bom(frameW, (steel, 4.2m, 5), (shell, 1, 0));

        RoutingStepRow Step(ItemRow item, int no, string tr, string en, WorkCenterRow wc, decimal setup, decimal run) =>
            new() { ItemId = item.Id, Sequence = no, Name = tr, NameEn = en, WorkCenterId = wc.Id, SetupHours = setup, RunHoursPerUnit = run };
        db.AddRange(
            Step(city, 10, "Montaj ve kontrol", "Assembly and check", assembly, 2, 1.4m), Step(city, 20, "Rötuş boya ve etiket", "Paint finish and decals", painting, 1, 0.1m), Step(city, 30, "Paketleme", "Packing", wrapping, 0.5m, 0.15m),
            Step(cargo, 10, "Montaj ve kontrol", "Assembly and check", assembly, 2, 2.1m), Step(cargo, 20, "Rötuş boya ve etiket", "Paint finish and decals", painting, 1, 0.15m), Step(cargo, 30, "Paketleme", "Packing", wrapping, 0.5m, 0.3m),
            Step(wheelF, 10, "Örme ve merkezleme", "Build and true", building, 1, 0.5m), Step(wheelR, 10, "Örme ve merkezleme", "Build and true", building, 1, 0.6m),
            Step(frameW, 10, "Kesim ve kaynak", "Cut and weld", welding, 3, 0.7m),
            new RoutingStepRow { ItemId = frameP.Id, Sequence = 10, Name = "Kumlama (fason)", NameEn = "Sandblasting (subcontractor)", SubcontractPriceTry = 110, SubcontractDays = 2 },
            Step(frameP, 20, "Toz boya", "Powder coating", painting, 1, 0.25m));

        SupplierRoute Road(int days) => new() { Mode = TransportMode.Road, Terms = Incoterm.DAP, TransitDays = days };
        var shanghai = new Supplier { Code = "S-SHA", Name = "Sample Shanghai Parts", City = "Shanghai", Country = "China", Email = "orders@shanghai.example", Routes = [
            new() { Mode = TransportMode.Sea, Terms = Incoterm.FOB, TransitDays = 40, CustomsDays = 5, Currency = "USD", FreightPerKg = 0.6m, ForwardingFee = 350, InsurancePct = 0.5m, CustomsFeeTry = 9000 },
            new() { Mode = TransportMode.Air, Terms = Incoterm.FOB, TransitDays = 5, CustomsDays = 3, Currency = "USD", FreightPerKg = 6.5m, ForwardingFee = 180, InsurancePct = 0.5m, CustomsFeeTry = 9000 }] };
        var germany = new Supplier { Code = "S-GER", Name = "Muster Fahrradteile", City = "Stuttgart", Country = "Germany", Email = "verkauf@fahrradteile.example", Routes = [
            new() { Mode = TransportMode.Road, Terms = Incoterm.EXW, TransitDays = 7, CustomsDays = 2, Currency = "EUR", OriginCharges = 120, FreightPerKg = 1.1m, ForwardingFee = 150, InsurancePct = 0.4m, CustomsFeeTry = 6500 }] };
        var istanbul = new Supplier { Code = "S-IST", Name = "Örnek İstanbul Yan Sanayi", City = "İstanbul", Country = "Türkiye", Email = "siparis@istanbul.example", Routes = [Road(2)] };
        var bursa = new Supplier { Code = "S-BUR", Name = "Örnek Bursa Metal", City = "Bursa", Country = "Türkiye", Email = "satis@bursa.example", Routes = [Road(1)] };
        var blasting = new Supplier { Code = "S-FAS", Name = "Örnek Kumlama ve Kaplama", City = "Bursa", Country = "Türkiye", Email = "fason@kumlama.example", Routes = [Road(1)] };
        db.AddRange(shanghai, germany, istanbul, bursa, blasting);
        await db.SaveChangesAsync();
        db.RoutingSteps.Local.Single(s => s.WorkCenterId is null).SupplierId = blasting.Id;

        // The first warehouse exists in every new database. Parts lie on shelves there, finished bikes in the second one.
        var store = await db.Warehouses.Include(w => w.Places).SingleAsync();
        var shipping = new Warehouse { Code = "SVK", Name = "Sevkiyat deposu", NameEn = "Shipping warehouse", Places = [new(), new() { Code = "S-01" }, new() { Code = "S-02" }] };
        db.Add(shipping);
        foreach (var code in new[] { "A-01", "A-02", "A-03", "B-01", "B-02", "C-01" }) store.Places.Add(new StockPlace { Code = code });
        await db.SaveChangesAsync();
        foreach (var (code, items) in new (string, ItemRow[])[] { ("A-01", [rim, tyre, tube]), ("A-02", [hubF, hubR, spoke]), ("A-03", [drive, brake]), ("B-01", [saddle, bar]), ("B-02", [steel, shell, box]), ("C-01", [wheelF, wheelR, frameP, frameW]) })
            foreach (var item in items) item.HomePlaceId = store.Places.Single(p => p.Code == code).Id;
        (city.HomePlaceId, cargo.HomePlaceId) = (shipping.Places[1].Id, shipping.Places[2].Id);

        SupplierPart Sells(Supplier s, ItemRow item, string code, int lead, decimal min, decimal lot, decimal duty, string currency, bool preferred, params (decimal From, decimal Price)[] prices) => new()
        {
            ItemId = item.Id, SupplierId = s.Id, SupplierItemCode = code, LeadTimeDays = lead, MinOrderQty = min, LotSize = lot, DutyPct = duty, ImportVatPct = 20,
            Preferred = preferred, PreferredRouteId = s.Routes[0].Id,
            Prices = prices.Select(p => new SupplierPrice { MinQuantity = p.From, Price = p.Price, Currency = currency, ValidFrom = start }).ToList(),
        };
        db.AddRange(
            Sells(shanghai, hubR, "SH-RH36", 15, 100, 20, 8, "USD", true, (0, 9.5m), (200, 8.7m)), Sells(germany, hubR, "4711-R", 7, 10, 0, 0, "EUR", false, (0, 16.5m)),
            Sells(shanghai, hubF, "SH-FH32", 15, 100, 20, 8, "USD", true, (0, 5.2m)), Sells(germany, hubF, "4711-F", 7, 10, 0, 0, "EUR", false, (0, 9.8m)),
            Sells(shanghai, drive, "SH-DT7", 15, 50, 10, 8, "USD", true, (0, 31m), (150, 28.5m)), Sells(germany, drive, "4720-7S", 7, 10, 0, 0, "EUR", false, (0, 44m)),
            Sells(istanbul, rim, "JNT-28", 3, 50, 10, 0, "TRY", true, (0, 310), (300, 285)), Sells(shanghai, rim, "SH-RM28", 15, 200, 50, 8, "USD", false, (0, 4.1m)),
            Sells(istanbul, spoke, "TEL-262", 3, 1000, 500, 0, "TRY", true, (0, 2.4m)),
            Sells(istanbul, tyre, "LST-28", 3, 50, 10, 0, "TRY", true, (0, 265)), Sells(istanbul, tube, "ICL-28", 3, 100, 50, 0, "TRY", true, (0, 78)),
            Sells(istanbul, brake, "FRN-V", 3, 20, 0, 0, "TRY", true, (0, 420)), Sells(istanbul, saddle, "SELE-C", 3, 20, 0, 0, "TRY", true, (0, 340)),
            Sells(istanbul, bar, "GDN-60", 3, 20, 0, 0, "TRY", true, (0, 290)), Sells(bursa, bar, "BM-GDN", 5, 50, 0, 0, "TRY", false, (0, 255)),
            Sells(bursa, steel, "BR-32x1.5", 4, 125, 125, 0, "TRY", true, (0, 62)), Sells(bursa, shell, "OGY-68", 6, 50, 0, 0, "TRY", true, (0, 95)),
            Sells(bursa, box, "KSA-1", 10, 5, 0, 0, "TRY", true, (0, 3200)));

        foreach (var (item, quantity) in new[] { (wheelF, 25m), (wheelR, 20m), (frameP, 5m), (rim, 40m), (hubF, 260m), (hubR, 30m), (spoke, 3000m), (tyre, 60m), (tube, 80m), (steel, 60m), (shell, 40m), (drive, 60m), (brake, 25m), (saddle, 30m), (bar, 20m) })
        {
            // Bikes have serial numbers. Hubs and drivetrains come in batches and are checked before use.
            var lot = item == hubF || item == hubR || item == drive ? new Lot { ItemId = item.Id, Number = $"L{await db.NextNumber("lot_no")}", SupplierNumber = $"SH26-{item.Id:000}", Source = "Açılış", CreatedOn = today } : null;
            if (lot is not null) { db.Add(lot); await db.SaveChangesAsync(); }
            db.Add(new StockMovement { ItemId = item.Id, Quantity = quantity, LotId = lot?.Id, PlaceId = item.HomePlaceId!.Value, Reason = "opening", CreatedBy = by, At = planning.Now.AddMonths(-7) });
        }
        foreach (var item in new[] { hubF, hubR, drive }) (item.Tracking, item.Inspect) = (Tracking.Lot, true);
        foreach (var item in new[] { city, cargo }) item.Tracking = Tracking.Serial;
        city.Inspect = true;
        foreach (var hub in new[] { hubF, hubR })
            db.AddRange(new QualityCheck { ItemId = hub.Id, Sequence = 10, Name = "Flanş çapı", NameEn = "Flange diameter", Unit = "mm", Min = 44.8m, Max = 45.2m },
                new QualityCheck { ItemId = hub.Id, Sequence = 20, Name = "Yüzeyde çizik yok", NameEn = "No scratches on the surface" });
        db.AddRange(new QualityCheck { ItemId = drive.Id, Sequence = 10, Name = "Dişlide hasar yok", NameEn = "No damage on the teeth" },
            new QualityCheck { ItemId = city.Id, Sequence = 10, Name = "Fren testi", NameEn = "Brake test" }, new QualityCheck { ItemId = city.Id, Sequence = 20, Name = "Vites ayarı", NameEn = "Gear adjustment" },
            new QualityCheck { ItemId = city.Id, Sequence = 30, Name = "Krank sıkma torku", NameEn = "Crank torque", Unit = "Nm", Min = 35, Max = 45 });

        async Task Ordered(Supplier s, int ordered, int eta, params (ItemRow Item, string Code, decimal Quantity, decimal Price)[] lines)
        {
            var number = $"PO-{await db.NextNumber("purchase_no")}";
            var po = new PurchaseOrder { Number = number, SupplierId = s.Id, Mode = s.Routes[0].Mode, Terms = s.Routes[0].Terms, OrderDate = today.AddDays(ordered), CreatedBy = by };
            foreach (var l in lines)
                po.Lines.Add(new PurchaseOrderLine { ItemId = l.Item.Id, SupplierItemCode = l.Code, Quantity = l.Quantity, UnitPrice = l.Price, Currency = "USD", BoughtFor = "",
                    Shipments = [new Shipment { Reference = $"{number}/{po.Lines.Count + 1}", Quantity = l.Quantity, Etd = today.AddDays(ordered + 15), ConfirmedEta = today.AddDays(eta), Eta = today.AddDays(eta), CustomsDays = s.Routes[0].CustomsDays }] });
            db.Add(po);
        }
        await Ordered(shanghai, -29, 26, (hubR, "SH-RH36", 100, 9.5m));
        await Ordered(shanghai, -27, 28, (drive, "SH-DT7", 100, 31m));

        // Arrived yesterday and still waiting for its quality check.
        await Ordered(shanghai, -46, -1, (hubF, "SH-FH32", 100, 5.2m));
        await db.SaveChangesAsync();
        var arrived = await db.Shipments.Include(s => s.Line).SingleAsync(s => s.Line!.ItemId == hubF.Id);
        (arrived.ReceivedQuantity, arrived.ArrivedOn) = (100, today.AddDays(-1));
        db.Add(new Inspection
        {
            Number = $"QC-{await db.NextNumber("inspection_no")}", ItemId = hubF.Id, Source = InspectionSource.Receipt, Reference = arrived.Reference, PurchaseOrderLineId = arrived.PurchaseOrderLineId, Quantity = 100, CreatedOn = today.AddDays(-1),
            Lots = [new() { Quantity = 100, Lot = new() { ItemId = hubF.Id, Number = $"L{await db.NextNumber("lot_no")}", SupplierNumber = "SH26-1187", Source = arrived.Reference, CreatedOn = today.AddDays(-1) } }],
        });

        Customer Buyer(string name, string tax, string street, string district, string town, string post, string country, string code, bool eInvoice = false) => new()
        {
            Code = $"C-{db.Customers.Local.Count + 1:000}", Name = name, TaxNumber = tax, TaxOffice = code == "TR" ? "Örnek" : "", Street = street, District = district, City = town, PostalCode = post, Country = country, CountryCode = code,
            Email = $"info{db.Customers.Local.Count + 1}@musteri.example", EInvoiceUser = eInvoice, EInvoiceAlias = eInvoice ? "urn:mail:defaultpk@musteri.example" : "",
        };
        Customer Add(Customer c) { db.Add(c); return c; }
        var shop = Add(Buyer("Örnek Bisiklet Mağazası", "0000000027", "Deneme Sokak No:3", "Kadıköy", "İstanbul", "34710", "Türkiye", "TR"));
        var council = Add(Buyer("Örnek Belediye", "0000000035", "Meydan No:1", "Seyhan", "Adana", "01010", "Türkiye", "TR", true));
        var logistics = Add(Buyer("Örnek Lojistik", "0000000042", "Liman Yolu No:8", "Gebze", "Kocaeli", "41400", "Türkiye", "TR", true));
        var german = Add(Buyer("Beispiel Radhaus GmbH", "", "Musterstrasse 1", "Mitte", "Stuttgart", "70173", "Germany", "DE"));
        var british = Add(Buyer("Sample Bikes Ltd", "", "1 Sample Street", "Camden", "London", "NW1 1AA", "United Kingdom", "GB"));
        await db.SaveChangesAsync();
        foreach (var item in new[] { city, cargo }) item.CustomsCode = "871200300000"; // sample: the real code comes from the customs broker

        async Task<CustomerOrder> Order(Customer customer, ItemRow item, decimal quantity, decimal price, string currency, int due, int days, Incoterm terms = Incoterm.EXW,
            decimal origin = 0, decimal freight = 0, decimal insurance = 0, decimal duty = 0, decimal fees = 0)
        {
            var order = new CustomerOrder
            {
                Number = $"SO-{await db.NextNumber("order_no")}", CustomerId = customer.Id, OrderDate = today, ItemId = item.Id, Quantity = quantity, UnitPrice = price, Currency = currency,
                RequestedDate = today.AddDays(due), PromisedDate = today.AddDays(due), DeliveryDays = days, PenaltyPctPerDay = 0.3m, PenaltyCapPct = 10,
                Terms = terms, OriginCharges = origin, Freight = freight, Insurance = insurance, ImportDutyPct = duty, ImportFees = fees,
            };
            db.Add(order);
            await db.SaveChangesAsync();
            return order;
        }
        (german.Currency, british.Currency) = ("EUR", "EUR");
        SalesPrice Asked(ItemRow item, decimal price, string currency, decimal from = 0, Customer? customer = null) => new() { ItemId = item.Id, Price = price, Currency = currency, MinQuantity = from, CustomerId = customer?.Id, ValidFrom = start };
        db.AddRange(Asked(city, 14200, "TRY"), Asked(city, 13500, "TRY", 50), Asked(city, 290, "EUR"), Asked(city, 335, "USD"), Asked(city, 285, "EUR", 50, german), Asked(cargo, 21500, "TRY"), Asked(cargo, 440, "EUR"), Asked(wheelF, 1950, "TRY"), Asked(wheelR, 2100, "TRY"));
        await Order(shop, wheelR, 24, 2100, "TRY", 16, 1);
        var second = await Order(council, city, 50, 13500, "TRY", 53, 2);
        var third = await Order(logistics, cargo, 20, 21500, "TRY", 60, 2);
        var fourth = await Order(german, city, 60, 285, "EUR", 92, 8, Incoterm.DAP, 250, 1400, 60);
        await Order(british, city, 40, 262, "EUR", 113, 3, Incoterm.FOB, 320, 1900, 80, 14, 300);
        foreach (var line in await db.Set<PurchaseOrderLine>().Include(l => l.Orders).Where(l => l.ItemId != hubF.Id).ToListAsync())
        {
            line.BoughtFor = $"{second.Number}, {third.Number}, {fourth.Number}";
            line.Orders = [new() { OrderId = second.Id, Quantity = 50 }, new() { OrderId = third.Id, Quantity = 20 }, new() { OrderId = fourth.Id, Quantity = 30 }];
        }
        var quote = new Quote
        {
            Number = $"QT-{await db.NextNumber("quote_no")}", CustomerId = shop.Id, Status = QuoteStatus.Sent, Date = today, ValidUntil = today.AddDays(30), Currency = "TRY", DeliveryDate = today.AddDays(120), DeliveryDays = 1,
            CreatedBy = by, Lines = [new() { ItemId = city.Id, Quantity = 15, UnitPrice = 14200 }, new() { ItemId = wheelF.Id, Quantity = 10, UnitPrice = 1950 }],
        };
        db.Add(quote);
        // Some money already moving: an advance to Shanghai, a part-paid bill, and a customer balance from before.
        Bill Owed(string number, int date, int due, decimal net, decimal vat, string note = "") => new() { Number = number, Date = today.AddDays(date), DueDate = today.AddDays(due), Currency = "TRY", Net = net, Vat = vat, Total = net + vat, Note = note, CreatedBy = by };
        async Task<Payment> Paid(bool incoming, int days, decimal amount, string currency) =>
            new() { Number = $"PM-{await db.NextNumber("payment_no")}", Incoming = incoming, Date = today.AddDays(days), Amount = amount, Currency = currency, Method = PaymentMethod.Transfer, CreatedBy = by };
        var old = Owed("DEVİR-1", -45, -12, 84000, 16800, "Önceki programdan devir");
        old.Customer = council;
        var steelBill = Owed("BRS-2041", -38, -8, 46500, 9300);
        steelBill.Supplier = bursa;
        var tyreBill = Owed("IST-7730", -20, 10, 31800, 6360);
        tyreBill.Supplier = istanbul;
        (steelBill.NotExpense, tyreBill.NotExpense) = (true, true); // parts, so their cost is in the products
        // Electricity: one bill is divided between the departments, the newest is not yet.
        var power = new Supplier { Code = "ENERJI", Name = "Örnek Enerji", City = "Bursa", Country = "Türkiye", Email = "fatura@enerji.example" };
        var (powerBill, newPowerBill) = (Owed("EN-1107", -48, -18, 18400, 3680, "Elektrik"), Owed("EN-1214", -17, 13, 19600, 3920, "Elektrik"));
        (powerBill.Supplier, newPowerBill.Supplier) = (power, power);
        powerBill.Costs.AddRange(new[] { (wheels, 1900m), (frames, 6200m), (main, 2600m), (paint, 6800m), (packing, 900m) }.Select(c => new CostEntry { DepartmentId = c.Item1.Id, Kind = ExpenseKind.Energy, Date = powerBill.Date, Amount = c.Item2, CreatedBy = by }));
        db.AddRange(old, steelBill, tyreBill, powerBill, newPowerBill);
        await db.SaveChangesAsync();
        var (part, halfSteel, advance) = (await Paid(true, -10, 40000, "TRY"), await Paid(false, -9, 30000, "TRY"), await Paid(false, -28, 900, "USD"));
        (part.Customer, halfSteel.Supplier, advance.Supplier) = (council, bursa, shanghai);
        part.Uses.Add(new() { BillId = old.Id, Amount = 40000, Taken = 40000 });
        halfSteel.Uses.Add(new() { BillId = steelBill.Id, Amount = 30000, Taken = 30000 });
        db.AddRange(part, halfSteel, advance);

        await db.SaveChangesAsync();
        await Machines();
        await History();
        await Relations();
        await Buying();
        await Books();

        // One price that runs out soon, to show the warning.
        (await db.SupplierParts.Include(p => p.Prices).SingleAsync(p => p.SupplierItemCode == "FRN-V")).Prices[0].ValidTo = today.AddDays(22);

        await db.SaveChangesAsync();
        await tx.CommitAsync();
        db.LogChanges = true;

        // Two months of books: the first is closed, the second waits for its closing.
        async Task Books()
        {
            var first = new DateOnly(today.Year, today.Month, 1).AddMonths(-2);
            var ledger = new LedgerService(db, planning, new MoneyService(db, planning));
            (await db.Settings.SingleAsync()).BooksStart = first;
            async Task Typed(DateOnly on, string text, params (string Account, decimal Amount)[] lines)
            {
                await ledger.Add(EntryKind.Manual, "", on, on, text, lines.Select(l => new Posting(l.Account, l.Amount)).ToList(), by);
                await db.SaveChangesAsync();
            }
            foreach (var bill in await db.Bills.Where(b => b.SupplierId != null && b.PurchaseOrderId == null).ToListAsync()) bill.AccountId = bill.NotExpense ? 150 : 730;
            await db.SaveChangesAsync();
            await Typed(first, "Açılış: banka, makineler ve kredi", ("102", 2400000), ("253", 3600000), ("257", -900000), ("300", -1200000), ("500", -3900000));
            foreach (var month in new[] { first, first.AddMonths(1) })
            {
                var end = month.AddMonths(1).AddDays(-1);
                await ledger.Post(null, end, by);
                await Typed(end, $"{month:yyyy-MM} ücretleri", ("720", 210000), ("730", 80000), ("770", 95000), ("335", -262000), ("360", -48000), ("361", -75000));
                await Typed(end, $"{month:yyyy-MM} amortismanı", ("730", 30000), ("257", -30000));
                await Typed(end, $"{month:yyyy-MM} kirası", ("770", 60000), ("191", 12000), ("102", -72000));
                if (month == first) await ledger.Close(by);
            }
        }

        // Frames at the subcontractor, a purchase that waits for approval, and what we hope to sell.
        async Task Buying()
        {
            var version = await db.BomVersions.SingleAsync(v => v.ItemId == frameP.Id);
            var job = new Job
            {
                Number = "WO-0200", ItemId = frameP.Id, Quantity = 6, PlannedStart = today.AddDays(-2), PlannedFinish = today.AddDays(4), MadeFor = "", PartsTaken = true, MaterialCostTry = 8200, BomVersionId = version.Id, CreatedBy = by,
                Steps = (await db.RoutingSteps.AsNoTracking().Where(s => s.ItemId == frameP.Id).ToListAsync()).Select(s => new JobStep
                {
                    Sequence = s.Sequence, Name = s.Name, NameEn = s.NameEn, WorkCenterId = s.WorkCenterId, LineId = s.WorkCenterId is null ? null : painting.Lines[0].Id, SetupHours = s.SetupHours, RunHoursPerUnit = s.RunHoursPerUnit,
                    SubcontractPriceTry = s.SubcontractPriceTry, SubcontractDays = s.SubcontractDays, SupplierId = s.SupplierId,
                }).ToList(),
            };
            db.Add(job);
            await db.SaveChangesAsync();
            db.Add(new SubcontractOrder { Number = $"FS-{await db.NextNumber("subcontract_no")}", JobStepId = job.Steps.Single(s => s.WorkCenterId is null).Id, SupplierId = blasting.Id, Quantity = 6, UnitPrice = 110, Currency = "TRY", SentOn = today.AddDays(-1), DueOn = today.AddDays(2), CreatedBy = by });

            SupplierOffer Quoted(Supplier s, string currency, int lead, decimal price, string note) =>
                new() { SupplierId = s.Id, RouteId = s.Routes[0].Id, Currency = currency, LeadTimeDays = lead, ValidUntil = today.AddDays(21), Note = note, Lines = [new() { ItemId = drive.Id, Quantity = 200, UnitPrice = price }] };
            var request = new PurchaseRequest
            {
                Number = $"PR-{await db.NextNumber("request_no")}", CreatedOn = today.AddDays(-4), NeededBy = today.AddDays(90), Reason = "Bahar sezonu için aktarma seti", CreatedBy = "Demo Planlama", Status = RequestStatus.Waiting,
                Lines = [new() { ItemId = drive.Id, Quantity = 200 }], Offers = [Quoted(shanghai, "USD", 18, 27.9m, "200 adet ve üzeri için"), Quoted(germany, "EUR", 7, 41.5m, "")],
            };
            db.Add(request);
            await db.SaveChangesAsync();
            request.OfferId = request.Offers[0].Id;
            request.Decisions.Add(new() { Kind = DecisionKind.Submitted, At = planning.Now.AddDays(-1), By = "Demo Tedarik", AmountTry = 200 * 27.9m * 45, Note = "Deniz yolu yetişiyor, Almanya'dan çok daha ucuz." });
            db.Add(new PurchaseRequest { Number = $"PR-{await db.NextNumber("request_no")}", CreatedOn = today.AddDays(-1), NeededBy = today.AddDays(30), Reason = "Yedek sele", CreatedBy = "Demo Depo", Lines = [new() { ItemId = saddle.Id, Quantity = 40 }] });

            var month = new DateOnly(today.Year, today.Month, 1);
            foreach (var (item, quantities) in new[] { (city, new[] { 0m, 50, 60, 60, 70, 60 }), (cargo, [0, 0, 20, 15, 15, 20]) })
                for (var m = 0; m < quantities.Length; m++)
                    if (quantities[m] > 0) db.Add(new SalesForecast { ItemId = item.Id, Month = month.AddMonths(m), Quantity = quantities[m] });
            await db.SaveChangesAsync();
        }

        async Task Relations()
        {
            int Person(Role role) => db.Users.Local.Single(u => u.Role == role).Id;
            Contact Knows(Customer c, string name, string title, string mail) { var x = new Contact { Customer = c, Name = name, Title = title, Email = mail, Phone = "+90 000 000 00 00" }; db.Add(x); return x; }
            var buyer = Knows(council, "Örnek Satın Alma", "Satın alma sorumlusu", "satinalma@example.com");
            var workshop = Knows(logistics, "Örnek Atölye", "Atölye şefi", "atolye@example.com");
            var german1 = Knows(german, "Sample Buyer", "Einkauf", "einkauf@example.com");
            Knows(shop, "Örnek Mağaza", "Mağaza müdürü", "magaza@example.com");
            void Said(Customer c, Contact? who, ActivityKind kind, int days, string text) => db.Add(new Activity { Customer = c, Contact = who, Kind = kind, Date = today.AddDays(days), Text = text, CreatedBy = by });
            void ToDo(Customer c, int days, string text, Role role) => db.Add(new Activity { Customer = c, Kind = ActivityKind.Task, Date = today.AddDays(-3), DueOn = today.AddDays(days), Text = text, AssigneeId = Person(role), CreatedBy = by });
            Said(council, buyer, ActivityKind.Call, -3, "Bahar için 40 bisiklet daha düşünüyorlar. Teklif istediler.");
            Said(german, german1, ActivityKind.Meeting, -12, "Yeni renk seçenekleri konuşuldu. RAL 6005 örneği istediler.");
            Said(logistics, workshop, ActivityKind.Email, -6, "Kargo bisikletlerinin fren ayarı için kılavuz gönderildi.");
            ToDo(council, 2, "40 bisiklet için teklif hazırla", Role.Sales);
            ToDo(german, -1, "RAL 6005 boya örneğini gönder", Role.Sales);
            ToDo(council, 5, "Geciken bakiyeyi hatırlat", Role.Finance);
            async Task<Ticket> Asked(Customer c, Contact? who, TicketKind kind, TicketPriority priority, string subject, string text, int days, int due, Role role) => new()
            {
                Number = $"TK-{await db.NextNumber("ticket_no")}", Customer = c, Contact = who, Kind = kind, Priority = priority, Subject = subject, Description = text, CreatedOn = today.AddDays(days), DueOn = today.AddDays(due), AssigneeId = Person(role), CreatedBy = by,
            };
            Task<CustomerOrder> Last(Customer c) => db.Orders.Where(o => o.CustomerId == c.Id && o.DeliveredOn != null).OrderByDescending(o => o.DeliveredOn).FirstAsync();
            var manual = await Asked(shop, null, TicketKind.Question, TicketPriority.Low, "Jant ölçüsü", "28 inç jant 32 mm lastiğe uyar mı?", -40, -33, Role.Sales);
            (manual.Status, manual.ClosedOn, manual.Resolution) = (TicketStatus.Closed, today.AddDays(-38), "Uyar. Ölçü tablosu e-postayla gönderildi.");
            var paint = await Asked(council, buyer, TicketKind.Complaint, TicketPriority.High, "Üç bisiklette boya çiziği", "Teslim edilen bisikletlerin üçünde üst boruda çizik var. Fotoğraf gönderdiler.", -4, 1, Role.Quality);
            paint.OrderId = (await Last(council)).Id;
            paint.Comments.Add(new() { Text = "Fotoğraflar incelendi. Çizikler paketleme sırasında olmuş görünüyor.", CreatedBy = "Demo Kalite", At = DateTime.UtcNow.AddDays(-2) });
            var brakes = await Asked(logistics, workshop, TicketKind.Request, TicketPriority.Normal, "Yedek fren balatası", "10 takım yedek balata fiyatı istiyorlar.", -2, 5, Role.Sales);
            brakes.Status = TicketStatus.Waiting;
            brakes.OrderId = (await Last(logistics)).Id;
            db.AddRange(manual, paint, brakes);
            await db.SaveChangesAsync();
        }

        async Task Machines()
        {
            int LineOf(string code) => db.Lines.Local.Single(l => l.Code == code).Id;
            Machine Place(string code, string tr, string en, string line) { var m = new Machine { Code = code, Name = tr, NameEn = en, LineId = LineOf(line), Maker = "Örnek Makine", SerialNumber = $"SN-{code}" }; db.Add(m); return m; }
            var truing = Place("MC-01", "Jant ayar tezgâhı", "Wheel truing stand", "WHEEL-1");
            var welder = Place("MC-02", "Kaynak robotu", "Welding robot", "WELD-1");
            Place("MC-03", "Kaynak makinesi", "Welding machine", "WELD-2");
            var booth = Place("MC-04", "Boya kabini fırını", "Paint booth oven", "PAINT-1");
            MaintenancePlan Repeat(Machine m, string tr, string en, int days, decimal runHours, decimal hours, int due, int? last) =>
                new() { Machine = m, Name = tr, NameEn = en, EveryDays = days, EveryHours = runHours, Hours = hours, FirstDue = today.AddDays(due), LastDone = last is { } l ? today.AddDays(l) : null };
            var filters = Repeat(booth, "Filtre değişimi", "Filter change", 30, 0, 4, 12, -18);
            db.AddRange(filters, Repeat(booth, "Yıllık fırın bakımı", "Yearly oven service", 365, 0, 16, 43, null), Repeat(welder, "Robot kalibrasyonu", "Robot calibration", 90, 400, 6, 25, -65), Repeat(truing, "Yağlama ve ayar", "Lubrication and adjustment", 60, 0, 2, 5, -55));
            await db.SaveChangesAsync();
            async Task Done(Machine m, MaintenancePlan? plan, string what, int days, decimal hours, decimal cost) => db.Add(new MaintenanceJob
            {
                Number = $"MW-{await db.NextNumber("maintenance_no")}", MachineId = m.Id, PlanId = plan?.Id, Breakdown = plan is null, Description = what, Date = today.AddDays(days), Hours = hours, ActualHours = hours, Status = MaintenanceStatus.Done,
                DoneOn = today.AddDays(days), DoneBy = by, ServiceCostTry = cost, CreatedBy = by,
            });
            await Done(booth, null, "Isıtıcı arızası", -71, 9, 14500);
            await Done(welder, null, "Tel sürücü sıkıştı", -34, 3, 2800);
            await Done(booth, filters, "Filtre değişimi", -18, 4, 3200);
        }

        // Half a year of finished work, so that the reports have something to show. It leaves today's stock alone.
        async Task History()
        {
            var n = 100;
            var versions = await db.BomVersions.AsNoTracking().Include(v => v.Lines).ToListAsync();
            var data = await planning.Load();
            foreach (var (customer, item, quantity, price, currency, days, late) in new[]
                     {
                         (shop, city, 12m, 12600m, "TRY", 171, 0), (council, city, 30m, 12200m, "TRY", 158, 0), (german, city, 40m, 272m, "EUR", 139, 4), (logistics, cargo, 12m, 20400m, "TRY", 128, 0), (shop, wheelR, 40m, 1950m, "TRY", 117, 0),
                         (council, city, 25m, 12900m, "TRY", 104, 6), (german, city, 45m, 276m, "EUR", 92, 0), (shop, city, 14m, 13100m, "TRY", 80, 0), (logistics, cargo, 15m, 20900m, "TRY", 69, 9), (british, city, 35m, 258m, "EUR", 55, 0),
                         (german, city, 50m, 280m, "EUR", 41, 0), (shop, wheelF, 50m, 1800m, "TRY", 33, 0), (council, city, 28m, 13300m, "TRY", 20, 3), (logistics, cargo, 10m, 21300m, "TRY", 9, 0),
                     })
            {
                var on = today.AddDays(-days);
                var order = new CustomerOrder
                {
                    Number = $"SO-0{++n}", Customer = customer, OrderDate = on.AddDays(-50), Item = item, Quantity = quantity, UnitPrice = price, Currency = currency, RequestedDate = on.AddDays(2 - late), PromisedDate = on.AddDays(2 - late),
                    DeliveryDays = 2, DeliveredQuantity = quantity, DeliveredOn = on, PenaltyPctPerDay = 0.3m, PenaltyCapPct = 10, Terms = Incoterm.EXW,
                };
                db.Add(order);
                var steps = await db.RoutingSteps.AsNoTracking().Where(s => s.ItemId == item.Id).OrderBy(s => s.Sequence).ToListAsync();
                var spoiled = late > 0 ? 1 : 0;
                var (from, to) = (on.AddDays(-12), on.AddDays(-3));
                var job = new Job
                {
                    Number = $"WO-0{n}", ItemId = item.Id, Quantity = quantity + spoiled, PlannedStart = from, PlannedFinish = to.AddDays(-late), MadeFor = order.Number, Status = JobStatus.Completed, CompletedQuantity = item == city ? quantity + spoiled : quantity, CompletedOn = to, PartsTaken = true, CreatedBy = by, BomVersionId = BomService.On(versions.Where(v => v.ItemId == item.Id), from)?.Id,
                    Steps = steps.Select(s => new JobStep
                    {
                        Sequence = s.Sequence, Name = s.Name, NameEn = s.NameEn, WorkCenterId = s.WorkCenterId, SetupHours = s.SetupHours, RunHoursPerUnit = s.RunHoursPerUnit, SubcontractPriceTry = s.SubcontractPriceTry, SubcontractDays = s.SubcontractDays,
                        GoodQuantity = item == city ? quantity + spoiled : quantity, DoneOn = to, DoneBy = by,
                    }).ToList(),
                };
                var version = versions.SingleOrDefault(v => v.Id == job.BomVersionId);
                JobCostService.SavePlan(job, version, data, from);
                foreach (var l in job.Plan.Where(l => l.ItemId is not null).ToList())
                {
                    // A late job used some parts twice, and one shipment of drivetrains was dearer than planned.
                    var used = l.Quantity + (late > 0 && l.ItemId != drive.Id ? Math.Ceiling(l.Quantity * 0.03m) : 0);
                    var cost = Math.Round(l.MaterialTry / l.Quantity * used * (l.ItemId == drive.Id ? 1.04m : 1), 4);
                    job.Parts.Add(new() { ItemId = l.ItemId!.Value, Quantity = used, CostTry = cost, Date = from, CreatedBy = by });
                    job.MaterialCostTry += cost;
                    // In and out again, so that today's stock stays as it is.
                    var at = TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(new(9, 0)), PlanningService.Istanbul);
                    foreach (var (amount, reason) in new[] { (used, "receipt"), (-used, "job_use") }) db.Add(new StockMovement { ItemId = l.ItemId.Value, Quantity = amount, PlaceId = StockPlace.Default, Reason = reason, Reference = job.Number, CreatedBy = by, At = at });
                }
                db.Add(job);
                await db.SaveChangesAsync();
                foreach (var s in steps.Where(s => s.WorkCenterId is not null))
                {
                    // Real work rarely matches the plan: paint took longer, assembly got a little faster.
                    var hours = Math.Round((s.SetupHours + s.RunHoursPerUnit * job.Quantity) * (s.WorkCenterId == painting.Id ? 1.18m : s.WorkCenterId == assembly.Id ? 0.96m : 1.04m) * 4) / 4;
                    var worker = await db.Employees.FirstAsync(e => db.WorkCenters.Any(w => w.Id == s.WorkCenterId && w.DepartmentId == e.DepartmentId));
                    for (var d = 0; hours > 0; d++, hours -= 8) db.Add(new TimeEntry { JobId = job.Id, EmployeeId = worker.Id, WorkCenterId = s.WorkCenterId!.Value, Date = to.AddDays(-d), Hours = Math.Min(8, hours), EnteredBy = by });
                }
                if (item == city) db.Add(Checked(InspectionSource.Job, job.Number, city, quantity + spoiled, spoiled, to));

                var then = new PlanningService(db, new PastClock(on));
                var rate = currency == "EUR" ? 52 : 1;
                var invoice = await new EDocumentService(db, then, new NoGateway()).WriteInvoice(order, null, null, new InvoiceInput(rate, on.AddDays(30), TransportMode.Road, ""), by);
                invoice.Status = EDocumentStatus.Accepted;
                await db.SaveChangesAsync();
                if (days > 30) db.Add(new Payment
                {
                    Number = $"PM-0{n}", Incoming = true, CustomerId = customer.Id, Date = on.AddDays(28 + late), Amount = invoice.Total, Currency = currency, Method = PaymentMethod.Transfer, CreatedBy = by, Uses = [new() { InvoiceId = invoice.Id, Amount = invoice.Total, Taken = invoice.Total }],
                });
            }
            foreach (var (supplier, item, code, quantity, price, currency, days, late, rejected) in new[]
                     {
                         (shanghai, hubF, "SH-FH32", 200m, 4.9m, "USD", 150, 9, 12m), (shanghai, hubR, "SH-RH36", 200m, 8.7m, "USD", 146, 0, 5m), (shanghai, drive, "SH-DT7", 150m, 28.5m, "USD", 95, 16, 4m), (germany, drive, "4720-7S", 40m, 44m, "EUR", 74, 0, 0m),
                         (istanbul, rim, "JNT-28", 300m, 285m, "TRY", 120, 0, 0m), (istanbul, tyre, "LST-28", 200m, 265m, "TRY", 88, 1, 0m), (bursa, steel, "BR-32x1.5", 500m, 62m, "TRY", 62, 0, 0m), (istanbul, rim, "JNT-28", 200m, 310m, "TRY", 38, 0, 0m),
                     })
            {
                var on = today.AddDays(-days);
                var route = supplier.Routes[0];
                var number = $"PO-0{++n}";
                var line = new PurchaseOrderLine { ItemId = item.Id, SupplierItemCode = code, Quantity = quantity, UnitPrice = price, Currency = currency };
                line.Shipments.Add(new Shipment { Reference = $"{number}/1", Quantity = quantity, ReceivedQuantity = quantity, ConfirmedEta = on.AddDays(-late), Eta = on, ArrivedOn = on, CustomsDays = route.CustomsDays });
                var po = new PurchaseOrder { Number = number, SupplierId = supplier.Id, Mode = route.Mode, Terms = route.Terms, OrderDate = on.AddDays(-late - route.TransitDays - 15), CreatedBy = by, Lines = [line] };
                db.Add(po);
                await db.SaveChangesAsync();
                if (item.Inspect)
                {
                    var check = Checked(InspectionSource.Receipt, $"{number}/1", item, quantity, rejected, on);
                    check.PurchaseOrderLineId = line.Id;
                    db.Add(check);
                }
                var net = (quantity - rejected) * price;
                var bill = new Bill { Number = $"F-{n}", SupplierId = supplier.Id, PurchaseOrderId = po.Id, Date = on, DueDate = on.AddDays(30), Currency = currency, Net = net, Total = net, CreatedBy = by };
                db.Add(bill);
                await db.SaveChangesAsync();
                db.Add(new Payment { Number = $"PM-0{n}", SupplierId = supplier.Id, Date = on.AddDays(29), Amount = net, Currency = currency, Method = PaymentMethod.Transfer, CreatedBy = by, Uses = [new() { BillId = bill.Id, Amount = net, Taken = net }] });
            }

            Inspection Checked(InspectionSource source, string reference, ItemRow item, decimal quantity, decimal rejected, DateOnly on) => new()
            {
                Number = $"QC-0{++n}", ItemId = item.Id, Source = source, Reference = reference, Quantity = quantity, Rejected = rejected, CreatedOn = on, DoneOn = on, DoneBy = by, Note = rejected > 0 ? "Çizik" : "",
                Action = rejected == 0 ? null : source == InspectionSource.Receipt ? RejectAction.ReturnToSupplier : RejectAction.Scrap,
            };
        }
    }

    private sealed class PastClock(DateOnly day) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);
    }
}
