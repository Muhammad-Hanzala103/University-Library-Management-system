using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace KicsitLibrary.Tests;

public class ThemeTests
{
    private static readonly string Desktop = Path.Combine(FindRepositoryRoot(), "KicsitLibrary.Desktop");

    [Fact]
    public void BothThemes_HaveTheSameBrushes()
    {
        Assert.Equal(ReadTheme("Light").Keys.Order(), ReadTheme("Dark").Keys.Order());
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void TextColours_AreReadable(string theme)
    {
        var brushes = ReadTheme(theme);
        var pairs = new Dictionary<string, string[]>
        {
            ["TextDark"] = ["Bg", "CardBg", "SubtleBg", "PrimarySoft"],
            ["TextMuted"] = ["Bg", "CardBg", "SubtleBg", "Divider"],
            ["PrimaryText"] = ["Bg", "CardBg", "SubtleBg", "PrimarySoft"],
            ["TextLight"] = ["Primary", "DangerButton", "SuccessButton", "AccentHover", "Tooltip"],
            ["Danger"] = ["Bg", "CardBg", "DangerSoft", "PrimarySoft"],
            ["Success"] = ["Bg", "CardBg", "SuccessSoft", "PrimarySoft"],
            ["Warning"] = ["Bg", "CardBg", "WarningSoft", "PrimarySoft"],
            ["SidebarText"] = ["Sidebar", "SidebarHover"],
            ["SidebarHeading"] = ["Sidebar"],
            ["SidebarStrong"] = ["SidebarSelected"],
            ["OnBrand"] = ["Brand"],
            ["OnBrandMuted"] = ["Brand"]
        };

        foreach (var (text, backgrounds) in pairs)
        {
            foreach (var background in backgrounds)
            {
                var contrast = Contrast(brushes[text + "Brush"], brushes[background + "Brush"]);
                Assert.True(contrast >= 4.5, $"{theme}: {text} on {background} has a contrast of {contrast:F2}.");
            }
        }
    }

    [Fact]
    public void Screens_UseBrushesThatFollowTheTheme()
    {
        var known = ReadTheme("Light").Keys.ToHashSet();
        var files = Directory.GetFiles(Desktop, "*.xaml", SearchOption.AllDirectories)
            .Where(file => !Regex.IsMatch(Path.GetRelativePath(Desktop, file), @"^(bin|obj)[\\/]"));

        foreach (var file in files)
        {
            var content = File.ReadAllText(file);
            Assert.False(Regex.IsMatch(content, @"StaticResource \w+Brush\b"), $"{file} has a brush that keeps the old theme.");
            foreach (Match match in Regex.Matches(content, @"DynamicResource (\w+Brush)\b"))
            {
                Assert.True(known.Contains(match.Groups[1].Value), $"{file} uses the unknown brush {match.Groups[1].Value}.");
            }
        }
    }

    private static Dictionary<string, string> ReadTheme(string name)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return XDocument.Load(Path.Combine(Desktop, "Themes", name + ".xaml")).Root!.Elements()
            .ToDictionary(brush => brush.Attribute(x + "Key")!.Value, brush => brush.Attribute("Color")!.Value);
    }

    private static double Contrast(string first, string second)
    {
        var values = new[] { Luminance(first), Luminance(second) };
        return (values.Max() + 0.05) / (values.Min() + 0.05);
    }

    private static double Luminance(string colour)
    {
        double Channel(int start)
        {
            var value = int.Parse(colour.AsSpan(start, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "KicsitLibrary.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }
}
