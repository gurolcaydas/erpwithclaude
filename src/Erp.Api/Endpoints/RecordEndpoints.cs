using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record CustomerInput(string Name, string TaxNumber, string TaxOffice, string Street, string District, string City, string PostalCode, string Country, string CountryCode, string Email,
    bool EInvoiceUser, string EInvoiceAlias, string EDespatchAlias, bool Active, int PaymentDays = 30, string Currency = "TRY");
public record SupplierInput(string Code, string Name, string City, string Country, string Email, bool Active, int PaymentDays = 30);
public record RouteInput(TransportMode Mode, Incoterm Terms, int TransitDays, int CustomsDays, string Currency, decimal OriginCharges, decimal FreightPerKg, decimal ForwardingFee, decimal InsurancePct, decimal CustomsFeeTry);
public record EmployeeInput(string Code, string Name, int DepartmentId, bool Active);
public record PayInput(decimal MonthlyCostTry, decimal WorkedHoursPerMonth, DateOnly ValidFrom);
/// <param name="Type">Null keeps the type it has, and makes a new department a production one.</param>
public record DepartmentInput(string Code, string Name, string NameEn, DepartmentType? Type = null);
public record WorkCenterInput(string Code, string Name, string NameEn, int DepartmentId);
public record HourlyRateInput(decimal LabourPerHourTry, decimal MachinePerHourTry, DateOnly ValidFrom);
public record LineInput(string Code, string Name, string NameEn, int WorkCenterId, decimal Stations, List<int> ShiftIds, bool Active);
public record LineDayInput(DateOnly Date, decimal Hours, string Note);
public record ShiftInput(string Name, string NameEn, TimeOnly Start, TimeOnly End, int BreakMinutes, decimal ExtraPayPct, bool Active);
public record ExchangeRateInput(string Currency, decimal RateToTry, DateOnly ValidFrom);
public record HolidayInput(DateOnly Date, string Name);
public record CompanyInput(string CompanyName, string TaxNumber, string TaxOffice, string Street, string District, string City, string PostalCode, string Email, decimal OverheadPct, decimal OvertimePct,
    string InvoiceProfile, string InvoiceSeries, string ArchiveSeries, string DespatchSeries, decimal? ApprovalFromTry = null, int ForecastLeadDays = 30);

/// <summary>The lists behind everything else. Records that others point to are switched off, not deleted.</summary>
public static class RecordEndpoints
{
    public static void MapRecords(this IEndpointRouteBuilder app)
    {
        Customers(app);
        Suppliers(app);
        Factory(app);
        Money(app);
    }

    private static void Customers(IEndpointRouteBuilder app)
    {
        app.MapGet("/customers", async (ErpDb db) => await db.Customers.OrderBy(c => c.Name).ToListAsync());
        app.MapPost("/customers", async (CustomerInput r, ErpDb db) =>
        {
            var numbers = await db.Customers.Select(c => c.Code).ToListAsync();
            var next = numbers.Select(c => int.TryParse(c.AsSpan(c.LastIndexOf('-') + 1), out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
            var customer = new Customer { Code = $"C-{next:000}", Name = "", Country = "" };
            await Fill(customer, r, db);
            db.Add(customer);
            await db.SaveChangesAsync();
            return new { customer.Id };
        }).Requires(Permission.ManageCustomers);
        app.MapPut("/customers/{id:int}", async (int id, CustomerInput r, ErpDb db) =>
        {
            await Fill(await db.Customers.FindAsync(id) ?? throw new NotFoundException(), r, db);
            await db.SaveChangesAsync();
        }).Requires(Permission.ManageCustomers);

        static async Task Fill(Customer c, CustomerInput r, ErpDb db)
        {
            var code = r.CountryCode.Trim().ToUpperInvariant();
            var tax = r.TaxNumber.Trim();
            if (string.IsNullOrWhiteSpace(r.Name) || string.IsNullOrWhiteSpace(r.Country) || code.Length != 2 || !code.All(char.IsAsciiLetterUpper) || r.PaymentDays is < 0 or > 365) throw new RuleException("customer_invalid");
            if (code == "TR" && tax != "" && !TaxNumbers.IsValid(tax)) throw new RuleException("tax_number_invalid");
            if (code == "TR" && r.PostalCode.Trim() is not "" and var post && !EDocumentService.IsPostalCode(post)) throw new RuleException("postal_code_invalid");
            if (tax != "" && await db.Customers.AnyAsync(x => x.Id != c.Id && x.TaxNumber == tax && x.CountryCode == code)) throw new RuleException("tax_number_taken");
            (c.Name, c.TaxNumber, c.TaxOffice, c.Street, c.District, c.City) = (r.Name.Trim(), tax, r.TaxOffice.Trim(), r.Street.Trim(), r.District.Trim(), r.City.Trim());
            (c.PostalCode, c.Country, c.CountryCode, c.Email, c.Active) = (r.PostalCode.Trim(), r.Country.Trim(), code, r.Email.Trim(), r.Active);
            await OrderEndpoints.CheckCurrency(db, r.Currency);
            (c.PaymentDays, c.Currency) = (r.PaymentDays, r.Currency);
            (c.EInvoiceUser, c.EInvoiceAlias, c.EDespatchAlias) = (code == "TR" && r.EInvoiceUser, r.EInvoiceAlias.Trim(), r.EDespatchAlias.Trim());
        }
    }

    private static void Suppliers(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/suppliers").Requires(Permission.ManageSuppliers);
        g.MapPost("", async (SupplierInput r, ErpDb db) =>
        {
            var supplier = new Supplier { Code = "", Name = "", City = "", Country = "" };
            await FillSupplier(supplier, r, db);
            db.Add(supplier);
            await db.SaveChangesAsync();
            return new { supplier.Id };
        });
        g.MapPut("/{id:int}", async (int id, SupplierInput r, ErpDb db) =>
        {
            await FillSupplier(await db.Suppliers.FindAsync(id) ?? throw new NotFoundException(), r, db);
            await db.SaveChangesAsync();
        });
        g.MapPost("/{id:int}/routes", async (int id, RouteInput r, ErpDb db) =>
        {
            if (!await db.Suppliers.AnyAsync(s => s.Id == id)) throw new NotFoundException();
            var route = new SupplierRoute { SupplierId = id };
            await FillRoute(route, r, db);
            db.Add(route);
            await db.SaveChangesAsync();
        });
        g.MapPut("/routes/{id:int}", async (int id, RouteInput r, ErpDb db) =>
        {
            await FillRoute(await db.Set<SupplierRoute>().FindAsync(id) ?? throw new NotFoundException(), r, db);
            await db.SaveChangesAsync();
        });
        g.MapDelete("/routes/{id:int}", async (int id, ErpDb db) =>
        {
            if (await db.SupplierParts.AnyAsync(p => p.PreferredRouteId == id)) throw new RuleException("in_use");
            db.Remove(await db.Set<SupplierRoute>().FindAsync(id) ?? throw new NotFoundException());
            await db.SaveChangesAsync();
        });
    }

    internal static async Task FillSupplier(Supplier s, SupplierInput r, ErpDb db)
    {
        var code = Code(r.Code);
        if (code == "" || string.IsNullOrWhiteSpace(r.Name) || string.IsNullOrWhiteSpace(r.City) || string.IsNullOrWhiteSpace(r.Country) || r.PaymentDays is < 0 or > 365) throw new RuleException("supplier_invalid");
        if (await db.Suppliers.AnyAsync(x => x.Id != s.Id && x.Code == code)) throw new RuleException("code_taken");
        if (!r.Active && await db.SupplierParts.AnyAsync(p => p.SupplierId == s.Id && p.Preferred)) throw new RuleException("supplier_in_plan");
        (s.Code, s.Name, s.City, s.Country, s.Email, s.Active, s.PaymentDays) = (code, r.Name.Trim(), r.City.Trim(), r.Country.Trim(), r.Email.Trim(), r.Active, r.PaymentDays);
    }

    internal static async Task FillRoute(SupplierRoute x, RouteInput r, ErpDb db)
    {
        if (new[] { r.TransitDays, r.CustomsDays, r.OriginCharges, r.FreightPerKg, r.ForwardingFee, r.InsurancePct, r.CustomsFeeTry }.Any(n => n < 0) || r.TransitDays > 365 || r.CustomsDays > 365) throw new RuleException("route_values");
        await OrderEndpoints.CheckCurrency(db, r.Currency);
        (x.Mode, x.Terms, x.TransitDays, x.CustomsDays, x.Currency) = (r.Mode, r.Terms, r.TransitDays, r.CustomsDays, r.Currency);
        (x.OriginCharges, x.FreightPerKg, x.ForwardingFee, x.InsurancePct, x.CustomsFeeTry) = (r.OriginCharges, r.FreightPerKg, r.ForwardingFee, r.InsurancePct, r.CustomsFeeTry);
    }

    /// <summary>Departments, facilities, production lines, shifts and days off.</summary>
    private static void Factory(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("").Requires(Permission.EditCalendar);
        async Task Department(Department d, DepartmentInput r, ErpDb db)
        {
            await FillDepartment(d, r, db);
            if (d.Id == 0) db.Add(d);
            await db.SaveChangesAsync();
        }
        g.MapPost("/departments", (DepartmentInput r, ErpDb db) => Department(new Department { Code = "", Name = "", NameEn = "" }, r, db));
        g.MapPut("/departments/{id:int}", async (int id, DepartmentInput r, ErpDb db) => await Department(await db.Departments.FindAsync(id) ?? throw new NotFoundException(), r, db));
        g.MapDelete("/departments/{id:int}", async (int id, ErpDb db) =>
        {
            var d = await db.Departments.FindAsync(id) ?? throw new NotFoundException();
            if (await InUse(id, db) || await db.Employees.AnyAsync(e => e.DepartmentId == id) || await db.CostEntries.AnyAsync(c => c.DepartmentId == id)) throw new RuleException("in_use");
            db.Remove(d);
            await db.SaveChangesAsync();
        });

        async Task Center(WorkCenterRow w, WorkCenterInput r, ErpDb db)
        {
            var code = Code(r.Code);
            if (code == "" || string.IsNullOrWhiteSpace(r.Name) || await db.Departments.FindAsync(r.DepartmentId) is not { } department) throw new RuleException("record_invalid");
            if (department.Type != DepartmentType.Production) throw new RuleException("department_production");
            if (await db.WorkCenters.AnyAsync(x => x.Id != w.Id && x.Code == code)) throw new RuleException("code_taken");
            (w.Code, w.Name, w.NameEn, w.DepartmentId) = (code, r.Name.Trim(), English(r.NameEn, r.Name), r.DepartmentId);
            if (w.Id == 0) db.Add(w);
            await db.SaveChangesAsync();
        }
        g.MapPost("/work-centers", (WorkCenterInput r, ErpDb db) => Center(new WorkCenterRow { Code = "", Name = "", NameEn = "" }, r, db));
        g.MapPut("/work-centers/{id:int}", async (int id, WorkCenterInput r, ErpDb db) => await Center(await db.WorkCenters.FindAsync(id) ?? throw new NotFoundException(), r, db));

        async Task Line(ProductionLine l, LineInput r, ErpDb db)
        {
            var code = Code(r.Code);
            var shifts = await db.Shifts.Where(s => r.ShiftIds.Contains(s.Id)).ToListAsync();
            if (code == "" || string.IsNullOrWhiteSpace(r.Name) || r.Stations is <= 0 or > 100 || !await db.WorkCenters.AnyAsync(w => w.Id == r.WorkCenterId)) throw new RuleException("record_invalid");
            if (shifts.Count == 0 || shifts.Count != r.ShiftIds.Distinct().Count()) throw new RuleException("line_shifts");
            CheckOverlap(shifts);
            if (await db.Lines.AnyAsync(x => x.Id != l.Id && x.Code == code)) throw new RuleException("code_taken");
            if (l.Id != 0 && l.WorkCenterId != r.WorkCenterId && await db.JobSteps.AnyAsync(s => s.LineId == l.Id && s.DoneOn == null && s.Job!.Status == JobStatus.Released)) throw new RuleException("line_has_jobs");
            await using var tx = await db.Database.BeginTransactionAsync();
            (l.Code, l.Name, l.NameEn, l.WorkCenterId, l.Stations, l.Active) = (code, r.Name.Trim(), English(r.NameEn, r.Name), r.WorkCenterId, r.Stations, r.Active);
            l.Shifts.RemoveAll(x => !r.ShiftIds.Contains(x.ShiftId));
            foreach (var s in shifts.Where(s => l.Shifts.All(x => x.ShiftId != s.Id))) l.Shifts.Add(new LineShift { ShiftId = s.Id });
            if (l.Id == 0) db.Add(l);
            await db.SaveChangesAsync();
            await CheckLines(db);
            await tx.CommitAsync();
        }
        g.MapPost("/lines", (LineInput r, ErpDb db) => Line(new ProductionLine { Code = "", Name = "", NameEn = "" }, r, db));
        g.MapPut("/lines/{id:int}", async (int id, LineInput r, ErpDb db) => await Line(await db.Lines.Include(l => l.Shifts).SingleOrDefaultAsync(l => l.Id == id) ?? throw new NotFoundException(), r, db));

        // A day on which one line does something else than the factory calendar says. Zero hours closes it.
        g.MapPut("/lines/{id:int}/days", async (int id, LineDayInput r, ErpDb db, PlanningService planning) =>
        {
            var line = await db.Lines.FindAsync(id) ?? throw new NotFoundException();
            if (r.Date < planning.Today || r.Hours < 0 || r.Hours > 24 * line.Stations) throw new RuleException("line_day_invalid");
            var day = await db.Set<LineDay>().FindAsync(id, r.Date);
            if (day is null) db.Add(day = new LineDay { LineId = id, Date = r.Date });
            (day.Hours, day.Note) = (r.Hours, r.Note.Trim());
            await db.SaveChangesAsync();
        });
        g.MapDelete("/lines/{id:int}/days/{date}", async (int id, DateOnly date, ErpDb db) =>
        {
            db.Remove(await db.Set<LineDay>().FindAsync(id, date) ?? throw new NotFoundException());
            await db.SaveChangesAsync();
        });

        async Task Shift(Shift s, ShiftInput r, ErpDb db)
        {
            if (string.IsNullOrWhiteSpace(r.Name) || r.BreakMinutes < 0 || r.ExtraPayPct is < 0 or > 500) throw new RuleException("record_invalid");
            await using var tx = await db.Database.BeginTransactionAsync();
            (s.Name, s.NameEn, s.Start, s.End, s.BreakMinutes, s.ExtraPayPct, s.Active) = (r.Name.Trim(), English(r.NameEn, r.Name), r.Start, r.End, r.BreakMinutes, r.ExtraPayPct, r.Active);
            if (s.Hours <= 0) throw new RuleException("shift_hours");
            if (s.Id == 0) db.Add(s);
            else
            {
                var lines = await db.Lines.Include(l => l.Shifts).ThenInclude(x => x.Shift).Where(l => l.Shifts.Any(x => x.ShiftId == s.Id)).ToListAsync();
                if (!s.Active && lines.Count > 0) throw new RuleException("in_use");
                foreach (var l in lines) CheckOverlap(l.Shifts.Select(x => x.Shift!).ToList());
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        g.MapPost("/shifts", (ShiftInput r, ErpDb db) => Shift(new Shift { Name = "", NameEn = "" }, r, db));
        g.MapPut("/shifts/{id:int}", async (int id, ShiftInput r, ErpDb db) => await Shift(await db.Shifts.FindAsync(id) ?? throw new NotFoundException(), r, db));

        g.MapPost("/calendar/holidays", async (HolidayInput r, ErpDb db) =>
        {
            if (string.IsNullOrWhiteSpace(r.Name)) throw new RuleException("record_invalid");
            if (await db.Holidays.AnyAsync(h => h.Date == r.Date)) throw new RuleException("holiday_exists");
            db.Add(new Holiday { Date = r.Date, Name = r.Name.Trim() });
            await db.SaveChangesAsync();
        });
        g.MapDelete("/calendar/holidays/{date}", async (DateOnly date, ErpDb db) =>
        {
            db.Remove(await db.Holidays.FindAsync(date) ?? throw new NotFoundException());
            await db.SaveChangesAsync();
        });
    }

    internal static async Task FillDepartment(Department d, DepartmentInput r, ErpDb db)
    {
        var code = Code(r.Code);
        if (code == "" || string.IsNullOrWhiteSpace(r.Name)) throw new RuleException("record_invalid");
        if (await db.Departments.AnyAsync(x => x.Id != d.Id && x.Code == code)) throw new RuleException("code_taken");
        var type = r.Type ?? d.Type;
        if (d.Id != 0 && type != d.Type && await InUse(d.Id, db)) throw new RuleException("department_type");
        (d.Code, d.Name, d.NameEn, d.Type) = (code, r.Name.Trim(), English(r.NameEn, r.Name), type);
    }

    /// <summary>Something depends on what kind of department it is.</summary>
    private static async Task<bool> InUse(int id, ErpDb db) => await db.WorkCenters.AnyAsync(w => w.DepartmentId == id) || await db.Items.AnyAsync(i => i.DepartmentId == id)
        || await db.CostShares.AnyAsync(s => s.FromDepartmentId == id || s.ToDepartmentId == id) || await db.OverheadRates.AnyAsync(r => r.DepartmentId == id);

    /// <summary>Employees, wages, hourly rates, exchange rates and company details.</summary>
    private static void Money(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("").Requires(Permission.ManageRates);
        async Task<object> Employee(Employee e, EmployeeInput r, ErpDb db, PlanningService planning)
        {
            var code = Code(r.Code);
            if (code == "" || string.IsNullOrWhiteSpace(r.Name) || !await db.Departments.AnyAsync(d => d.Id == r.DepartmentId)) throw new RuleException("record_invalid");
            if (await db.Employees.AnyAsync(x => x.Id != e.Id && x.Code == code)) throw new RuleException("code_taken");
            e.LeftOn = r.Active ? null : e.Active ? planning.Today : e.LeftOn;
            (e.Code, e.Name, e.DepartmentId, e.Active) = (code, r.Name.Trim(), r.DepartmentId, r.Active);
            if (e.Id == 0) db.Add(e);
            await db.SaveChangesAsync();
            return new { e.Id };
        }
        g.MapPost("/employees", (EmployeeInput r, ErpDb db, PlanningService planning) => Employee(new Employee { Code = "", Name = "" }, r, db, planning));
        g.MapPut("/employees/{id:int}", async (int id, EmployeeInput r, ErpDb db, PlanningService planning) => await Employee(await db.Employees.FindAsync(id) ?? throw new NotFoundException(), r, db, planning));
        g.MapPost("/employees/{id:int}/pay", async (int id, PayInput r, ErpDb db) =>
        {
            if (!await db.Employees.AnyAsync(e => e.Id == id)) throw new NotFoundException();
            if (r.MonthlyCostTry <= 0 || r.WorkedHoursPerMonth is <= 0 or > 744) throw new RuleException("pay_invalid");
            Replace(await db.EmployeePay.Where(p => p.EmployeeId == id).ToListAsync(), r.ValidFrom, p => p.ValidFrom, p => p.ValidTo, (p, to) => p.ValidTo = to);
            db.Add(new EmployeePay { EmployeeId = id, MonthlyCostTry = r.MonthlyCostTry, WorkedHoursPerMonth = r.WorkedHoursPerMonth, ValidFrom = r.ValidFrom });
            await db.SaveChangesAsync();
        });

        app.MapGet("/employees/pay", async (ErpDb db, PlanningService planning) =>
        {
            var today = planning.Today;
            var month = new DateOnly(today.Year, today.Month, 1);
            return await db.Employees.OrderBy(e => e.Name).Select(e => new
            {
                e.Id, HoursThisMonth = db.TimeEntries.Where(t => t.EmployeeId == e.Id && t.Date >= month).Sum(t => t.Hours),
                Pay = db.EmployeePay.Where(p => p.EmployeeId == e.Id && p.ValidFrom <= today && (p.ValidTo == null || p.ValidTo > today))
                    .Select(p => new { p.MonthlyCostTry, p.WorkedHoursPerMonth, HourlyTry = p.MonthlyCostTry / p.WorkedHoursPerMonth, p.ValidFrom }).FirstOrDefault(),
            }).ToListAsync();
        }).Requires(Permission.ViewPay);

        app.MapGet("/rates", async (ErpDb db) => new
        {
            WorkCenters = await db.WorkCenterRates.OrderBy(r => r.WorkCenterId).ThenByDescending(r => r.ValidFrom).ThenByDescending(r => r.Id).ToListAsync(),
            Exchange = await db.ExchangeRates.OrderBy(r => r.Currency).ThenByDescending(r => r.ValidFrom).ThenByDescending(r => r.Id).ToListAsync(),
        }).Requires(Permission.ViewCosts);
        g.MapPost("/work-centers/{id:int}/rates", async (int id, HourlyRateInput r, ErpDb db) =>
        {
            if (!await db.WorkCenters.AnyAsync(w => w.Id == id)) throw new NotFoundException();
            if (r.LabourPerHourTry < 0 || r.MachinePerHourTry < 0) throw new RuleException("rate_invalid");
            Replace(await db.WorkCenterRates.Where(p => p.WorkCenterId == id).ToListAsync(), r.ValidFrom, p => p.ValidFrom, p => p.ValidTo, (p, to) => p.ValidTo = to);
            db.Add(new WorkCenterRateRow { WorkCenterId = id, LabourPerHourTry = r.LabourPerHourTry, MachinePerHourTry = r.MachinePerHourTry, ValidFrom = r.ValidFrom });
            await db.SaveChangesAsync();
        });
        g.MapPost("/exchange-rates", async (ExchangeRateInput r, ErpDb db) =>
        {
            var currency = Code(r.Currency);
            if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper) || currency == "TRY" || r.RateToTry <= 0) throw new RuleException("rate_invalid");
            Replace(await db.ExchangeRates.Where(p => p.Currency == currency).ToListAsync(), r.ValidFrom, p => p.ValidFrom, p => p.ValidTo, (p, to) => p.ValidTo = to);
            db.Add(new ExchangeRateRow { Currency = currency, RateToTry = r.RateToTry, ValidFrom = r.ValidFrom });
            await db.SaveChangesAsync();
        });

        app.MapGet("/company", async (ErpDb db) => await db.Settings.SingleAsync()).Requires(Permission.ManageCompany);
        app.MapPut("/company", async (CompanyInput r, ErpDb db) =>
        {
            var s = await db.Settings.SingleAsync();
            var series = new[] { r.InvoiceSeries, r.ArchiveSeries, r.DespatchSeries }.Select(Code).ToArray();
            if (string.IsNullOrWhiteSpace(r.CompanyName) || r.OverheadPct is < 0 or > 1000 || r.OvertimePct is < 0 or > 1000) throw new RuleException("record_invalid");
            if (!TaxNumbers.IsValid(r.TaxNumber.Trim())) throw new RuleException("tax_number_invalid");
            if (!EDocumentService.IsPostalCode(r.PostalCode.Trim())) throw new RuleException("postal_code_invalid");
            if (series.Any(x => x.Length != 3 || !x.All(char.IsAsciiLetterOrDigit)) || series.Distinct().Count() != 3) throw new RuleException("series_invalid");
            if (r.InvoiceProfile is not ("TEMELFATURA" or "TICARIFATURA")) throw new RuleException("record_invalid");
            (s.CompanyName, s.TaxNumber, s.TaxOffice, s.Street, s.District, s.City, s.PostalCode, s.Email) =
                (r.CompanyName.Trim(), r.TaxNumber.Trim(), r.TaxOffice.Trim(), r.Street.Trim(), r.District.Trim(), r.City.Trim(), r.PostalCode.Trim(), r.Email.Trim());
            if (r.ApprovalFromTry < 0 || r.ForecastLeadDays is < 0 or > 1000) throw new RuleException("record_invalid");
            (s.ApprovalFromTry, s.ForecastLeadDays) = (r.ApprovalFromTry, r.ForecastLeadDays);
            (s.OverheadPct, s.OvertimePct, s.InvoiceProfile, s.InvoiceSeries, s.ArchiveSeries, s.DespatchSeries) = (r.OverheadPct, r.OvertimePct, r.InvoiceProfile, series[0], series[1], series[2]);
            await db.SaveChangesAsync();
        }).Requires(Permission.ManageCompany);
    }

    /// <summary>A new value starts on a date and ends the one before it, so older costs stay as they were.</summary>
    public static void Replace<T>(List<T> rows, DateOnly from, Func<T, DateOnly> start, Func<T, DateOnly?> end, Action<T, DateOnly> close)
    {
        if (rows.Any(r => start(r) > from)) throw new RuleException("price_later_exists");
        foreach (var r in rows.Where(r => end(r) is null || end(r) > from)) close(r, from);
    }

    /// <summary>Planning needs somewhere to put every step, so the last working line of a place in use cannot be switched off.</summary>
    public static async Task CheckLines(ErpDb db)
    {
        var used = await db.RoutingSteps.Where(s => s.WorkCenterId != null).Select(s => s.WorkCenterId!.Value)
            .Union(db.JobSteps.Where(s => s.WorkCenterId != null && s.DoneOn == null && s.Job!.Status == JobStatus.Released).Select(s => s.WorkCenterId!.Value)).ToListAsync();
        var working = await db.Lines.Where(l => l.Active && l.Shifts.Any()).Select(l => l.WorkCenterId).Distinct().ToListAsync();
        if (used.Except(working).Any()) throw new RuleException("center_needs_line");
    }

    private static void CheckOverlap(List<Shift> shifts)
    {
        var minutes = new int[24 * 60];
        foreach (var s in shifts)
            for (var t = 0; t < (s.End - s.Start).TotalMinutes; t++)
                if (++minutes[((int)s.Start.ToTimeSpan().TotalMinutes + t) % minutes.Length] > 1) throw new RuleException("shifts_overlap");
    }

    internal static string Code(string s) => s.Trim().ToUpperInvariant();
    private static string English(string english, string name) => string.IsNullOrWhiteSpace(english) ? name.Trim() : english.Trim();
}
