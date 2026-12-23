using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Erp.Api;

/// <param name="RightAligned">Indexes of number columns.</param>
public sealed record DocTable(string? Title, string[] Headers, double[] WidthsCm, IReadOnlyList<string[]> Rows, int[] RightAligned);

/// <summary>A printable document, written once and rendered as PDF or Word.</summary>
public sealed record PrintDocument(
    string Company, string CompanyAddress, string Title, string Number,
    IReadOnlyList<(string Label, string Value)> Fields, IReadOnlyList<DocTable> Tables, string? Total, IReadOnlyList<string> Notes, string[] Signatures);

public static class Documents
{
    public const string WordType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    private sealed class Fonts : IFontResolver
    {
        public byte[] GetFont(string faceName) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "fonts", faceName + ".ttf"));
        public FontResolverInfo ResolveTypeface(string family, bool bold, bool italic) => new(bold ? "DejaVuSans-Bold" : "DejaVuSans", false, italic);
    }

    static Documents() => GlobalFontSettings.FontResolver = new Fonts(); // the server has no fonts of its own; this one covers Turkish

    /// <summary>Touching this class sets the fonts, which labels need too.</summary>
    public static void UseFonts() { }

    public static byte[] Pdf(PrintDocument d)
    {
        var doc = new Document();
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = "DejaVu Sans";
        normal.Font.Size = 9;
        var section = doc.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromCentimeter(2);
        section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromCentimeter(2);
        Text(section.AddParagraph(d.Company), 11, true);
        section.AddParagraph(d.CompanyAddress);
        var title = section.AddParagraph($"{d.Title}  {d.Number}");
        Text(title, 16, true);
        title.Format.SpaceBefore = 14;
        title.Format.SpaceAfter = 8;

        var fields = section.AddTable();
        fields.AddColumn(Unit.FromCentimeter(4.5));
        fields.AddColumn(Unit.FromCentimeter(12.5));
        foreach (var (label, value) in d.Fields)
        {
            var row = fields.AddRow();
            row.Cells[0].AddParagraph(label).Format.Font.Color = Colors.DimGray;
            row.Cells[1].AddParagraph(value);
        }
        foreach (var t in d.Tables)
        {
            var heading = section.AddParagraph(t.Title ?? "");
            Text(heading, 10, true);
            heading.Format.SpaceBefore = 12;
            heading.Format.SpaceAfter = 4;
            heading.Format.KeepWithNext = true;
            var table = section.AddTable();
            table.Borders.Bottom.Width = 0.5;
            table.Borders.Bottom.Color = Colors.LightGray;
            table.TopPadding = table.BottomPadding = 3;
            foreach (var width in t.WidthsCm) table.AddColumn(Unit.FromCentimeter(width));
            foreach (var index in t.RightAligned) table.Columns[index].Format.Alignment = ParagraphAlignment.Right;
            var header = table.AddRow();
            header.HeadingFormat = true;
            header.Format.Font.Bold = true;
            for (var i = 0; i < t.Headers.Length; i++) header.Cells[i].AddParagraph(t.Headers[i]);
            foreach (var r in t.Rows)
            {
                var row = table.AddRow();
                for (var i = 0; i < r.Length; i++) row.Cells[i].AddParagraph(r[i]);
            }
        }
        if (d.Total is not null)
        {
            var total = section.AddParagraph(d.Total);
            Text(total, 11, true);
            total.Format.Alignment = ParagraphAlignment.Right;
            total.Format.SpaceBefore = 8;
        }
        foreach (var note in d.Notes) section.AddParagraph(note).Format.SpaceBefore = 8;
        if (d.Signatures.Length > 0)
        {
            section.AddParagraph().Format.SpaceBefore = 30;
            var sign = section.AddTable();
            foreach (var _ in d.Signatures) sign.AddColumn(Unit.FromCentimeter(17.0 / d.Signatures.Length));
            var row = sign.AddRow();
            for (var i = 0; i < d.Signatures.Length; i++) row.Cells[i].AddParagraph(d.Signatures[i] + ": ____________");
        }
        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream, false);
        return stream.ToArray();

        static void Text(Paragraph p, double size, bool bold)
        {
            p.Format.Font.Size = size;
            p.Format.Font.Bold = bold;
        }
    }

    public static byte[] Word(PrintDocument d)
    {
        using var stream = new MemoryStream();
        using (var file = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var body = new W.Body();
            file.AddMainDocumentPart().Document = new W.Document(body);
            body.Append(P(d.Company, 22, true), P(d.CompanyAddress), P(""), P($"{d.Title}  {d.Number}", 32, true));
            body.Append(Table([4.5, 12.5], d.Fields.Select(f => new[] { f.Label, f.Value }), [], false));
            foreach (var t in d.Tables)
            {
                body.Append(P(""), P(t.Title ?? "", 20, true));
                body.Append(Table(t.WidthsCm, t.Rows.Prepend(t.Headers), t.RightAligned, true));
            }
            if (d.Total is not null) body.Append(P(""), P(d.Total, 22, true, true));
            foreach (var note in d.Notes) body.Append(P(""), P(note));
            if (d.Signatures.Length > 0) body.Append(P(""), P(""), P(string.Join("     ", d.Signatures.Select(s => s + ": ____________"))));
            body.Append(new W.SectionProperties(new W.PageSize { Width = 11906, Height = 16838 }, new W.PageMargin { Left = 1134, Right = 1134, Top = 1134, Bottom = 1134 }));
        }
        return stream.ToArray();

        static W.Paragraph P(string text, int halfPoints = 18, bool bold = false, bool right = false)
        {
            var run = new W.RunProperties(new W.RunFonts { Ascii = "Calibri", HighAnsi = "Calibri" });
            if (bold) run.Append(new W.Bold());
            run.Append(new W.FontSize { Val = halfPoints.ToString() });
            var p = new W.Paragraph();
            if (right) p.Append(new W.ParagraphProperties(new W.Justification { Val = W.JustificationValues.Right }));
            p.Append(new W.Run(run, new W.Text(text) { Space = SpaceProcessingModeValues.Preserve }));
            return p;
        }

        static W.Table Table(double[] widths, IEnumerable<string[]> rows, int[] right, bool lines)
        {
            var table = new W.Table(new W.TableProperties(
                new W.TableBorders(new W.BottomBorder { Val = lines ? W.BorderValues.Single : W.BorderValues.None, Size = 4 },
                    new W.InsideHorizontalBorder { Val = lines ? W.BorderValues.Single : W.BorderValues.None, Size = 4 })),
                new W.TableGrid(widths.Select(w => new W.GridColumn { Width = Twips(w) })));
            var first = lines;
            foreach (var r in rows)
            {
                var bold = first;
                first = false;
                table.Append(new W.TableRow(r.Select((text, i) => new W.TableCell(
                    new W.TableCellProperties(new W.TableCellWidth { Type = W.TableWidthUnitValues.Dxa, Width = Twips(widths[i]) }),
                    P(text, 18, bold, right.Contains(i))))));
            }
            return table;
        }

        static string Twips(double cm) => ((int)(cm * 567)).ToString();
    }
}
