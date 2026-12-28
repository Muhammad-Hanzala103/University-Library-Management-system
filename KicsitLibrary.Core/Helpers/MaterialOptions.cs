using System;
using System.Collections.Generic;
using System.Linq;

namespace KicsitLibrary.Core.Helpers
{
    /// <summary>The choices of the material form, as the library already uses them.</summary>
    public static class MaterialOptions
    {
        public const string Purchased = "Purchased";

        public static IReadOnlyList<string> Formats { get; } =
        [
            "Book", "Journal", "Magazine", "Research Paper", "Thesis", "Report", "Manual", "Map", "Pamphlet",
            "E-Book", "E-Audio Book", "Audio Tape", "Videotape", "CD", "DVD"
        ];

        public static IReadOnlyList<string> Bindings { get; } =
        [
            "Hard Binding", "Paper Back Binding", "Ring/Spiral/Wire-O Binding", "Tape Binding", "Binding Clip Report Folder"
        ];

        public static IReadOnlyList<string> Sources { get; } = [Purchased, "Donated", "Home Made"];

        public static IReadOnlyList<string> Languages { get; } = ["English", "Urdu", "Arabic", "Persian", "Punjabi"];

        /// <summary>Keeps a value of an older record in the list, so opening a form never changes it.</summary>
        public static IReadOnlyList<string> With(this IReadOnlyList<string> options, string? current) =>
            string.IsNullOrWhiteSpace(current) || options.Contains(current, StringComparer.OrdinalIgnoreCase)
                ? options
                : [current, .. options];
    }
}
