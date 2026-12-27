using System.Text.RegularExpressions;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>Turns stored names such as UnderReview into words that can be shown.</summary>
    public static partial class Labels
    {
        [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")]
        private static partial Regex WordStart();

        public static string Split(string name)
        {
            var text = WordStart().Replace(name, " ").ToLowerInvariant();
            text = text.Replace("smtp", "SMTP").Replace("otp", "OTP");
            return text.Length == 0 || char.IsUpper(text[0]) ? text : char.ToUpperInvariant(text[0]) + text[1..];
        }
    }
}
