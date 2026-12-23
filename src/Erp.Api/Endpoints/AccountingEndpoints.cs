using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record BooksStart(DateOnly Date);
/// <param name="Sources">Empty for everything that is ready.</param>
public record PostInput(List<string> Sources);
public record BillAccount(int? AccountId);
public record AccountInput(string Code, string Name, string NameEn, bool Active);
/// <param name="CurrencyAmount">Only for a line in another currency, such as a bank account in euro.</param>
public record EntryLineInput(int AccountId, decimal Debit, decimal Credit, string Currency, decimal CurrencyAmount);
public record EntryInput(DateOnly Date, string Text, List<EntryLineInput> Lines);

/// <summary>The general ledger on the Turkish uniform chart of accounts.</summary>
public static partial class AccountingEndpoints
{
    public static void MapAccounting(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/accounting").Requires(Permission.ManageAccounting);

        g.MapGet("", async (ErpDb db, LedgerService ledger) =>
        {
            var settings = await ledger.Settings();
            return new
            {
                settings.BooksStart, settings.BooksClosedUntil, Accounts = await db.LedgerAccounts.OrderBy(a => a.Code).ToListAsync(),
                Proposals = (await ledger.Proposals()).Select(p => new
                {
                    p.Source, Kind = p.Entry?.Kind ?? p.Replaces!.Kind, Date = p.Entry?.Date ?? p.Replaces!.DocumentDate, Text = p.Entry?.Text ?? p.Replaces!.Text, p.Entry?.Problem, p.Entry?.BillId, Lines = p.Entry?.Lines ?? [], Replaces = p.Replaces?.Number,
                }),
            };
        });

        g.MapPut("/start", async (BooksStart r, ErpDb db, PlanningService planning, LedgerService ledger) =>
        {
            if (r.Date.Day != 1 || r.Date > planning.Today) throw new RuleException("books_start");
            if (await db.JournalEntries.AnyAsync()) throw new RuleException("books_started");
            (await ledger.Settings()).BooksStart = r.Date;
            await db.SaveChangesAsync();
        });
        g.MapPost("/post", async (PostInput r, ErpDb db, LedgerService ledger, ClaimsPrincipal user) => await Locked(db, async () => new { Count = await ledger.Post(r.Sources.Count == 0 ? null : r.Sources.ToHashSet(), null, user.DisplayName()) }));
        g.MapPut("/bills/{id:int}/account", async (int id, BillAccount r, ErpDb db) => await Locked(db, async () =>
        {
            var bill = await db.Bills.FindAsync(id) ?? throw new NotFoundException();
            if (r.AccountId is not null && (await db.LedgerAccounts.FindAsync(r.AccountId) is not { Active: true } a || OnlyFromMoney(a.Code))) throw new RuleException("account_invalid");
            bill.AccountId = r.AccountId;
            return await db.SaveChangesAsync();
        }));

        g.MapGet("/close", async (LedgerService ledger) => await ledger.Closing());
        g.MapPost("/close", async (ErpDb db, LedgerService ledger, ClaimsPrincipal user) => await Locked(db, async () => { await ledger.Close(user.DisplayName()); return true; }));
        g.MapPost("/reopen", async (ErpDb db, LedgerService ledger, ClaimsPrincipal user) => await Locked(db, async () => { await ledger.Reopen(user.DisplayName()); return true; }));

        g.MapPost("/accounts", async (AccountInput r, ErpDb db) =>
        {
            var account = new LedgerAccount { Code = r.Code.Trim(), Name = "", NameEn = "" };
            // The main accounts are fixed by law, so our own ones hang below them.
            if (!AccountCode().IsMatch(account.Code) || !await db.LedgerAccounts.AnyAsync(a => a.Code == account.Code.Substring(0, 3)) && account.Code.Length > 3) throw new RuleException("account_code");
            if (await db.LedgerAccounts.AnyAsync(a => a.Code == account.Code)) throw new RuleException("account_taken");
            Fill(account, r);
            db.Add(account);
            await db.SaveChangesAsync();
        });
        g.MapPut("/accounts/{id:int}", async (int id, AccountInput r, ErpDb db) =>
        {
            Fill(await db.LedgerAccounts.FindAsync(id) ?? throw new NotFoundException(), r);
            await db.SaveChangesAsync();
        });

        g.MapPost("/entries", async (EntryInput r, ErpDb db, LedgerService ledger, PlanningService planning, ClaimsPrincipal user) => await Locked(db, async () =>
        {
            var settings = await ledger.Settings();
            if (settings.BooksStart is not { } start) throw new RuleException("books_not_started");
            if (r.Date < start || r.Date <= settings.BooksClosedUntil || r.Date > planning.Today) throw new RuleException("entry_date");
            var accounts = await db.LedgerAccounts.Where(a => a.Active).ToDictionaryAsync(a => a.Id, a => a.Code);
            var lines = new List<Posting>();
            foreach (var l in r.Lines)
            {
                if (!accounts.TryGetValue(l.AccountId, out var code) || l.Debit < 0 || l.Credit < 0 || l.Debit > 0 == l.Credit > 0 || decimal.Round(l.Debit, 2) != l.Debit || decimal.Round(l.Credit, 2) != l.Credit) throw new RuleException("entry_lines");
                // What customers and suppliers owe is entered once, on the money screen, so that both always agree.
                if (OnlyFromMoney(code)) throw new RuleException("entry_party", code);
                await OrderEndpoints.CheckCurrency(db, l.Currency);
                if (l.Currency != "TRY" && l.CurrencyAmount <= 0) throw new RuleException("entry_currency", code);
                lines.Add(new(code, l.Debit - l.Credit, l.Currency, l.Currency == "TRY" ? 0 : l.Debit > 0 ? l.CurrencyAmount : -l.CurrencyAmount));
            }
            if (lines.Count < 2 || lines.Sum(l => l.Amount) != 0) throw new RuleException("entry_balance");
            if (string.IsNullOrWhiteSpace(r.Text)) throw new RuleException("entry_text");
            var entry = await ledger.Add(EntryKind.Manual, "", r.Date, r.Date, r.Text.Trim(), lines, user.DisplayName());
            await db.SaveChangesAsync();
            return new { entry.Id, entry.Number };
        }));
        g.MapPost("/entries/{id:int}/reverse", async (int id, ErpDb db, LedgerService ledger, ClaimsPrincipal user) => await Locked(db, async () =>
        {
            // The others follow their document: cancel that, and the correction is proposed.
            var entry = await ledger.Live().Include(e => e.Lines).ThenInclude(l => l.Account).SingleOrDefaultAsync(e => e.Id == id && e.Kind == EntryKind.Manual) ?? throw new RuleException("entry_reverse");
            await ledger.Reverse(entry, (await ledger.Settings()).BooksClosedUntil, user.DisplayName());
            return await db.SaveChangesAsync();
        }));

        g.MapGet("/entries", async (DateOnly from, DateOnly to, ErpDb db, LedgerService ledger) =>
        {
            var live = await ledger.Live().Where(e => e.Kind == EntryKind.Manual).Select(e => e.Id).ToListAsync();
            return (await Journal(db, from, to)).Select(e => new
            {
                e.Id, e.Number, e.Date, e.DocumentDate, e.Kind, e.Text, e.CreatedBy, CanReverse = live.Contains(e.Id),
                Lines = e.Lines.OrderBy(l => l.Id).Select(l => new { l.AccountId, l.Amount, l.Currency, l.CurrencyAmount, l.CustomerId, l.SupplierId }),
            });
        });
        // Every report comes from this: what stood on each account before, and what moved.
        g.MapGet("/balances", async (DateOnly from, DateOnly to, ErpDb db) => await Balances(db, from, to));

        g.MapGet("/journal.csv", async (DateOnly from, DateOnly to, string? lang, ErpDb db) =>
        {
            var parties = await Parties(db);
            return Csv($"journal-{from:yyyy-MM-dd}-{to:yyyy-MM-dd}", lang, lang == "en" ? ["Date", "Entry", "Document date", "Text", "Account", "Account name", "Customer or supplier", "Debit TRY", "Credit TRY", "Currency", "Amount in currency"]
                : ["Tarih", "Fiş", "Belge tarihi", "Açıklama", "Hesap", "Hesap adı", "Müşteri veya tedarikçi", "Borç TRY", "Alacak TRY", "Döviz", "Döviz tutarı"],
                (await Journal(db, from, to)).SelectMany(e => e.Lines.OrderBy(l => l.Id).Select(l => new object?[]
                {
                    e.Date, e.Number, e.DocumentDate, e.Text, l.Account!.Code, lang == "en" ? l.Account.NameEn : l.Account.Name, parties.GetValueOrDefault((l.CustomerId, l.SupplierId)), Math.Max(l.Amount, 0), Math.Max(-l.Amount, 0), l.Currency, l.Currency == "TRY" ? null : l.CurrencyAmount,
                })));
        });
        g.MapGet("/balances.csv", async (DateOnly from, DateOnly to, string? lang, ErpDb db) =>
        {
            var accounts = await db.LedgerAccounts.ToDictionaryAsync(a => a.Id);
            return Csv($"mizan-{from:yyyy-MM-dd}-{to:yyyy-MM-dd}", lang, lang == "en" ? ["Account", "Name", "Opening", "Debit", "Credit", "Balance"] : ["Hesap", "Hesap adı", "Devir", "Borç", "Alacak", "Bakiye"],
                (await Balances(db, from, to)).Select(b => new object?[] { accounts[b.AccountId].Code, lang == "en" ? accounts[b.AccountId].NameEn : accounts[b.AccountId].Name, b.Opening, b.Debit, b.Credit, b.Opening + b.Debit - b.Credit }).OrderBy(r => (string)r[0]!));
        });
    }

    private sealed record Balance(int AccountId, decimal Opening, decimal Debit, decimal Credit);

    private static async Task<List<Balance>> Balances(ErpDb db, DateOnly from, DateOnly to) => (await db.JournalLines.Where(l => l.Entry!.Date <= to).GroupBy(l => l.AccountId).Select(x => new
    {
        x.Key, Opening = x.Sum(l => l.Entry!.Date < from ? l.Amount : 0), Debit = x.Sum(l => l.Entry!.Date >= from && l.Amount > 0 ? l.Amount : 0), Credit = x.Sum(l => l.Entry!.Date >= from && l.Amount < 0 ? -l.Amount : 0),
    }).ToListAsync()).Select(x => new Balance(x.Key, x.Opening, x.Debit, x.Credit)).ToList();

    private static Task<List<JournalEntry>> Journal(ErpDb db, DateOnly from, DateOnly to) =>
        db.JournalEntries.AsNoTracking().Include(e => e.Lines).ThenInclude(l => l.Account).Where(e => e.Date >= from && e.Date <= to).OrderBy(e => e.Date).ThenBy(e => e.Id).ToListAsync();

    private static async Task<Dictionary<(int?, int?), string>> Parties(ErpDb db) =>
        (await db.Customers.Select(c => new { c.Id, c.Name }).ToListAsync()).Select(c => (Key: ((int?)c.Id, (int?)null), c.Name)).Concat((await db.Suppliers.Select(s => new { s.Id, s.Name }).ToListAsync()).Select(s => (Key: ((int?)null, (int?)s.Id), s.Name))).ToDictionary(x => x.Key, x => x.Name);

    /// <summary>120 and 320, and the advances that are made from them.</summary>
    private static bool OnlyFromMoney(string code) => code[..3] is "120" or "320" or "340" or "159";

    [GeneratedRegex(@"^[1-7]\d{2}(\.\d{1,6})*$")]
    private static partial Regex AccountCode();

    private static void Fill(LedgerAccount a, AccountInput r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) throw new RuleException("account_invalid");
        (a.Name, a.NameEn, a.Active) = (r.Name.Trim(), string.IsNullOrWhiteSpace(r.NameEn) ? r.Name.Trim() : r.NameEn.Trim(), r.Active);
    }

    /// <summary>One at a time and together with money, so that no entry is made twice.</summary>
    private static async Task<T> Locked<T>(ErpDb db, Func<Task<T>> action)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.LockMoney();
        var result = await action();
        await tx.CommitAsync();
        return result;
    }

    /// <summary>For Excel. Turkish Excel wants a semicolon between the fields and a comma in the numbers.</summary>
    private static IResult Csv(string name, string? lang, string[] head, IEnumerable<object?[]> rows)
    {
        var culture = CultureInfo.GetCultureInfo(lang == "en" ? "en-GB" : "tr-TR");
        var separator = lang == "en" ? ',' : ';';
        // A name that starts like a formula must stay a name.
        string Cell(object? v) => v switch { null => "", decimal d => d.ToString("0.00", culture), DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), _ => Quote(v.ToString()!) };
        string Quote(string s) => $"\"{(s.Length > 0 && "=+-@\t\r".Contains(s[0]) ? "'" : "")}{s.Replace("\"", "\"\"")}\"";
        var text = new StringBuilder().AppendJoin(separator, head.Select(Quote)).Append("\r\n");
        foreach (var r in rows) text.AppendJoin(separator, r.Select(Cell)).Append("\r\n");
        return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray(), "text/csv", name + ".csv");
    }
}
