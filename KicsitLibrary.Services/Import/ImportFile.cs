using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Services.Import;

/// <summary>One row of an import file. Columns are read by their normal name.</summary>
internal sealed class ImportFileRow(int number, IReadOnlyDictionary<string, string> values)
{
    public int Number { get; } = number;
    public string this[string column] => values.GetValueOrDefault(column, string.Empty);
}

/// <summary>Reads the first sheet of an Excel file, or a CSV file, into rows of text.</summary>
internal sealed class ImportFile
{
    public const int MaximumRows = 50_000;
    private const long MaximumBytes = 30 * 1024 * 1024;

    public IReadOnlyList<ImportFileRow> Rows { get; private init; } = [];
    public IReadOnlyList<string> UnknownColumns { get; private init; } = [];

    public static ImportFile Read(string path, IReadOnlyList<ImportColumn> columns)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            throw new InvalidOperationException("The file was not found.");
        }

        if (file.Length > MaximumBytes)
        {
            throw new InvalidOperationException("The file is larger than 30 MB. Split it into smaller files.");
        }

        var lines = file.Extension.ToLowerInvariant() switch
        {
            ".xlsx" => ReadExcel(path),
            ".csv" => ReadCsv(path),
            _ => throw new InvalidOperationException("Choose an Excel (.xlsx) or CSV file. Save an older .xls file as .xlsx first.")
        };
        return Create(lines.Where(line => line.Cells.Any(cell => cell.Length > 0)).ToList(), columns);
    }

    private sealed record ImportLine(int Number, IReadOnlyList<string> Cells);

    private static ImportFile Create(IReadOnlyList<ImportLine> lines, IReadOnlyList<ImportColumn> columns)
    {
        if (lines.Count == 0)
        {
            throw new InvalidOperationException("The file is empty.");
        }

        if (lines.Count - 1 > MaximumRows)
        {
            throw new InvalidOperationException($"The file has more than {MaximumRows:N0} rows. Split it into smaller files.");
        }

        var names = new Dictionary<string, string>();
        foreach (var column in columns)
        {
            foreach (var name in column.OtherNames.Prepend(column.Name))
            {
                names.TryAdd(ImportColumns.Normalize(name), column.Name);
            }
        }

        var positions = new Dictionary<int, string>();
        var unknown = new List<string>();
        var headings = lines[0].Cells;
        for (var index = 0; index < headings.Count; index++)
        {
            if (headings[index].Length == 0)
            {
                continue;
            }

            if (!names.TryGetValue(ImportColumns.Normalize(headings[index]), out var name))
            {
                unknown.Add(headings[index]);
            }
            else if (positions.ContainsValue(name))
            {
                throw new InvalidOperationException($"The column {name} appears twice in the first row.");
            }
            else
            {
                positions[index] = name;
            }
        }

        var missing = columns.Where(column => column.IsRequired && !positions.ContainsValue(column.Name)).Select(column => column.Name).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"The first row must hold the column names. Missing: {string.Join(", ", missing)}. Save the template to see all names.");
        }

        return new ImportFile
        {
            UnknownColumns = unknown,
            Rows = lines.Skip(1)
                .Select(line => new ImportFileRow(
                    line.Number,
                    positions.Where(item => item.Key < line.Cells.Count).ToDictionary(item => item.Value, item => line.Cells[item.Key])))
                .ToList()
        };
    }

    // ------------------------------------------------------------ Excel
    private static List<ImportLine> ReadExcel(string path)
    {
        // The file may still be open in Excel.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var workbook = OpenWorkbook(stream);
        var sheet = workbook.Worksheets.First();
        var lines = new List<ImportLine>();
        var lastColumn = Math.Min(sheet.LastColumnUsed()?.ColumnNumber() ?? 0, 200);
        foreach (var row in sheet.RowsUsed())
        {
            lines.Add(new ImportLine(row.RowNumber(), Enumerable.Range(1, lastColumn).Select(column => ReadCell(row.Cell(column))).ToList()));
        }

        return lines;
    }

    private static XLWorkbook OpenWorkbook(Stream stream)
    {
        try
        {
            return new XLWorkbook(stream);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidOperationException("The file is not a readable Excel workbook. Open it in Excel and save it again as .xlsx.", ex);
        }
    }

    private static string ReadCell(IXLCell cell)
    {
        var value = cell.HasFormula ? cell.CachedValue : cell.Value;
        if (value.IsNumber)
        {
            // A format such as 00000 shows leading zeros that belong to the number.
            var format = cell.Style.NumberFormat.Format;
            return format.Length > 1 && format.All(character => character == '0')
                ? value.GetNumber().ToString(format, CultureInfo.InvariantCulture)
                : ((decimal)value.GetNumber()).ToString("0.##########", CultureInfo.InvariantCulture);
        }

        return value.IsDateTime
            ? value.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : Clean(value.ToString(CultureInfo.InvariantCulture));
    }

    // ------------------------------------------------------------ CSV
    private static List<ImportLine> ReadCsv(string path)
    {
        string text;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            text = reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidOperationException("The CSV file has an old text format. Save it from Excel as CSV UTF-8 or as .xlsx.");
        }

        var firstLine = text.Split('\n', 2)[0];
        var separator = ',';
        foreach (var candidate in new[] { ';', '\t' })
        {
            if (firstLine.Count(item => item == candidate) > firstLine.Count(item => item == separator))
            {
                separator = candidate;
            }
        }

        var lines = new List<ImportLine>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var isQuoted = false;
        var number = 1;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (isQuoted)
            {
                if (character != '"')
                {
                    cell.Append(character);
                }
                else if (index + 1 < text.Length && text[index + 1] == '"')
                {
                    cell.Append('"');
                    index++;
                }
                else
                {
                    isQuoted = false;
                }
            }
            else if (character == '"' && string.IsNullOrWhiteSpace(cell.ToString()))
            {
                cell.Clear();
                isQuoted = true;
            }
            else if (character == separator)
            {
                EndCell();
            }
            else if (character == '\n')
            {
                EndLine();
            }
            else
            {
                cell.Append(character);
            }
        }

        if (cell.Length > 0 || cells.Count > 0)
        {
            EndLine();
        }

        return lines;

        void EndCell()
        {
            cells.Add(Clean(cell.ToString()));
            cell.Clear();
        }

        void EndLine()
        {
            EndCell();
            lines.Add(new ImportLine(number++, cells.ToList()));
            cells.Clear();
        }
    }

    private static string Clean(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
