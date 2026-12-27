using System.Globalization;
using System.IO.Compression;
using ClosedXML.Excel;

namespace Erp.Api;

/// <param name="Row">Empty when the problem is about the whole sheet or file.</param>
public record ImportProblem(string? Sheet, int? Row, string? Column, string Code, string? About);

/// <summary>A problem with one cell. The column is its key.</summary>
public sealed class CellException(string column, string code, string? about = null) : Exception(code)
{
    public string Column => column;
    public string? About => about;
}

/// <summary>One filled row. An empty cell gives the fallback, which for an existing record is its present value.</summary>
public sealed class ExcelRow(ExcelSheet sheet, int number, Dictionary<string, object> values)
{
    public int Number => number;
    public bool Has(string key) => values.ContainsKey(key);
    public string Text(string key, string fallback = "") => values.TryGetValue(key, out var v) ? (string)v : fallback;
    public string Code(string key) => Endpoints.RecordEndpoints.Code(Text(key));
    public decimal Amount(string key, decimal fallback = 0) => values.TryGetValue(key, out var v) ? (decimal)v : fallback;
    public int Whole(string key, int fallback = 0)
    {
        var n = Amount(key, fallback);
        return n % 1 == 0 && Math.Abs(n) <= 100000 ? (int)n : throw new CellException(key, "import_whole");
    }
    public DateOnly? Date(string key) => values.TryGetValue(key, out var v) ? (DateOnly)v : null;
    public bool Yes(string key, bool fallback = false) => values.TryGetValue(key, out var v) ? (string)v == "yes" : fallback;
    public T Choice<T>(string key, T fallback) where T : struct, Enum => values.TryGetValue(key, out var v) ? Enum.Parse<T>((string)v) : fallback;

    /// <summary>For a new record.</summary>
    public void NeedsRequired(params string[] except)
    {
        if (sheet.Columns.FirstOrDefault(c => c.Required && !Has(c.Key) && !except.Contains(c.Key)) is { } missing) throw new CellException(missing.Key, "import_required");
    }
}

/// <summary>Turns a workbook into rows with checked values. Knows nothing about the database.</summary>
public sealed class ExcelReader
{
    private const int MostRows = 50000;
    private const long MostUnpacked = 300L * 1024 * 1024;
    private const decimal Biggest = 1_000_000_000_000;
    private static readonly string[] DateFormats = ["d.M.yyyy", "d/M/yyyy", "yyyy-M-d"];

    public Dictionary<string, List<ExcelRow>> Rows { get; } = [];
    /// <summary>Codes of rows that could not be read, so that other rows are not blamed for pointing at them.</summary>
    public Dictionary<string, HashSet<string>> Unread { get; } = [];
    public List<ImportProblem> Problems { get; } = [];
    /// <summary>Sheets and columns we do not know.</summary>
    public List<string> Ignored { get; } = [];

    public ExcelReader(byte[] file)
    {
        using var book = Open(file);
        foreach (var page in book.Worksheets)
        {
            var name = ExcelSheets.Plain(page.Name);
            if (name is "aciklama" or "readme") continue;
            if (ExcelSheets.All.FirstOrDefault(s => ExcelSheets.Plain(s.Tr) == name || ExcelSheets.Plain(s.En) == name) is not { } sheet) Ignored.Add(page.Name);
            else if (!Rows.ContainsKey(sheet.Key)) Read(page, sheet);
        }
        if (Rows.Count == 0) throw new RuleException("import_no_sheets");
        if (Rows.Values.Sum(r => r.Count) > MostRows) throw new RuleException("import_too_big");
    }

    private static XLWorkbook Open(byte[] file)
    {
        try
        {
            // A small file can unpack to something enormous.
            using (var zip = new ZipArchive(new MemoryStream(file)))
                if (zip.Entries.Sum(e => e.Length) > MostUnpacked) throw new RuleException("import_too_big");
            return new XLWorkbook(new MemoryStream(file));
        }
        catch (Exception e) when (e is not (RuleException or OutOfMemoryException)) { throw new RuleException("import_not_excel"); }
    }

    private void Read(IXLWorksheet page, ExcelSheet sheet)
    {
        var rows = Rows[sheet.Key] = [];
        var unread = Unread[sheet.Key] = [];
        // The titles may have a heading above them.
        var (titles, columns) = page.RowsUsed().Take(10).Select(r => (Row: r, Columns: Columns(r, sheet))).FirstOrDefault(x => sheet.Columns.Where(c => c.IsKey).All(c => x.Columns.ContainsValue(c)));
        if (titles is null)
        {
            if (page.RowsUsed().Any()) Problems.Add(new(sheet.Key, null, sheet.Columns[0].Key, "import_column_missing", null));
            return;
        }
        Ignored.AddRange(titles.CellsUsed().Where(c => !columns.ContainsKey(c.Address.ColumnNumber)).Select(c => $"{page.Name}: {Raw(c)}"));
        foreach (var row in page.RowsUsed().Where(r => r.RowNumber() > titles.RowNumber()))
        {
            var values = new Dictionary<string, object>();
            var good = true;
            foreach (var (at, column) in columns)
            {
                try { if (Value(row.Cell(at), column) is { } v) values[column.Key] = v; }
                catch (CellException e) { good = false; Problems.Add(new(sheet.Key, row.RowNumber(), e.Column, e.Message, e.About)); }
            }
            if (good && values.Count == 0) continue;
            foreach (var key in sheet.Columns.Where(c => c.IsKey && !values.ContainsKey(c.Key) && good)) { good = false; Problems.Add(new(sheet.Key, row.RowNumber(), key.Key, "import_required", null)); }
            var read = new ExcelRow(sheet, row.RowNumber(), values);
            if (good) rows.Add(read);
            else unread.Add(read.Code(sheet.Columns[0].Key));
        }
    }

    private static Dictionary<int, ExcelColumn> Columns(IXLRow row, ExcelSheet sheet)
    {
        var found = new Dictionary<int, ExcelColumn>();
        foreach (var cell in row.CellsUsed())
        {
            var title = ExcelSheets.Plain(Raw(cell));
            if (sheet.Columns.FirstOrDefault(c => ExcelSheets.Plain(c.Tr) == title || ExcelSheets.Plain(c.En) == title) is { } column && !found.ContainsValue(column)) found[cell.Address.ColumnNumber] = column;
        }
        return found;
    }

    /// <summary>Formulas give the result Excel saved. We never calculate them ourselves.</summary>
    private static XLCellValue Saved(IXLCell cell) => cell.HasFormula ? cell.CachedValue : cell.Value;
    private static string Raw(IXLCell cell) => Saved(cell).ToString(CultureInfo.InvariantCulture).Trim();

    private static object? Value(IXLCell cell, ExcelColumn column)
    {
        var value = Saved(cell);
        // Some programs write formulas without their result. Reading that as empty would hide it.
        if (cell.HasFormula && value.IsBlank) throw new CellException(column.Key, "import_formula");
        if (value.IsError) throw new CellException(column.Key, "import_cell_error", Raw(cell));
        var text = Raw(cell);
        if (text == "") return null;
        CellException Wrong(string code) => new(column.Key, code, text.Length > 60 ? text[..60] + "…" : text);
        switch (column.Kind)
        {
            case ExcelKind.Text:
                if (value.IsDateTime || value.IsTimeSpan) throw Wrong("import_became_date"); // Excel turns a code such as 1-2 into a date
                if (text.Length > 200) throw Wrong("import_text_long");
                return value.IsNumber && Math.Abs(value.GetNumber()) < (double)Biggest * 1000 ? ((decimal)value.GetNumber()).ToString("0.######", CultureInfo.InvariantCulture) : text;
            case ExcelKind.Number:
                var number = value.IsNumber ? Math.Abs(value.GetNumber()) < (double)Biggest ? (decimal)value.GetNumber() : throw Wrong("import_number") : value.IsText ? Typed(text) ?? throw Wrong("import_number") : throw Wrong("import_number");
                var kept = Math.Round(number, 4, MidpointRounding.AwayFromZero); // what the database keeps
                return kept == 0 && number != 0 || Math.Abs(kept) >= Biggest ? throw Wrong("import_number") : kept;
            case ExcelKind.Date:
                if (value.IsDateTime) return DateOnly.FromDateTime(value.GetDateTime());
                return value.IsText && DateOnly.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : throw Wrong("import_date");
            default:
                var plain = ExcelSheets.Plain(text);
                foreach (var w in ExcelSheets.Words.Where(w => w.Kind == column.Kind))
                    if (new[] { w.Tr, w.En }.Concat(w.Also).Any(x => ExcelSheets.Plain(x) == plain)) return w.Value;
                throw Wrong("import_choice");
        }
    }

    /// <summary>A number stored as text. "1.250" can be a thousand or one and a quarter, so it is refused instead of guessed.</summary>
    public static decimal? Typed(string text)
    {
        var s = text.Replace(" ", "").Replace("\u00a0", "");
        var (dot, comma) = (s.LastIndexOf('.'), s.LastIndexOf(','));
        var point = Math.Max(dot, comma);
        if (point >= 0)
        {
            var mark = s[point];
            var whole = s[..point];
            var both = dot >= 0 && comma >= 0;
            if (whole.Contains(mark)) return null;
            if (!both && s.Length - point - 1 == 3 && whole.TrimStart('-').TrimStart('0') != "") return null;
            if (both)
            {
                var groups = whole.TrimStart('-').Split(mark == ',' ? '.' : ',');
                if (groups[0].Length is < 1 or > 3 || groups.Skip(1).Any(g => g.Length != 3)) return null;
            }
            s = whole.Replace(".", "").Replace(",", "") + "." + s[(point + 1)..];
        }
        return decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : null;
    }
}
