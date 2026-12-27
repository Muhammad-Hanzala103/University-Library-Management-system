using System.Globalization;
using System.Text;
using KicsitLibrary.Reports.Contracts;
using KicsitLibrary.Reports.Models;

namespace KicsitLibrary.Reports.Export;

/// <summary>
/// Writes a landscape A4 table with the standard Helvetica fonts. Columns are as wide as their content needs
/// and long values continue on the next line, so nothing is cut off.
/// </summary>
public sealed class PdfReportExporter : IReportExporter
{
    private const double PageWidth = 842;
    private const double PageHeight = 595;
    private const double Margin = 28;
    private const double CellPadding = 4;
    private const double RowPadding = 2.5;
    private const double ContentWidth = PageWidth - 2 * Margin;
    private const double FooterHeight = 18;

    public ReportFormat Format => ReportFormat.PDF;

    public async Task<ReportExportResult> ExportAsync(
        ReportResult report,
        ReportExportRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filePath = ReportFilePathResolver.Resolve(report, request, "pdf");
            var writer = new PageWriter(report);
            var pages = writer.Write(cancellationToken);
            await File.WriteAllBytesAsync(filePath, BuildPdf(pages, writer.LetterShapes), cancellationToken);
            return new ReportExportResult
            {
                Succeeded = true,
                FilePath = filePath,
                Format = ReportFormat.PDF,
                Message = $"PDF report exported to {filePath}.",
                ExportedAt = DateTime.UtcNow
            };
        }
        catch (Exception ex)
        {
            return new ReportExportResult
            {
                Succeeded = false,
                Format = ReportFormat.PDF,
                Message = "PDF export failed.",
                ErrorMessage = ex.Message,
                ExportedAt = DateTime.UtcNow
            };
        }
    }

    /// <summary>Places the report on pages. Positions are measured in points from the top.</summary>
    private sealed class PageWriter(ReportResult report)
    {
        private readonly List<StringBuilder> _pages = [];
        private readonly double _fontSize = report.Columns.Count > 12 ? 6.5 : 8;
        private readonly PdfShapedText _shapedText = new();
        private double[] _widths = [];
        private StringBuilder _page = new();
        private double _y;

        public IReadOnlyList<string> LetterShapes => _shapedText.Shapes;

        private double LineHeight => _fontSize * 1.3;

        public IReadOnlyList<string> Write(CancellationToken cancellationToken)
        {
            var rows = report.Rows
                .Select(row => report.Columns.Select(column => FormatCell(row[column.Key], column.Format)).ToArray())
                .ToList();
            var headers = report.Columns.Select(column => Clean(column.Header)).ToArray();
            _widths = MeasureColumns(headers, rows);

            StartPage();
            WriteTitle();
            WriteTableRow(headers, isHeader: true);
            if (rows.Count == 0)
            {
                WriteParagraph("No records matched the selected filters.", 9, false);
            }

            foreach (var row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_y + RowHeight(row, false) > PageHeight - Margin - FooterHeight)
                {
                    StartPage();
                    WriteTableRow(headers, isHeader: true);
                }

                WriteTableRow(row, isHeader: false);
            }

            WriteSummary();
            for (var index = 0; index < _pages.Count; index++)
            {
                AddText(_pages[index], $"Page {index + 1} of {_pages.Count}", Margin, PageHeight - Margin, 7.5, false);
            }

            return _pages.Select(page => page.ToString()).ToList();
        }

        private void StartPage()
        {
            _page = new StringBuilder();
            _pages.Add(_page);
            _y = Margin;
        }

        private void WriteTitle()
        {
            WriteParagraph(Clean(report.InstitutionName), 9, false);
            WriteParagraph(Clean(report.ReportTitle), 14, true);
            WriteParagraph(
                $"{Clean(report.ProductName)}. Created on {ToLocal(report.GeneratedAt):dd-MMM-yyyy hh:mm tt} by {Clean(report.GeneratedBy)}",
                8,
                false);
            WriteParagraph(
                report.AppliedFilters.Count == 0
                    ? "Filters: none"
                    : $"Filters: {Clean(string.Join("; ", report.AppliedFilters))}",
                8,
                false);
            _y += 8;
        }

        private void WriteSummary()
        {
            if (report.SummaryItems.Count == 0)
            {
                return;
            }

            var height = 24 + report.SummaryItems.Count * 12;
            if (_y + height > PageHeight - Margin - FooterHeight)
            {
                StartPage();
            }

            _y += 10;
            WriteParagraph("Summary", 10, true);
            foreach (var item in report.SummaryItems)
            {
                WriteParagraph($"{Clean(item.Key)}: {Clean(item.Value)}", 8.5, false);
            }
        }

        private void WriteParagraph(string text, double size, bool isBold)
        {
            foreach (var line in Wrap(text, ContentWidth, size, isBold))
            {
                _y += size * 1.3;
                AddText(_page, line, Margin, _y - size * 0.3, size, isBold);
            }
        }

        private double RowHeight(IReadOnlyList<string> values, bool isBold) =>
            2 * RowPadding + LineHeight * values
                .Select((value, index) => Wrap(value, _widths[index] - 2 * CellPadding, _fontSize, isBold).Count)
                .DefaultIfEmpty(1)
                .Max();

        private void WriteTableRow(IReadOnlyList<string> values, bool isHeader)
        {
            if (values.Count == 0)
            {
                return;
            }

            var height = RowHeight(values, isHeader);
            if (isHeader)
            {
                _page.AppendLine($"0.93 0.95 0.97 rg {N(Margin)} {N(PageHeight - _y - height)} {N(_widths.Sum())} {N(height)} re f 0 g");
            }

            var x = Margin;
            for (var index = 0; index < values.Count; index++)
            {
                var lineY = _y + RowPadding;
                foreach (var line in Wrap(values[index], _widths[index] - 2 * CellPadding, _fontSize, isHeader))
                {
                    lineY += LineHeight;
                    AddText(_page, line, x + CellPadding, lineY - LineHeight * 0.25, _fontSize, isHeader);
                }

                x += _widths[index];
            }

            _y += height;
            _page.AppendLine($"0.80 0.84 0.88 RG 0.5 w {N(Margin)} {N(PageHeight - _y)} m {N(x)} {N(PageHeight - _y)} l S");
        }

        private double[] MeasureColumns(IReadOnlyList<string> headers, IReadOnlyList<string[]> rows)
        {
            if (headers.Count == 0)
            {
                return [];
            }

            // Enough to know the usual length of a value without measuring a very long report twice.
            var sample = rows.Take(500).ToList();
            var wanted = new double[headers.Count];
            var minimum = new double[headers.Count];
            for (var index = 0; index < headers.Count; index++)
            {
                var texts = sample.Select(row => (Text: row[index], IsBold: false)).Append((Text: headers[index], IsBold: true)).ToList();
                wanted[index] = Math.Min(260, texts.Max(item => Measure(item.Text, _fontSize, item.IsBold)) + 2 * CellPadding + 1);
                minimum[index] = Math.Min(
                    wanted[index],
                    texts.SelectMany(item => item.Text.Split(' ').Select(word => Measure(word, _fontSize, item.IsBold))).Max() + 2 * CellPadding + 1);
            }

            if (wanted.Sum() <= ContentWidth)
            {
                return wanted;
            }

            if (minimum.Sum() >= ContentWidth)
            {
                return minimum.Select(width => width * ContentWidth / minimum.Sum()).ToArray();
            }

            // Every column keeps its longest word and the rest of the page goes to those that want more.
            var share = (ContentWidth - minimum.Sum()) / (wanted.Sum() - minimum.Sum());
            return wanted.Select((width, index) => minimum[index] + (width - minimum[index]) * share).ToArray();
        }

        private List<string> Wrap(string text, double width, double size, bool isBold)
        {
            var lines = new List<string>();
            var line = string.Empty;
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : $"{line} {word}";
                if (Measure(candidate, size, isBold) <= width)
                {
                    line = candidate;
                    continue;
                }

                if (line.Length > 0)
                {
                    lines.Add(line);
                }

                line = word;
                while (Measure(line, size, isBold) > width && line.Length > 1)
                {
                    var length = line.Length - 1;
                    while (length > 1 && Measure(line[..length], size, isBold) > width)
                    {
                        length--;
                    }

                    lines.Add(line[..length]);
                    line = line[length..];
                }
            }

            if (line.Length > 0 || lines.Count == 0)
            {
                lines.Add(line);
            }

            return lines;
        }

        private double Measure(string text, double size, bool isBold)
        {
            if (PdfShapedText.IsNeeded(text))
            {
                return _shapedText.Measure(text, size, isBold);
            }

            var width = text.Sum(character => character is >= ' ' and <= '~' ? CharacterWidths[character - ' '] : 600);
            return width * size / 1000 * (isBold ? 1.08 : 1);
        }

        private void AddText(StringBuilder page, string text, double x, double y, double size, bool isBold) =>
            page.AppendLine(PdfShapedText.IsNeeded(text)
                ? _shapedText.Draw(text, x, PageHeight - y, size, isBold)
                : $"BT /{(isBold ? "F2" : "F1")} {N(size)} Tf {N(x)} {N(PageHeight - y)} Td ({Escape(text)}) Tj ET");
    }

    private static string FormatCell(object? value, string? format) => Clean(value switch
    {
        DateTime date when string.IsNullOrWhiteSpace(format) => date.ToString(
            date.TimeOfDay == TimeSpan.Zero ? "dd-MMM-yyyy" : "dd-MMM-yyyy hh:mm tt",
            CultureInfo.InvariantCulture),
        bool flag => flag ? "Yes" : "No",
        _ => CsvReportExporter.FormatValue(value, format)
    });

    private static string Clean(string value) => value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();

    private static DateTime ToLocal(DateTime value) =>
        value.Kind == DateTimeKind.Local ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc).ToLocalTime();

    private static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    // Widths of the characters 32 to 126 of Helvetica, in thousandths of the font size.
    private static readonly int[] CharacterWidths =
    [
        278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556,
        556, 556, 278, 278, 584, 584, 584, 556, 1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556, 333, 556, 556, 500, 556, 556, 278, 556,
        556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584
    ];

    private static byte[] BuildPdf(IReadOnlyList<string> pages, IReadOnlyList<string> letterShapes)
    {
        // Catalog, page list, two fonts and the shared resources come first, then the pages and the letter shapes.
        const int firstPageObject = 6;
        var firstShapeObject = firstPageObject + 2 * pages.Count;
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Join(" ", pages.Select((_, index) => $"{firstPageObject + 2 * index} 0 R"))}] /Count {pages.Count} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>",
            "<< /Font << /F1 3 0 R /F2 4 0 R >> /XObject << " +
                string.Concat(letterShapes.Select((_, index) => $"/G{index} {firstShapeObject + index} 0 R ")) + ">> >>"
        };
        for (var index = 0; index < pages.Count; index++)
        {
            objects.Add(
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(PageWidth)} {N(PageHeight)}] " +
                $"/Resources 5 0 R /Contents {firstPageObject + 2 * index + 1} 0 R >>");
            objects.Add($"<< /Length {Encoding.ASCII.GetByteCount(pages[index])} >>\nstream\n{pages[index]}endstream");
        }

        objects.AddRange(letterShapes.Select(shape =>
            "<< /Type /XObject /Subtype /Form /BBox [-1000 -1000 1000 1000] " +
            $"/Length {Encoding.ASCII.GetByteCount(shape)} >>\nstream\n{shape}endstream"));

        using var stream = new MemoryStream();
        using var writer = new StreamWriter(stream, Encoding.ASCII, 1024, leaveOpen: true) { NewLine = "\n" };
        writer.WriteLine("%PDF-1.4");
        writer.Flush();
        var offsets = new List<long>();
        for (var index = 0; index < objects.Count; index++)
        {
            offsets.Add(stream.Position);
            writer.WriteLine($"{index + 1} 0 obj");
            writer.WriteLine(objects[index]);
            writer.WriteLine("endobj");
            writer.Flush();
        }

        var tableOffset = stream.Position;
        writer.WriteLine("xref");
        writer.WriteLine($"0 {objects.Count + 1}");
        writer.WriteLine("0000000000 65535 f ");
        foreach (var offset in offsets)
        {
            writer.WriteLine($"{offset:D10} 00000 n ");
        }

        writer.WriteLine("trailer");
        writer.WriteLine($"<< /Size {objects.Count + 1} /Root 1 0 R >>");
        writer.WriteLine("startxref");
        writer.WriteLine(tableOffset);
        writer.WriteLine("%%EOF");
        writer.Flush();
        return stream.ToArray();
    }

    private static string Escape(string text)
    {
        var builder = new StringBuilder();
        foreach (var character in text)
        {
            builder.Append(character switch
            {
                '\\' or '(' or ')' => $"\\{character}",
                >= ' ' and <= '~' => character.ToString(),
                // Western European letters exist in the font. Other scripts are drawn by PdfShapedText.
                >= '\u00A0' and <= '\u00FF' => $"\\{Convert.ToString(character, 8)}",
                '\u2018' or '\u2019' => "'",
                '\u201C' or '\u201D' => "\"",
                '\u2013' or '\u2014' => "-",
                _ => "?"
            });
        }

        return builder.ToString();
    }
}
