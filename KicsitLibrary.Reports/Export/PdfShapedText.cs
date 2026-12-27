using System.Globalization;
using System.Numerics;
using System.Text;
using SixLabors.Fonts;
using SixLabors.Fonts.Unicode;

namespace KicsitLibrary.Reports.Export;

/// <summary>
/// Draws text that the built in PDF fonts cannot show, such as Urdu. The letters are joined and ordered from right
/// to left with a font of this computer and written as outlines, so the file looks the same on every other computer.
/// One instance belongs to one file: each letter shape is stored once and placed wherever it is used.
/// </summary>
internal sealed class PdfShapedText
{
    // Shapes are kept at this size and scaled where they are placed, so all text sizes share them.
    private const float ShapeSize = 100;

    // Letters that exist in Urdu but not in every Arabic font: tteh, farsi yeh, heh doachashmee and yeh barree.
    private static readonly int[] UrduLetters = [0x0679, 0x06CC, 0x06BE, 0x06D2];

    private static readonly (string Regular, string Bold)[] WindowsFonts =
    [
        ("segoeui.ttf", "segoeuib.ttf"),
        ("tahoma.ttf", "tahomabd.ttf"),
        ("arial.ttf", "arialbd.ttf"),
        ("times.ttf", "timesbd.ttf")
    ];

    private static readonly Lazy<(FontFamily Family, FontStyle Bold)?> UrduFont = new(FindFont);

    /// <summary>True when the text has letters outside the built in fonts and this computer can draw them.</summary>
    public static bool IsNeeded(string text) => text.Any(character => character > '\u00FF' && !IsPunctuation(character)) && UrduFont.Value != null;

    /// <summary>Typographic punctuation has a plain replacement and needs no outlines.</summary>
    private static bool IsPunctuation(char character) => character is >= '\u2010' and <= '\u201F';

    private readonly Dictionary<(string Text, bool IsBold), double> _widths = [];
    private readonly Dictionary<GlyphRendererParameters, int> _shapeNumbers = [];
    private readonly List<string> _shapes = [];

    /// <summary>The drawing commands of each letter shape. Shape n is named Gn on the pages.</summary>
    public IReadOnlyList<string> Shapes => _shapes;

    public double Measure(string text, double size, bool isBold)
    {
        if (!_widths.TryGetValue((text, isBold), out var width))
        {
            width = TextMeasurer.MeasureAdvance(text, CreateOptions(isBold)).Width;
            _widths[(text, isBold)] = width;
        }

        return width * size / ShapeSize;
    }

    /// <summary>Returns the PDF drawing commands. The position is the start of the baseline, counted from the bottom.</summary>
    public string Draw(string text, double x, double baseline, double size, bool isBold)
    {
        var options = CreateOptions(isBold);
        var metrics = options.Font.FontMetrics;
        var ascender = metrics.HorizontalMetrics.Ascender * size / metrics.UnitsPerEm;
        var writer = new ShapeWriter(this, x, baseline + ascender, size / ShapeSize);
        new TextRenderer(writer).RenderText(text, options);
        return writer.ToString();
    }

    private static TextOptions CreateOptions(bool isBold)
    {
        var (family, bold) = UrduFont.Value!.Value;
        return new TextOptions(family.CreateFont(ShapeSize, isBold ? bold : FontStyle.Regular)) { Dpi = 72 };
    }

    private static (FontFamily, FontStyle)? FindFont()
    {
        // Reading the known files is much faster than letting the library load every installed font.
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        foreach (var (regular, bold) in WindowsFonts)
        {
            try
            {
                var regularPath = Path.Combine(folder, regular);
                if (!File.Exists(regularPath))
                {
                    continue;
                }

                var collection = new FontCollection();
                var family = collection.Add(regularPath);
                if (!HasUrduLetters(family))
                {
                    continue;
                }

                var boldPath = Path.Combine(folder, bold);
                if (File.Exists(boldPath) && collection.Add(boldPath) == family)
                {
                    return (family, FontStyle.Bold);
                }

                return (family, FontStyle.Regular);
            }
            catch (Exception ex) when (ex is FontException or IOException or UnauthorizedAccessException)
            {
                // A damaged font must not stop the export. The next one is tried.
            }
        }

        foreach (var family in SystemFonts.Families)
        {
            if (HasUrduLetters(family))
            {
                return (family, family.GetAvailableStyles().Contains(FontStyle.Bold) ? FontStyle.Bold : FontStyle.Regular);
            }
        }

        return null;
    }

    private static bool HasUrduLetters(FontFamily family)
    {
        try
        {
            var font = family.CreateFont(10, FontStyle.Regular);
            return UrduLetters.All(letter =>
                font.TryGetGlyphs(new CodePoint(letter), out var glyphs) &&
                glyphs.All(glyph => glyph.GlyphMetrics.GlyphType != GlyphType.Fallback));
        }
        catch (FontException)
        {
            return false;
        }
    }

    /// <summary>
    /// Receives the outline of each letter. A shape is stored relative to its first point, which also tells where
    /// the letter goes. Font coordinates grow downwards and PDF coordinates upwards.
    /// </summary>
    private sealed class ShapeWriter(PdfShapedText owner, double left, double top, double scale) : IGlyphRenderer
    {
        private readonly StringBuilder _placements = new();
        private readonly StringBuilder _shape = new();
        private GlyphRendererParameters _glyph;
        private Vector2? _origin;
        private Vector2 _current;
        private bool _isKnown;

        public override string ToString() => _placements.ToString();

        public void BeginText(in FontRectangle bounds)
        {
        }

        public void EndText()
        {
        }

        public bool BeginGlyph(in FontRectangle bounds, in GlyphRendererParameters parameters)
        {
            _glyph = parameters;
            _isKnown = owner._shapeNumbers.ContainsKey(parameters);
            _origin = null;
            _shape.Clear();
            return true;
        }

        public void EndGlyph()
        {
            // A space has no outline.
            if (_origin is not { } origin)
            {
                return;
            }

            if (!owner._shapeNumbers.TryGetValue(_glyph, out var number))
            {
                number = owner._shapes.Count;
                owner._shapes.Add(_shape.Append("f\n").ToString());
                owner._shapeNumbers[_glyph] = number;
            }

            _placements.Append(
                CultureInfo.InvariantCulture,
                $"q {scale:0.####} 0 0 {scale:0.####} {left + origin.X * scale:0.##} {top - origin.Y * scale:0.##} cm /G{number} Do Q\n");
        }

        public void BeginFigure()
        {
        }

        public void EndFigure()
        {
            if (!_isKnown && _origin != null)
            {
                _shape.Append("h\n");
            }
        }

        public void MoveTo(Vector2 point) => Append("m", point);

        public void LineTo(Vector2 point) => Append("l", point);

        public void QuadraticBezierTo(Vector2 secondControlPoint, Vector2 point) => Append(
            "c",
            _current + (secondControlPoint - _current) * 2 / 3,
            point + (secondControlPoint - point) * 2 / 3,
            point);

        public void CubicBezierTo(Vector2 secondControlPoint, Vector2 thirdControlPoint, Vector2 point) =>
            Append("c", secondControlPoint, thirdControlPoint, point);

        public TextDecorations EnabledDecorations() => TextDecorations.None;

        public void SetDecoration(TextDecorations textDecorations, Vector2 start, Vector2 end, float thickness)
        {
        }

        private void Append(string command, params Vector2[] points)
        {
            var origin = _origin ??= points[0];
            _current = points[^1];
            if (_isKnown)
            {
                return;
            }

            foreach (var point in points)
            {
                _shape.Append(CultureInfo.InvariantCulture, $"{point.X - origin.X:0.#} {origin.Y - point.Y:0.#} ");
            }

            _shape.Append(command).Append('\n');
        }
    }
}
