using System.Linq;

namespace KicsitLibrary.Core.Helpers
{
    /// <summary>Writes the place of a copy the same way everywhere, for example Library 1, Rack 2, Shelf A.</summary>
    public static class ShelfPlace
    {
        public static string Describe(string? library, string? rack, string? shelf, string? row = null) => string.Join(
            ", ",
            new[] { library?.Trim(), Label("Rack", rack), Label("Shelf", shelf), Label("Row", row) }
                .Where(text => !string.IsNullOrWhiteSpace(text)));

        private static string? Label(string name, string? value)
        {
            var text = value?.Trim();
            return string.IsNullOrEmpty(text) || text.StartsWith(name, System.StringComparison.OrdinalIgnoreCase)
                ? text
                : $"{name} {text}";
        }
    }
}
