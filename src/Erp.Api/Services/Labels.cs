using PdfSharp.Drawing;
using PdfSharp.Drawing.Layout;
using PdfSharp.Pdf;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace Erp.Api;

/// <param name="Code">What a scanner reads.</param>
public record Label(string Code, string Title, string Line);

/// <summary>Stickers of 60 × 40 mm, one per page, as label printers expect. The square code is for phones, the striped one for older scanners.</summary>
public static class Labels
{
    public static byte[] Pdf(IEnumerable<Label> labels)
    {
        Documents.UseFonts();
        using var pdf = new PdfDocument();
        var (title, line, code) = (new XFont("DejaVu Sans", 7.5, XFontStyleEx.Bold), new XFont("DejaVu Sans", 6.5), new XFont("DejaVu Sans", 10, XFontStyleEx.Bold));
        foreach (var label in labels)
        {
            var page = pdf.AddPage();
            (page.Width, page.Height) = (XUnit.FromMillimeter(60), XUnit.FromMillimeter(40));
            using var g = XGraphics.FromPdfPage(page);
            double Mm(double n) => XUnit.FromMillimeter(n).Point;
            Draw(g, new QRCodeWriter().encode(label.Code, BarcodeFormat.QR_CODE, 0, 0, new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = 0 }), new XRect(Mm(3), Mm(3), Mm(20), Mm(20)));
            var text = new XTextFormatter(g);
            text.DrawString(label.Title, title, XBrushes.Black, new XRect(Mm(25), Mm(3), Mm(33), Mm(10)));
            text.DrawString(label.Line, line, XBrushes.Black, new XRect(Mm(25), Mm(13.5), Mm(33), Mm(6)));
            g.DrawString(label.Code, code, XBrushes.Black, new XPoint(Mm(25), Mm(23)));
            if (label.Code.All(char.IsAscii)) Draw(g, new MultiFormatWriter().encode(label.Code, BarcodeFormat.CODE_128, 0, 1, new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = 0 }), new XRect(Mm(5), Mm(26), Mm(50), Mm(11)));
        }
        using var stream = new MemoryStream();
        pdf.Save(stream);
        return stream.ToArray();
    }

    private static void Draw(XGraphics g, BitMatrix m, XRect box)
    {
        var (w, h) = (box.Width / m.Width, box.Height / m.Height);
        for (var y = 0; y < m.Height; y++)
            for (var x = 0; x < m.Width; x++)
            {
                var from = x;
                while (x < m.Width && m[x, y]) x++;
                if (x > from) g.DrawRectangle(XBrushes.Black, box.X + from * w, box.Y + y * h, (x - from) * w, h);
            }
    }
}
