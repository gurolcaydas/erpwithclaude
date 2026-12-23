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
    public static async Task Seed(ErpDb db, PlanningService planning, IPasswordHasher<AppUser> hasher, string password)
    {
        if (await db.Items.AnyAsync() || await db.Users.AnyAsync()) return;
        await using var tx = await db.Database.BeginTransactionAsync();
        var today = planning.Today;
        var start = today.AddYears(-1);
        const string by = "Demo";

        foreach (var (role, name) in new[] { (Role.Admin, "Demo Yönetici"), (Role.Planning, "Demo Planlama"), (Role.Production, "Demo Üretim"), (Role.SupplyChain, "Demo Tedarik"),
                     (Role.Sales, "Demo Satış"), (Role.Warehouse, "Demo Depo"), (Role.Finance, "Demo Finans") })
        {
            var user = new AppUser { Email = $"{role.ToString().ToLowerInvariant()}@demo.local", Name = name, Role = role };
            user.PasswordHash = hasher.HashPassword(user, password);
            db.Add(user);
        }
        db.Add(new Settings { CompanyName = "Demo Bisiklet A.Ş. (örnek veri / sample data)", CompanyAddress = "Örnek Sanayi Bölgesi, Bursa, Türkiye", OverheadPct = 25, OvertimePct = 50 });
        db.AddRange(new ExchangeRateRow { Currency = "USD", RateToTry = 45, ValidFrom = start }, new ExchangeRateRow { Currency = "EUR", RateToTry = 52, ValidFrom = start });
        // Fixed-date holidays only. The two religious holidays move every year and have to be entered.
        for (var year = today.Year; year <= today.Year + 1; year++)
            foreach (var (month, day, name) in new[] { (1, 1, "Yılbaşı"), (4, 23, "Ulusal Egemenlik ve Çocuk Bayramı"), (5, 1, "Emek ve Dayanışma Günü"), (5, 19, "Gençlik ve Spor Bayramı"),
                         (7, 15, "Demokrasi ve Millî Birlik Günü"), (8, 30, "Zafer Bayramı"), (10, 29, "Cumhuriyet Bayramı") })
                db.Add(new Holiday { Date = new DateOnly(year, month, day), Name = name });

        var wheels = new Department { Code = "WHEEL", Name = "Tekerlek Bölümü", NameEn = "Wheel division" };
        var frames = new Department { Code = "FRAME", Name = "Kadro Bölümü", NameEn = "Frame division" };
        var main = new Department { Code = "MAIN", Name = "Ana Üretim", NameEn = "Main production" };
        db.AddRange(wheels, frames, main);
        await db.SaveChangesAsync();

        WorkCenterRow Center(string code, string tr, string en, Department d, decimal hours) => new() { Code = code, Name = tr, NameEn = en, DepartmentId = d.Id, HoursPerDay = hours };
        var building = Center("WC-WHEEL", "Tekerlek örme", "Wheel building", wheels, 14);
        var welding = Center("WC-WELD", "Kaynak", "Welding", frames, 16);
        var assembly = Center("WC-ASSY", "Montaj hattı", "Assembly line", main, 24);
        db.AddRange(building, welding, assembly);
        await db.SaveChangesAsync();
        db.AddRange(new[] { (building, 420m, 60m), (welding, 480m, 180m), (assembly, 400m, 40m) }
            .Select(r => new WorkCenterRateRow { WorkCenterId = r.Item1.Id, LabourPerHourTry = r.Item2, MachinePerHourTry = r.Item3, ValidFrom = start }));

        var i = 0;
        foreach (var (name, dep, cost) in new[] { ("Örnek Çalışan 1", wheels, 72000m), ("Örnek Çalışan 2", wheels, 78000m), ("Örnek Çalışan 3", frames, 88000m), ("Örnek Çalışan 4", frames, 84000m),
                     ("Örnek Çalışan 5", main, 70000m), ("Örnek Çalışan 6", main, 74000m), ("Örnek Çalışan 7", main, 76000m) })
        {
            var e = new Employee { Code = $"E-{++i:00}", Name = name, DepartmentId = dep.Id };
            db.Add(e);
            await db.SaveChangesAsync();
            db.Add(new EmployeePay { EmployeeId = e.Id, MonthlyCostTry = cost, WorkedHoursPerMonth = 180, ValidFrom = start });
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

        void Bom(ItemRow parent, params (ItemRow Item, decimal Quantity, decimal Scrap)[] lines) =>
            db.AddRange(lines.Select(l => new BomLineRow { ParentId = parent.Id, ComponentId = l.Item.Id, Quantity = l.Quantity, ScrapPct = l.Scrap, ValidFrom = start }));
        Bom(city, (frameP, 1, 0), (wheelF, 1, 0), (wheelR, 1, 0), (drive, 1, 0), (brake, 1, 0), (saddle, 1, 0), (bar, 1, 0));
        Bom(cargo, (frameP, 1, 0), (wheelF, 2, 0), (wheelR, 1, 0), (drive, 1, 0), (brake, 1, 0), (saddle, 1, 0), (bar, 1, 0), (box, 1, 0));
        Bom(wheelF, (rim, 1, 1), (hubF, 1, 0), (spoke, 32, 2), (tyre, 1, 0), (tube, 1, 0));
        Bom(wheelR, (rim, 1, 1), (hubR, 1, 0), (spoke, 36, 2), (tyre, 1, 0), (tube, 1, 0));
        Bom(frameP, (frameW, 1, 0));
        Bom(frameW, (steel, 4.2m, 5), (shell, 1, 0));

        RoutingStepRow Step(ItemRow item, int no, string tr, string en, WorkCenterRow wc, decimal setup, decimal run) =>
            new() { ItemId = item.Id, Sequence = no, Name = tr, NameEn = en, WorkCenterId = wc.Id, SetupHours = setup, RunHoursPerUnit = run };
        db.AddRange(
            Step(city, 10, "Montaj", "Assembly", assembly, 2, 1.2m), Step(city, 20, "Son kontrol", "Final check", assembly, 0, 0.2m),
            Step(cargo, 10, "Montaj", "Assembly", assembly, 2, 1.8m), Step(cargo, 20, "Son kontrol", "Final check", assembly, 0, 0.3m),
            Step(wheelF, 10, "Örme ve merkezleme", "Build and true", building, 1, 0.5m), Step(wheelR, 10, "Örme ve merkezleme", "Build and true", building, 1, 0.6m),
            Step(frameW, 10, "Kesim ve kaynak", "Cut and weld", welding, 3, 0.7m),
            new RoutingStepRow { ItemId = frameP.Id, Sequence = 10, Name = "Toz boya (fason)", NameEn = "Powder coating (subcontractor)", SubcontractPriceTry = 260, SubcontractDays = 4 });

        SupplierRoute Road(int days) => new() { Mode = TransportMode.Road, Terms = Incoterm.DAP, TransitDays = days };
        var shanghai = new Supplier { Code = "S-SHA", Name = "Sample Shanghai Parts", City = "Shanghai", Country = "China", Email = "orders@shanghai.example", Routes = [
            new() { Mode = TransportMode.Sea, Terms = Incoterm.FOB, TransitDays = 40, CustomsDays = 5, Currency = "USD", FreightPerKg = 0.6m, ForwardingFee = 350, InsurancePct = 0.5m, CustomsFeeTry = 9000 },
            new() { Mode = TransportMode.Air, Terms = Incoterm.FOB, TransitDays = 5, CustomsDays = 3, Currency = "USD", FreightPerKg = 6.5m, ForwardingFee = 180, InsurancePct = 0.5m, CustomsFeeTry = 9000 }] };
        var germany = new Supplier { Code = "S-GER", Name = "Muster Fahrradteile", City = "Stuttgart", Country = "Germany", Email = "verkauf@fahrradteile.example", Routes = [
            new() { Mode = TransportMode.Road, Terms = Incoterm.EXW, TransitDays = 7, CustomsDays = 2, Currency = "EUR", OriginCharges = 120, FreightPerKg = 1.1m, ForwardingFee = 150, InsurancePct = 0.4m, CustomsFeeTry = 6500 }] };
        var istanbul = new Supplier { Code = "S-IST", Name = "Örnek İstanbul Yan Sanayi", City = "İstanbul", Country = "Türkiye", Email = "siparis@istanbul.example", Routes = [Road(2)] };
        var bursa = new Supplier { Code = "S-BUR", Name = "Örnek Bursa Metal", City = "Bursa", Country = "Türkiye", Email = "satis@bursa.example", Routes = [Road(1)] };
        db.AddRange(shanghai, germany, istanbul, bursa);
        await db.SaveChangesAsync();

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
            db.Add(new StockMovement { ItemId = item.Id, Quantity = quantity, Reason = "opening", CreatedBy = by, At = planning.Now });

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

        async Task Order(string customer, string country, ItemRow item, decimal quantity, decimal price, string currency, int due, int days, Incoterm terms = Incoterm.EXW,
            decimal origin = 0, decimal freight = 0, decimal insurance = 0, decimal duty = 0, decimal fees = 0) => db.Add(new CustomerOrder
        {
            Number = $"SO-{await db.NextNumber("order_no")}", Customer = customer, Country = country, ItemId = item.Id, Quantity = quantity, UnitPrice = price, Currency = currency,
            RequestedDate = today.AddDays(due), PromisedDate = today.AddDays(due), DeliveryDays = days, PenaltyPctPerDay = 0.3m, PenaltyCapPct = 10,
            Terms = terms, OriginCharges = origin, Freight = freight, Insurance = insurance, ImportDutyPct = duty, ImportFees = fees,
        });
        await Order("Örnek Bisiklet Mağazası", "Türkiye", wheelR, 24, 2100, "TRY", 16, 1);
        await Order("Örnek Belediye", "Türkiye", city, 50, 13500, "TRY", 44, 2);
        await Order("Örnek Lojistik", "Türkiye", cargo, 20, 21500, "TRY", 50, 2);
        await Order("Beispiel Radhaus GmbH", "Germany", city, 60, 285, "EUR", 72, 8, Incoterm.DAP, 250, 1400, 60);
        await Order("Sample Bikes Ltd", "United Kingdom", city, 40, 262, "EUR", 93, 3, Incoterm.FOB, 320, 1900, 80, 14, 300);

        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }
}
