using System.Globalization;
using System.Text;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace TecNM.Api.Modules.Expedients.Pdf;

public sealed record PresentationLetterData(
    string StudentFullNameUpper,
    string ControlNumber,
    string CareerName,
    string Folio,
    DateOnly IssueDate,
    string AcceptanceEmail,
    string AuthorityFullNameWithTitle,
    string AuthorityPosition,
    string? AuthorityInitials);

public sealed class PresentationLetterPdfGenerator(IWebHostEnvironment environment, IConfiguration configuration)
{
    public const string TemplateVersionTag = "ss-presentation-letter:v1";

    private const string DefaultMotto = "\"2026, Año de Margarita Maza Parada\"";
    private const string FontFamily = "Arial";
    private static readonly CultureInfo EsMx = CultureInfo.GetCultureInfo("es-MX");

    private string DocumentsRoot =>
        configuration["Documents:RootPath"] ?? Path.Combine(environment.ContentRootPath, "Resources", "Documents");

    private string BrandingRoot => Path.Combine(DocumentsRoot, "branding");

    public byte[] GenerateBaseTemplate(bool includeLogos)
    {
        using var document = new PdfDocument();
        document.Info.Title = "Plantilla Oficial — Carta de Presentación TecNM Monclova";
        document.Info.Author = "Instituto Tecnológico Superior de Monclova";

        var page = document.AddPage();
        page.Size = PageSize.Letter; // 612 x 792 pt

        using (var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append))
        {
            DrawWatermark(gfx);
            if (includeLogos) DrawHeaderLogos(gfx);

            var motto = configuration["Documents:AnnualMotto"];
            if (string.IsNullOrWhiteSpace(motto)) motto = DefaultMotto;

            var mottoFont = new XFont(FontFamily, 10, XFontStyleEx.Italic);
            var instituteFont = new XFont(FontFamily, 12.5, XFontStyleEx.Bold);
            var mottoBrush = new XSolidBrush(XColor.FromArgb(65, 72, 82));

            DrawCentered(gfx, motto, mottoFont, mottoBrush, 0, 612, 106);
            DrawCentered(gfx, "INSTITUTO TECNOLÓGICO SUPERIOR DE MONCLOVA", instituteFont, XBrushes.Black, 0, 612, 124);

            const double leftMargin = 62;
            const double sigTopY = 456;
            gfx.DrawString("A T E N T A M E N T E", new XFont(FontFamily, 10, XFontStyleEx.Regular), XBrushes.Black, new XPoint(leftMargin, sigTopY));
            gfx.DrawString("Excelencia en Educación Tecnológica®", new XFont(FontFamily, 8.5, XFontStyleEx.Regular), XBrushes.Black, new XPoint(leftMargin, sigTopY + 13));
            // Espacio reservado para firma autógrafa o futura firma/sello digital: [474 .. 530]
            gfx.DrawString("ccp. Archivo", new XFont(FontFamily, 8, XFontStyleEx.Regular), XBrushes.Black, new XPoint(leftMargin, 586));

            if (includeLogos) DrawFooterBadges(gfx);
            DrawFooterAddress(gfx);
        }

        using var output = new MemoryStream();
        document.Save(output, false);
        return output.ToArray();
    }

    public byte[] Generate(PresentationLetterData data)
    {
        using var document = new PdfDocument();
        document.Info.Title = $"Carta de Presentación {data.Folio}";
        document.Info.Author = "Instituto Tecnológico Superior de Monclova";

        var page = document.AddPage();
        page.Size = PageSize.Letter; // 612 x 792 pt

        using (var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append))
        {
            // 1. Marca de agua central con baja visibilidad (velo blanco 93% sobre el escudo)
            DrawWatermark(gfx);

            // 2. Encabezado con los 4 logos institucionales limpios
            DrawHeaderLogos(gfx);

            // 3. Lema anual y título del Instituto
            var motto = configuration["Documents:AnnualMotto"];
            if (string.IsNullOrWhiteSpace(motto)) motto = DefaultMotto;

            var mottoFont = new XFont(FontFamily, 10, XFontStyleEx.Italic);
            var instituteFont = new XFont(FontFamily, 12.5, XFontStyleEx.Bold);
            var mottoBrush = new XSolidBrush(XColor.FromArgb(65, 72, 82));

            DrawCentered(gfx, motto, mottoFont, mottoBrush, 0, 612, 106);
            DrawCentered(gfx, "INSTITUTO TECNOLÓGICO SUPERIOR DE MONCLOVA", instituteFont, XBrushes.Black, 0, 612, 124);

            // 4. Metadatos alineados a la derecha
            var metaFont = new XFont(FontFamily, 9.8, XFontStyleEx.Regular);
            var metaBoldFont = new XFont(FontFamily, 9.8, XFontStyleEx.Bold);
            const double rightEdge = 550;

            var formattedDate = $"{data.IssueDate.Day:00}/{data.IssueDate.ToString("MMMM", EsMx).ToLower(EsMx)}/{data.IssueDate.Year}";
            DrawRight(gfx, $"Monclova, Coahuila, {formattedDate}", metaFont, XBrushes.Black, rightEdge, 156);
            DrawRight(gfx, $"No. De Oficio: {data.Folio}", metaFont, XBrushes.Black, rightEdge, 170);

            var subjectValue = "Carta de Presentación";
            var subjectLabel = "Asunto: ";
            var subjectValueWidth = gfx.MeasureString(subjectValue, metaFont).Width;
            var subjectLabelWidth = gfx.MeasureString(subjectLabel, metaBoldFont).Width;
            var subjectStartX = rightEdge - subjectLabelWidth - subjectValueWidth;
            gfx.DrawString(subjectLabel, metaBoldFont, XBrushes.Black, new XPoint(subjectStartX, 184));
            gfx.DrawString(subjectValue, metaFont, XBrushes.Black, new XPoint(subjectStartX + subjectLabelWidth, 184));

            // 5. Destinatario
            const double leftMargin = 62;
            const double contentWidth = 488;
            var bodyFont = new XFont(FontFamily, 10, XFontStyleEx.Regular);
            var bodyBoldFont = new XFont(FontFamily, 10, XFontStyleEx.Bold);
            gfx.DrawString("A QUIEN CORRESPONDA.", new XFont(FontFamily, 10.5, XFontStyleEx.Regular), XBrushes.Black, new XPoint(leftMargin, 228));

            // 6. Cuerpo del oficio (4 párrafos justificados con negritas inline)
            double y = 264;
            const double lineHeight = 14.5;

            y = DrawRichParagraph(
                gfx,
                [
                    ("Por medio de este conducto presentamos a sus finas atenciones al (la) ", false),
                    (data.StudentFullNameUpper.Trim(), true),
                    (" número de control escolar ", false),
                    (data.ControlNumber.Trim(), true),
                    (" estudiante de la carrera de ", false),
                    (NormalizeCareerName(data.CareerName), true),
                    (" es quien desea realizar el ", false),
                    ("Servicio Social", true),
                    (" en la dependencia, cubriendo un total de 480 horas, en un tiempo no menor a 6 meses a partir de la fecha.", false)
                ],
                bodyFont,
                bodyBoldFont,
                leftMargin,
                y,
                contentWidth,
                lineHeight);

            y += 12;
            y = DrawRichParagraph(
                gfx,
                [
                    ("Es importante hacer de su conocimiento que según los archivos de Servicios Escolares, todos los alumnos que se encuentran inscritos en esta institución cuentan con un seguro contra accidentes.", false)
                ],
                bodyFont,
                bodyBoldFont,
                leftMargin,
                y,
                contentWidth,
                lineHeight);

            y += 12;
            y = DrawRichParagraph(
                gfx,
                [
                    ($"Así mismo, solicitamos la carta de aceptación sea enviada de manera digital a {data.AcceptanceEmail}", false)
                ],
                bodyFont,
                bodyBoldFont,
                leftMargin,
                y,
                contentWidth,
                lineHeight);

            y += 14;
            y = DrawRichParagraph(
                gfx,
                [
                    ("Agradeciendo las atenciones que brinden al portador de la presente, me despido de usted.", false)
                ],
                bodyFont,
                bodyBoldFont,
                leftMargin,
                y,
                contentWidth,
                lineHeight);

            // 7. Bloque de firma (espacio en blanco reservado para firma autógrafa o futura estampa PNG)
            var sigTopY = Math.Max(y + 34, 444);
            gfx.DrawString("A T E N T A M E N T E", new XFont(FontFamily, 10, XFontStyleEx.Regular), XBrushes.Black, new XPoint(leftMargin, sigTopY));
            gfx.DrawString("Excelencia en Educación Tecnológica®", new XFont(FontFamily, 8.5, XFontStyleEx.Regular), XBrushes.Black, new XPoint(leftMargin, sigTopY + 13));

            // Espacio reservado para firma: [sigTopY + 18 .. sigTopY + 72]
            var authorityNameY = sigTopY + 84;
            gfx.DrawString(data.AuthorityFullNameWithTitle, bodyBoldFont, XBrushes.Black, new XPoint(leftMargin, authorityNameY));
            gfx.DrawString(data.AuthorityPosition, bodyBoldFont, XBrushes.Black, new XPoint(leftMargin, authorityNameY + 14));

            gfx.DrawString("ccp. Archivo", new XFont(FontFamily, 8, XFontStyleEx.Regular), XBrushes.Black, new XPoint(leftMargin, authorityNameY + 46));
            if (!string.IsNullOrWhiteSpace(data.AuthorityInitials))
            {
                gfx.DrawString($"*{data.AuthorityInitials.Trim().ToUpperInvariant()}", new XFont(FontFamily, 7, XFontStyleEx.Regular), XBrushes.Black, new XPoint(leftMargin, authorityNameY + 56));
            }

            // 8. Pie de página institucional
            DrawFooter(gfx);
        }

        // 9. Estampas opcionales (firma / sello / logo conmemorativo derecho si existen en disco)
        DrawOptionalOverlay(document, page, ResolveOptionalAsset("Documents:PresentationLetterSignaturePath", "signatures/social_service_head.png"), 62, 460, 180, 56, 0.95);
        DrawOptionalOverlay(document, page, ResolveOptionalAsset("Documents:PresentationLetterStampPath", "stamps/social_service_head.png"), 345, 472, 175, 115, 0.90);
        DrawOptionalOverlay(document, page, ResolveOptionalAsset("Documents:PresentationLetterFooterLogoPath", "branding/ss-presentation-footer-right.png"), 472, 668, 92, 68, 1.0);

        using var output = new MemoryStream();
        document.Save(output, false);
        return output.ToArray();
    }

    private static string NormalizeCareerName(string careerName)
    {
        var trimmed = careerName.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? "Ingeniería" : trimmed;
    }

    private void DrawWatermark(XGraphics gfx)
    {
        var shieldPath = Path.Combine(BrandingRoot, "bad068a2be854f5c.png");
        if (!File.Exists(shieldPath)) return;
        DrawContainedImage(gfx, shieldPath, 186, 320, 240, 240);
        // Velo blanco traslúcido para dejar el escudo tenue (~7% contraste) en cualquier visor PDF
        gfx.DrawRectangle(new XSolidBrush(XColor.FromArgb(238, 255, 255, 255)), 180, 314, 252, 252);
    }

    private void DrawHeaderLogos(XGraphics gfx)
    {
        DrawContainedImage(gfx, Path.Combine(BrandingRoot, "c46338629af35966.png"), 44, 26, 152, 42);
        DrawContainedImage(gfx, Path.Combine(BrandingRoot, "7b210244174a76fd.png"), 214, 26, 94, 42);
        DrawContainedImage(gfx, Path.Combine(BrandingRoot, "ec7ac7c863bdddb3.png"), 324, 24, 130, 44);
        DrawContainedImage(gfx, Path.Combine(BrandingRoot, "75c3b071586e7e50.png"), 470, 28, 98, 38);
    }

    private void DrawFooter(XGraphics gfx)
    {
        DrawFooterBadges(gfx);
        DrawFooterAddress(gfx);
    }

    private void DrawFooterBadges(XGraphics gfx)
    {
        // Franja izquierda de certificaciones (logos limpios existentes en branding/)
        (string File, double X, double W)[] badges =
        [
            ("bad068a2be854f5c.png", 46, 38),
            ("a42b4e9dfb54c0d5.png", 88, 28),
            ("74111349ff359bfb.png", 118, 28),
            ("752aa0031f34c06c.png", 148, 28),
            ("ea31a646e79a92b0.png", 178, 28),
            ("d8ee10effdb52475.png", 210, 34),
            ("ee2b994ee90ca9ff.png", 248, 34),
            ("2e100aa0cc702c57.png", 286, 48)
        ];

        foreach (var badge in badges)
        {
            DrawContainedImage(gfx, Path.Combine(BrandingRoot, badge.File), badge.X, 668, badge.W, 38);
        }
    }

    private static void DrawFooterAddress(XGraphics gfx)
    {
        // Dirección institucional debajo de certificaciones
        var addrFont = new XFont(FontFamily, 7.6, XFontStyleEx.Regular);
        var addrBrush = new XSolidBrush(XColor.FromArgb(45, 50, 58));
        gfx.DrawString("Carretera 57 Km. 4.5, Col. Los 90's C.P. 25733, Monclova, Coahuila;", addrFont, addrBrush, new XPoint(48, 718));
        gfx.DrawString("Tels.(866) 6490370, 6490372, 6490375  W: tecmonclova.com  F: TecNM Campus Monclova", addrFont, addrBrush, new XPoint(48, 729));
    }

    private string? ResolveOptionalAsset(string configKey, string relativeDefault)
    {
        var configured = configuration[configKey];
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;

        var fallback = Path.GetFullPath(Path.Combine(DocumentsRoot, relativeDefault));
        return File.Exists(fallback) ? fallback : null;
    }

    private static void DrawOptionalOverlay(PdfDocument document, PdfPage page, string? filePath, double x, double y, double width, double height, double opacity)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;
        DrawImageWithAlpha(document, page, filePath, x, y, width, height, opacity);
    }

    private static void DrawContainedImage(XGraphics gfx, string filePath, double x, double y, double maxWidth, double maxHeight)
    {
        if (!File.Exists(filePath)) return;
        var bytes = File.ReadAllBytes(filePath);
        using var ms = new MemoryStream(bytes);
        using var img = XImage.FromStream(ms);
        var scale = Math.Min(maxWidth / img.PointWidth, maxHeight / img.PointHeight);
        var w = img.PointWidth * scale;
        var h = img.PointHeight * scale;
        gfx.DrawImage(img, x + (maxWidth - w) / 2, y + (maxHeight - h) / 2, w, h);
    }

    private static void DrawImageWithAlpha(PdfDocument document, PdfPage page, string filePath, double x, double y, double maxWidth, double maxHeight, double opacity)
    {
        var bytes = File.ReadAllBytes(filePath);
        if (bytes.Length < 8 || !bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return;

        using var ms = new MemoryStream(bytes);
        using var img = XImage.FromStream(ms);
        var scale = Math.Min(maxWidth / img.PointWidth, maxHeight / img.PointHeight);
        var w = img.PointWidth * scale;
        var h = img.PointHeight * scale;

        using (var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append))
        {
            gfx.DrawImage(img, x + (maxWidth - w) / 2, y + (maxHeight - h) / 2, w, h);
        }

        if (opacity >= 0.999) return;

        var states = page.Resources.Elements.GetDictionary("/ExtGState");
        if (states is null)
        {
            states = new PdfDictionary(document);
            page.Resources.Elements["/ExtGState"] = states;
        }
        var name = "Alpha" + states.Elements.Count;
        var state = new PdfDictionary(document);
        state.Elements["/ca"] = new PdfReal(opacity);
        state.Elements["/CA"] = new PdfReal(opacity);
        states.Elements["/" + name] = state;

        var content = page.Contents.Elements.GetDictionary(page.Contents.Elements.Count - 1)!;
        content.Stream.Value = [.. Encoding.ASCII.GetBytes($"q /{name} gs\n"), .. content.Stream.Value, .. "\nQ"u8.ToArray()];
    }

    private static void DrawCentered(XGraphics gfx, string text, XFont font, XBrush brush, double x, double width, double baselineY)
    {
        var w = gfx.MeasureString(text, font).Width;
        gfx.DrawString(text, font, brush, new XPoint(x + (width - w) / 2, baselineY));
    }

    private static void DrawRight(XGraphics gfx, string text, XFont font, XBrush brush, double rightEdge, double baselineY)
    {
        var w = gfx.MeasureString(text, font).Width;
        gfx.DrawString(text, font, brush, new XPoint(rightEdge - w, baselineY));
    }

    private static double DrawRichParagraph(
        XGraphics gfx,
        IReadOnlyList<(string Text, bool Bold)> runs,
        XFont regularFont,
        XFont boldFont,
        double x,
        double startY,
        double maxWidth,
        double lineHeight)
    {
        var words = new List<(string Word, bool Bold)>();
        foreach (var (text, bold) in runs)
        {
            foreach (var token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                words.Add((token, bold));
            }
        }

        if (words.Count == 0) return startY;

        var spaceWidth = gfx.MeasureString(" ", regularFont).Width;
        var lines = new List<List<(string Word, bool Bold, double Width)>>();
        var currentLine = new List<(string Word, bool Bold, double Width)>();
        double currentWidth = 0;

        foreach (var (word, bold) in words)
        {
            var font = bold ? boldFont : regularFont;
            var wordWidth = gfx.MeasureString(word, font).Width;
            var addedWidth = currentLine.Count == 0 ? wordWidth : spaceWidth + wordWidth;

            if (currentLine.Count > 0 && currentWidth + addedWidth > maxWidth)
            {
                lines.Add(currentLine);
                currentLine = [(word, bold, wordWidth)];
                currentWidth = wordWidth;
            }
            else
            {
                currentLine.Add((word, bold, wordWidth));
                currentWidth += addedWidth;
            }
        }

        if (currentLine.Count > 0) lines.Add(currentLine);

        var y = startY;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var isLastLine = i == lines.Count - 1;
            var totalWordsWidth = line.Sum(item => item.Width);
            var gap = !isLastLine && line.Count > 1
                ? (maxWidth - totalWordsWidth) / (line.Count - 1)
                : spaceWidth;

            var cursorX = x;
            for (var j = 0; j < line.Count; j++)
            {
                var (word, bold, width) = line[j];
                gfx.DrawString(word, bold ? boldFont : regularFont, XBrushes.Black, new XPoint(cursorX, y));
                cursorX += width + gap;
            }

            y += lineHeight;
        }

        return y;
    }
}
