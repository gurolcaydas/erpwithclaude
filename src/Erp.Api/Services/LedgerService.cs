using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <summary>What the ledger should hold for one document.</summary>
/// <param name="Problem">Why it cannot be entered yet.</param>
public record Expected(string Source, EntryKind Kind, DateOnly Date, string Text, IReadOnlyList<Posting> Lines, string? Problem = null, int? BillId = null);

/// <param name="Entry">Null when the document was cancelled and only the old entry has to go.</param>
/// <param name="Replaces">The entry that no longer fits the document.</param>
public record Proposal(string Source, Expected? Entry, JournalEntry? Replaces);

public record ClosingPreview(DateOnly Month, DateOnly End, IReadOnlyList<ClosingEntry> Entries, IReadOnlyList<string> MissingCosts, IReadOnlyList<string> Unbilled, bool NoWages, string? Blocked);

/// <summary>
/// Keeps the ledger in step with invoices, bills and payments. It compares what should be there with what is, so a cancelled or changed document shows up by itself.
/// Finance looks at each entry before it is made.
/// </summary>
public class LedgerService(ErpDb db, PlanningService planning, MoneyService money)
{
    private const string OpeningSource = "Opening";

    public Task<Settings> Settings() => db.Settings.SingleAsync();

    public async Task<List<Proposal>> Proposals()
    {
        if ((await Settings()).BooksStart is not { } start) return [];
        var all = await Documents();
        var live = await Live().Include(e => e.Lines).ThenInclude(l => l.Account).Where(e => e.Kind == EntryKind.Opening || e.Kind == EntryKind.Invoice || e.Kind == EntryKind.Bill || e.Kind == EntryKind.Payment || e.Kind == EntryKind.Conversion).AsNoTracking().ToListAsync();
        var posted = live.ToDictionary(e => e.Source);
        var expected = all.Where(d => d.Date >= start).Prepend(await Opening(all.Where(d => d.Date < start), start, posted.GetValueOrDefault(OpeningSource))).ToDictionary(d => d.Source);

        var result = new List<Proposal>();
        foreach (var d in expected.Values)
        {
            var old = posted.GetValueOrDefault(d.Source);
            if (old is not null && old.DocumentDate == d.Date && Same(d.Lines, Lines(old))) continue;
            if (old is null && d.Lines.Count == 0 && d.Problem is null) continue;
            result.Add(new(d.Source, d, old));
        }
        result.AddRange(posted.Values.Where(e => !expected.ContainsKey(e.Source)).Select(e => new Proposal(e.Source, null, e)));
        return result.OrderBy(p => p.Entry?.Date ?? p.Replaces!.DocumentDate).ThenBy(p => p.Source).ToList();
    }

    /// <summary>Makes the proposed entries. Those with a problem stay.</summary>
    /// <param name="sources">Null for all of them.</param>
    public async Task<int> Post(IReadOnlySet<string>? sources, DateOnly? until, string by)
    {
        var closed = (await Settings()).BooksClosedUntil;
        var ready = (await Proposals()).Where(p => p.Entry?.Problem is null && (sources is null || sources.Contains(p.Source)) && (until is null || (p.Entry?.Date ?? p.Replaces!.DocumentDate) <= until)).ToList();
        foreach (var p in ready)
        {
            if (p.Replaces is { } old) await Reverse(old, closed, by);
            if (p.Entry is { Lines.Count: > 0 } e) await Add(e.Kind, e.Source, e.Date, Open(e.Date, closed), e.Text, e.Lines, by);
        }
        await db.SaveChangesAsync();
        return ready.Count;
    }

    /// <summary>The entries that would close the next open month. Nothing is saved.</summary>
    public async Task<ClosingPreview?> Closing()
    {
        var settings = await Settings();
        if (settings.BooksStart is not { } start) return null;
        var month = settings.BooksClosedUntil?.AddDays(1) ?? start;
        var end = month.AddMonths(1).AddDays(-1);
        if (end >= planning.Today) return new(month, end, [], [], [], false, "month_open");
        if ((await Proposals()).Any(p => (p.Entry?.Date ?? p.Replaces!.DocumentDate) <= end)) return new(month, end, [], [], [], false, "proposals_open");
        var ledger = (await db.JournalLines.AsNoTracking().Include(l => l.Account).Where(l => l.Entry!.Date <= end).ToListAsync()).Select(Line).ToList();
        var rates = await RatesOn(end);
        if (ledger.FirstOrDefault(l => !rates.ContainsKey(l.Currency)) is not null) return new(month, end, [], [], [], false, "rate_missing");
        var (worth, missing) = await Worth(end);
        var unbilled = (await money.ToBill(await money.Load())).Select(b => b.Number).Distinct().ToList();
        var wages = await db.JournalLines.AnyAsync(l => l.Entry!.Date >= month && l.Entry.Date <= end && l.Account!.Code.StartsWith("720"));
        return new(month, end, MonthClosing.Entries(ledger, end, worth, rates), missing, unbilled, !wages, null);
    }

    public async Task Close(string by)
    {
        var preview = await Closing() ?? throw new RuleException("books_not_started");
        if (preview.Blocked is { } reason) throw new RuleException(reason);
        foreach (var e in preview.Entries) await Add(Enum.Parse<EntryKind>(e.Kind), $"Month/{preview.Month:yyyy-MM}/{e.Kind}", e.Date, e.Date, $"{preview.Month:yyyy-MM}", e.Lines, by);
        (await Settings()).BooksClosedUntil = preview.End;
        await db.SaveChangesAsync();
    }

    /// <summary>Takes the closing entries of the last closed month back, so that something can still be changed in it.</summary>
    public async Task Reopen(string by)
    {
        var settings = await Settings();
        if (settings.BooksClosedUntil is not { } end) throw new RuleException("books_nothing_closed");
        var month = new DateOnly(end.Year, end.Month, 1);
        var before = month > settings.BooksStart ? month.AddDays(-1) : (DateOnly?)null;
        var source = $"Month/{month:yyyy-MM}/";
        foreach (var e in await Live().Include(e => e.Lines).ThenInclude(l => l.Account).Where(e => e.Source.StartsWith(source)).OrderBy(e => e.Id).ToListAsync()) await Reverse(e, before, by);
        settings.BooksClosedUntil = before;
        await db.SaveChangesAsync();
    }

    /// <summary>Entries that were neither reversed nor are a reversal themselves.</summary>
    public IQueryable<JournalEntry> Live() => db.JournalEntries.Where(e => e.Kind != EntryKind.Reversal && !db.JournalEntries.Any(r => r.ReversesId == e.Id));

    public async Task Reverse(JournalEntry e, DateOnly? closed, string by) =>
        (await Add(EntryKind.Reversal, e.Source, e.DocumentDate, Open(e.Date, closed), e.Number, Lines(e).Select(MonthClosing.Negate).ToList(), by)).ReversesId = e.Id;

    public async Task<JournalEntry> Add(EntryKind kind, string source, DateOnly documentDate, DateOnly date, string text, IReadOnlyList<Posting> lines, string by)
    {
        var accounts = _accounts ??= await db.LedgerAccounts.ToDictionaryAsync(a => a.Code, a => a.Id);
        var entry = new JournalEntry
        {
            Number = await db.NextOfficialNumber("FIS", date.Year), Date = date, DocumentDate = documentDate, Kind = kind, Source = source, Text = text, CreatedBy = by, CreatedAt = planning.Now,
            Lines = lines.Select(l => new JournalLine { AccountId = accounts[l.Account], Amount = l.Amount, Currency = l.Currency, CurrencyAmount = l.CurrencyAmount, CustomerId = l.CustomerId, SupplierId = l.SupplierId }).ToList(),
        };
        db.Add(entry);
        return entry;
    }
    private Dictionary<string, int>? _accounts;

    public static DateOnly Open(DateOnly date, DateOnly? closed) => closed is { } c && date <= c ? c.AddDays(1) : date;

    private static Posting Line(JournalLine l) => new(l.Account!.Code, l.Amount, l.Currency, l.CurrencyAmount, l.CustomerId, l.SupplierId);
    private static List<Posting> Lines(JournalEntry e) => e.Lines.Select(Line).ToList();
    private static bool Same(IEnumerable<Posting> a, IEnumerable<Posting> b) => a.Order(Compare).SequenceEqual(b.Order(Compare));
    private static readonly Comparer<Posting> Compare = Comparer<Posting>.Create((x, y) =>
        (x.Account, x.Currency, x.CustomerId ?? 0, x.SupplierId ?? 0, x.Amount, x.CurrencyAmount).CompareTo((y.Account, y.Currency, y.CustomerId ?? 0, y.SupplierId ?? 0, y.Amount, y.CurrencyAmount)));

    private async Task<Dictionary<string, decimal>> RatesOn(DateOnly day) => Rates(await db.ExchangeRates.AsNoTracking().ToListAsync(), day);
    private static Dictionary<string, decimal> Rates(IEnumerable<ExchangeRateRow> rows, DateOnly day)
    {
        var rates = rows.Where(r => r.ValidFrom <= day && (r.ValidTo == null || r.ValidTo > day)).GroupBy(r => r.Currency).ToDictionary(g => g.Key, g => g.MaxBy(r => r.ValidFrom)!.RateToTry);
        rates["TRY"] = 1;
        return rates;
    }

    /// <summary>Customers and suppliers as they stood on the first day, and the stock. Bank, machines and loans are typed in by hand. The difference is capital.</summary>
    private async Task<Expected> Opening(IEnumerable<Expected> before, DateOnly start, JournalEntry? posted)
    {
        var day = start.AddDays(-1);
        var rates = await RatesOn(day);
        var parties = before.SelectMany(d => d.Lines).Where(l => l.Main is "120" or "320").GroupBy(l => (l.Account, l.Currency, l.CustomerId, l.SupplierId)).Select(g => (g.Key, Amount: g.Sum(l => l.Currency == "TRY" ? l.Amount : l.CurrencyAmount))).Where(x => x.Amount != 0).ToList();
        if (parties.Any(p => !rates.ContainsKey(p.Key.Currency))) return new(OpeningSource, EntryKind.Opening, start, "", [], "rate_missing");
        var lines = parties.Select(p => new Posting(p.Key.Account, Math.Round(p.Amount * rates[p.Key.Currency], 2), p.Key.Currency, p.Key.Currency == "TRY" ? 0 : p.Amount, p.Key.CustomerId, p.Key.SupplierId)).ToList();
        // A price corrected later must not change the opening stock again.
        if (posted is not null) lines.AddRange(Lines(posted).Where(l => l.Main is "150" or "151" or "152"));
        else
        {
            var worth = (await Worth(day)).Worth;
            lines.AddRange(new Posting[] { new("150", worth.Materials), new("151", worth.Unfinished), new("152", worth.Finished) }.Where(l => l.Amount != 0));
        }
        if (lines.Sum(l => l.Amount) is var sum && sum != 0) lines.Add(new("500", -sum));
        return new(OpeningSource, EntryKind.Opening, start, "", lines);
    }

    /// <summary>What was in the house at the end of that day, at the cost of that day. Goods on hold and unfinished jobs count too.</summary>
    private async Task<(StockWorth Worth, List<string> Missing)> Worth(DateOnly day)
    {
        var data = await planning.Load();
        var until = TimeZoneInfo.ConvertTimeToUtc(day.AddDays(1).ToDateTime(TimeOnly.MinValue), PlanningService.Istanbul);
        var stock = await db.StockMovements.Where(m => m.At < until).GroupBy(m => m.ItemId).Select(g => new { g.Key, Quantity = g.Sum(m => m.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Quantity);
        foreach (var i in await db.Inspections.Where(i => i.CreatedOn <= day && (i.DoneOn == null || i.DoneOn > day)).Select(i => new { i.ItemId, i.Quantity }).ToListAsync()) stock[i.ItemId] = stock.GetValueOrDefault(i.ItemId) + i.Quantity;
        var parts = data.BomLines.Select(l => l.ComponentId).ToHashSet();
        var costing = new Costing(data, day);
        var missing = new List<string>();
        var (materials, unfinished, finished) = (0m, 0m, 0m);
        foreach (var item in data.Items.Where(i => stock.GetValueOrDefault(i.Id) > 0))
        {
            try
            {
                var value = Math.Round(costing.Cost(item.Id, stock[item.Id]).Total, 2);
                if (item.Type == ItemType.Buy) materials += value;
                else if (parts.Contains(item.Id)) unfinished += value;
                else finished += value;
            }
            catch (MissingCostDataException) { missing.Add(item.Code); }
        }
        unfinished += Math.Round(await db.Jobs.Where(j => (j.CompletedOn == null || j.CompletedOn > day) && j.Status != JobStatus.Cancelled && db.StockMovements.Any(m => m.Reference == j.Number && m.Reason == "job_use" && m.At < until)).SumAsync(j => j.MaterialCostTry), 2);
        return (new(materials, unfinished, finished), missing);
    }

    /// <summary>The entry for every invoice, bill and payment there is.</summary>
    private async Task<List<Expected>> Documents()
    {
        var rows = await db.ExchangeRates.AsNoTracking().ToListAsync();
        decimal? Rate(string currency, DateOnly day) => Rates(rows, day).TryGetValue(currency, out var r) ? r : null;
        static decimal Round(decimal n) => Math.Round(n, 2, MidpointRounding.AwayFromZero);
        static Posting In(string account, decimal amount, string currency, decimal rate, int? customer = null, int? supplier = null) => new(account, Round(amount * rate), currency, currency == "TRY" ? 0 : amount, customer, supplier);
        var result = new List<Expected>();

        var invoices = await db.Invoices.AsNoTracking().Where(i => i.Status != EDocumentStatus.Cancelled && i.Status != EDocumentStatus.Rejected)
            .Select(i => new { i.Id, i.Number, i.OrderId, i.Order!.CustomerId, Customer = i.Order.Customer!.Name, i.IssuedAt, i.CancellationId, i.Kind, i.Currency, i.ExchangeRate, i.Net, i.Vat, i.Total }).ToListAsync();
        var dates = new Dictionary<(string, int), DateOnly>();
        var shares = new Dictionary<(string, int), decimal>();
        foreach (var i in invoices)
        {
            var date = dates[("Invoice", i.Id)] = DateOnly.FromDateTime(planning.Local(i.IssuedAt));
            shares[("Invoice", i.Id)] = i.Total == 0 ? 0 : i.Vat / i.Total;
            var rate = i.Currency == "TRY" ? 1 : i.ExchangeRate;
            var (net, vat) = (Round(i.Net * rate), Round(i.Vat * rate));
            result.Add(new($"Invoice/{i.Id}", EntryKind.Invoice, date, $"{i.Number} · {i.Customer}",
                Clean(new("120", net + vat, i.Currency, i.Currency == "TRY" ? 0 : i.Total, i.CustomerId), new(i.CancellationId is not null ? "602" : i.Kind == InvoiceKind.Export ? "601" : "600", -net), new("391", -vat))));
        }

        var codes = await db.LedgerAccounts.ToDictionaryAsync(a => a.Id, a => a.Code);
        foreach (var b in await db.Bills.AsNoTracking().Include(b => b.Customer).Include(b => b.Supplier).Where(b => b.CancelledOn == null).ToListAsync())
        {
            dates[("Bill", b.Id)] = b.Date;
            shares[("Bill", b.Id)] = b.Total == 0 ? 0 : b.Vat / b.Total;
            var text = $"{b.Number} · {b.Customer?.Name ?? b.Supplier!.Name}";
            var party = b.CustomerId is not null ? In("120", b.Total, b.Currency, Rate(b.Currency, b.Date) ?? 0, b.CustomerId) : In("320", -b.Total, b.Currency, Rate(b.Currency, b.Date) ?? 0, null, b.SupplierId);
            // Money a customer owed from before this software is capital of the first day.
            var account = b.AccountId is { } id ? codes[id] : b.CustomerId is not null ? "500" : b.PurchaseOrderId is not null ? "150" : b.SubcontractId is not null ? "730" : null;
            var vat = account is null || account.StartsWith('5') ? 0 : Round(b.Vat * (Rate(b.Currency, b.Date) ?? 0));
            var problem = Rate(b.Currency, b.Date) is null ? "rate_missing" : account is null ? "account_missing" : null;
            result.Add(new($"Bill/{b.Id}", EntryKind.Bill, b.Date, text, b.CustomerId is not null ? Clean(party, new(account!, -party.Amount + vat), new("391", -vat)) : account is null ? [party] : Clean(party, new(account, -party.Amount - vat), new("191", vat)), problem, b.Id));
        }

        var returns = await db.Returns.Where(r => r.PaymentId != null).Select(r => new { r.PaymentId, r.OrderId }).ToListAsync();
        foreach (var p in await db.Payments.AsNoTracking().Include(p => p.Uses).Include(p => p.Customer).Include(p => p.Supplier).Where(p => p.CancelledOn == null).ToListAsync())
        {
            var settles = MoneyService.Settles(p);
            var rate = Rate(p.Currency, p.Date);
            var text = $"{p.Number} · {p.Customer?.Name ?? p.Supplier!.Name}{(p.Reference == "" ? "" : $" · {p.Reference}")}";
            // A customer who pays lowers a claim (credit 120), a supplier who is paid lowers a debt (debit 320).
            var sign = p.Incoming ? -1 : 1;
            var party = In(p.CustomerId is not null ? "120" : "320", sign * p.Amount, p.Currency, rate ?? 0, p.CustomerId, p.SupplierId);
            var problem = rate is null ? "rate_missing" : null;
            List<Posting> other;
            if (p.Method == PaymentMethod.ReturnInvoice)
            {
                var order = returns.FirstOrDefault(r => r.PaymentId == p.Id)?.OrderId;
                var document = order is not null ? invoices.Where(i => i.OrderId == order && i.CancellationId == null).Select(i => ((string, int)?)("Invoice", i.Id)).FirstOrDefault() : p.Uses.OrderBy(u => u.Id).Select(u => ((string, int)?)MoneyService.Key(u)).FirstOrDefault();
                if (document is null || !shares.TryGetValue(document.Value, out var share)) (share, problem) = (0, problem ?? "return_vat");
                var vat = Round(-party.Amount * share);
                // KDV on goods a customer sends back is deductible; on goods we send back it is charged.
                other = p.CustomerId is not null ? [new("610", -party.Amount - vat), new("191", vat)] : [new("150", -party.Amount - vat), new("391", vat)];
            }
            else
            {
                var account = p.Method switch { PaymentMethod.Cash => "100", PaymentMethod.Transfer => "102", PaymentMethod.Card => p.Incoming ? "108" : "309", PaymentMethod.Cheque => p.Incoming ? "101" : "103", _ => "108" };
                other = [In(account, -sign * p.Amount, p.Currency, rate ?? 0)];
            }
            result.Add(new($"Payment/{p.Id}", EntryKind.Payment, p.Date, text, Clean([party, .. other]), problem));

            // Paid in another currency: the money leaves one account of the same customer or supplier and settles the other.
            foreach (var u in p.Uses.Where(u => dates.ContainsKey(MoneyService.Key(u))))
            {
                var key = MoneyService.Key(u);
                var currency = key.Kind == "Invoice" ? invoices.Single(i => i.Id == key.Id).Currency : await BillCurrency(key.Id);
                if (currency == p.Currency) continue;
                var value = p.Currency == "TRY" ? u.Taken : currency == "TRY" ? u.Amount : Round(u.Taken * (rate ?? 0));
                var date = dates[key] > p.Date ? dates[key] : p.Date;
                result.Add(new($"Use/{u.Id}", EntryKind.Conversion, date, text,
                    Clean(party with { Amount = -sign * value, CurrencyAmount = p.Currency == "TRY" ? 0 : -sign * u.Taken }, party with { Amount = sign * value, Currency = currency, CurrencyAmount = currency == "TRY" ? 0 : sign * u.Amount }), rate is null ? "rate_missing" : null));
            }
        }
        return result;

        static List<Posting> Clean(params IEnumerable<Posting> lines) => lines.Where(l => l.Amount != 0 || l.CurrencyAmount != 0).ToList();
    }

    private async Task<string> BillCurrency(int id) => (await db.Bills.FindAsync(id))!.Currency;
}
