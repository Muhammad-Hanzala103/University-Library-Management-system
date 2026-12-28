using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>The text of one book label. The barcode always holds the accession number.</summary>
    public sealed record BookLabel(string AccessionNumber, string Title, string Shelf);

    /// <summary>Size of the labels on one sheet, in millimetres.</summary>
    public sealed record LabelLayout(
        string Name,
        double PageWidth,
        double PageHeight,
        int Columns,
        int Rows,
        double LabelWidth,
        double LabelHeight,
        double Left,
        double Top,
        double ColumnStep,
        double RowStep)
    {
        public int LabelsPerPage => Columns * Rows;

        /// <summary>Common A4 sticker sheets and one size for label printers.</summary>
        public static IReadOnlyList<LabelLayout> All { get; } =
        [
            new("A4, 24 labels (63.5 x 33.9 mm)", 210, 297, 3, 8, 63.5, 33.9, 7.2, 12.9, 66, 33.9),
            new("A4, 21 labels (63.5 x 38.1 mm)", 210, 297, 3, 7, 63.5, 38.1, 7.2, 15.1, 66, 38.1),
            new("A4, 14 labels (99.1 x 38.1 mm)", 210, 297, 2, 7, 99.1, 38.1, 4.65, 15.1, 101.6, 38.1),
            new("Label printer (75 x 50 mm)", 75, 50, 1, 1, 75, 50, 0, 0, 75, 50)
        ];
    }

    /// <summary>
    /// Draws book labels page by page. Everything is drawn as vectors, so the bars stay sharp on every printer.
    /// </summary>
    public sealed class LabelSheet : DocumentPaginator, IDocumentPaginatorSource
    {
        private const double Millimetre = 96 / 25.4;
        private static readonly Typeface Regular = new("Segoe UI");
        private static readonly Typeface Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        private readonly LabelLayout _layout;
        private readonly IReadOnlyList<BookLabel> _labels;
        private readonly string _libraryName;
        private readonly int _skip;

        /// <param name="firstPosition">The first free label of a sheet that was used before, counted from 1.</param>
        public LabelSheet(LabelLayout layout, IReadOnlyList<BookLabel> labels, string libraryName, int firstPosition)
        {
            _layout = layout;
            _labels = labels;
            _libraryName = libraryName;
            _skip = Math.Clamp(firstPosition, 1, layout.LabelsPerPage) - 1;
        }

        public override bool IsPageCountValid => true;
        public override int PageCount => (_labels.Count + _skip + _layout.LabelsPerPage - 1) / _layout.LabelsPerPage;
        public override Size PageSize { get => new(Mm(_layout.PageWidth), Mm(_layout.PageHeight)); set { } }
        public override IDocumentPaginatorSource Source => this;
        public DocumentPaginator DocumentPaginator => this;

        private static double Mm(double value) => value * Millimetre;

        public override DocumentPage GetPage(int pageNumber)
        {
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                DrawLabels(context, pageNumber, showOutlines: false);
            }

            return new DocumentPage(visual, PageSize, new Rect(PageSize), new Rect(PageSize));
        }

        /// <summary>The first page as a picture, with thin lines where the stickers end.</summary>
        public ImageSource CreatePreview()
        {
            var group = new DrawingGroup();
            using (var context = group.Open())
            {
                context.DrawRectangle(Brushes.White, null, new Rect(PageSize));
                DrawLabels(context, 0, showOutlines: true);
            }

            group.Freeze();
            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }

        /// <summary>Returns false when the person cancels the print dialog.</summary>
        public bool Print()
        {
            var dialog = new PrintDialog();
            dialog.PrintTicket.PageMediaSize = _layout is { PageWidth: 210, PageHeight: 297 }
                ? new PageMediaSize(PageMediaSizeName.ISOA4)
                : new PageMediaSize(PageSize.Width, PageSize.Height);
            if (dialog.ShowDialog() != true)
            {
                return false;
            }

            dialog.PrintDocument(this, "Book labels");
            return true;
        }

        private void DrawLabels(DrawingContext context, int pageNumber, bool showOutlines)
        {
            var outline = new Pen(new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)), 0.8);
            for (var position = 0; position < _layout.LabelsPerPage; position++)
            {
                var area = new Rect(
                    Mm(_layout.Left + position % _layout.Columns * _layout.ColumnStep),
                    Mm(_layout.Top + position / _layout.Columns * _layout.RowStep),
                    Mm(_layout.LabelWidth),
                    Mm(_layout.LabelHeight));
                if (showOutlines)
                {
                    context.DrawRoundedRectangle(null, outline, area, 4, 4);
                }

                var index = pageNumber * _layout.LabelsPerPage + position - _skip;
                if (index >= 0 && index < _labels.Count)
                {
                    DrawLabel(context, _labels[index], area);
                }
            }
        }

        private void DrawLabel(DrawingContext context, BookLabel label, Rect area)
        {
            var inner = Rect.Inflate(area, -Mm(2.5), -Mm(2.5));
            var y = inner.Top;
            y += DrawText(context, _libraryName, Regular, 8, inner, y);

            // The title and the shelf take their place at the bottom and the barcode gets the rest.
            var title = CreateText(label.Title, Regular, 8.5, inner.Width);
            var shelf = label.Shelf.Length == 0 ? null : CreateText(label.Shelf, Regular, 8.5, inner.Width);
            var number = CreateText(label.AccessionNumber, Bold, 11, inner.Width);
            var height = Math.Max(Mm(7), inner.Bottom - y - 3 - number.Height - title.Height - (shelf?.Height ?? 0));
            if (BarcodeGenerator.CanEncode(label.AccessionNumber))
            {
                BarcodeGenerator.DrawCode39(context, label.AccessionNumber, new Rect(inner.Left, y + 2, inner.Width, height - 2));
            }

            y += height + 1;
            context.DrawText(number, new Point(inner.Left, y));
            y += number.Height;
            context.DrawText(title, new Point(inner.Left, y));
            if (shelf != null)
            {
                context.DrawText(shelf, new Point(inner.Left, y + title.Height));
            }
        }

        private static double DrawText(DrawingContext context, string text, Typeface typeface, double size, Rect area, double y)
        {
            var formatted = CreateText(text, typeface, size, area.Width);
            context.DrawText(formatted, new Point(area.Left, y));
            return formatted.Height;
        }

        private static FormattedText CreateText(string text, Typeface typeface, double size, double width) =>
            new(text.Length == 0 ? " " : text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, Brushes.Black, 1)
            {
                MaxTextWidth = width,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center
            };
    }
}
