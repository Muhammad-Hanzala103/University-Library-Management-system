using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using KicsitLibrary.Desktop.ViewModels;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>Prints a slip through the normal Windows print dialog.</summary>
    internal static class SlipPrinter
    {
        /// <summary>Returns false when the person cancels the print dialog.</summary>
        public static bool Print(SlipViewModel slip)
        {
            var dialog = new PrintDialog();
            if (dialog.ShowDialog() != true)
            {
                return false;
            }

            var document = CreateDocument(slip);
            document.PageWidth = dialog.PrintableAreaWidth;
            document.PageHeight = dialog.PrintableAreaHeight;
            document.ColumnWidth = double.PositiveInfinity;
            dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, slip.Title);
            return true;
        }

        private static FlowDocument CreateDocument(SlipViewModel slip)
        {
            var document = new FlowDocument
            {
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                Foreground = Brushes.Black,
                PagePadding = new Thickness(40)
            };
            document.Blocks.Add(Text(slip.LibraryName, 16, true));
            document.Blocks.Add(Text(slip.OrganizationName, 11, false));
            document.Blocks.Add(Text(slip.Title, 14, true));
            document.Blocks.Add(Text(slip.PrintedAt, 11, false));

            var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 10, 0, 0) };
            table.Columns.Add(new TableColumn { Width = new GridLength(160) });
            table.Columns.Add(new TableColumn());
            var rows = new TableRowGroup();
            foreach (var line in slip.Lines)
            {
                var row = new TableRow();
                if (line.Label.Length == 0)
                {
                    row.Cells.Add(new TableCell(Text(line.Value, 12, line.IsHeading)) { ColumnSpan = 2 });
                }
                else
                {
                    row.Cells.Add(new TableCell(Text(line.Label, 12, false)));
                    row.Cells.Add(new TableCell(Text(line.Value, 12, true)));
                }

                rows.Rows.Add(row);
            }

            table.RowGroups.Add(rows);
            document.Blocks.Add(table);
            return document;
        }

        private static Paragraph Text(string text, double size, bool isBold) =>
            new(new Run(text))
            {
                FontSize = size,
                FontWeight = isBold ? FontWeights.SemiBold : FontWeights.Normal,
                Margin = new Thickness(0, 2, 0, 2)
            };
    }
}
