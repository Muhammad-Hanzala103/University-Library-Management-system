using System.Text.RegularExpressions;

namespace KicsitLibrary.Services.Logging
{
    /// <summary>Removes credentials and personal data before a line reaches a log file.</summary>
    public static partial class LogSanitizer
    {
        public static string Clean(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            text = SecretPair().Replace(text, "$1$2[REDACTED]");
            text = ResetLink().Replace(text, "ilmokutub://[REDACTED]");
            text = GroupedCode().Replace(text, "[REDACTED]");
            text = EmailAddress().Replace(text, "[EMAIL]");
            return NationalId().Replace(text, "[CNIC]");
        }

        [GeneratedRegex(@"(password|passwd|pwd|token|secret|api[_ ]?key|otp|authorization|verification code|reset code)(\s*(?:is|=|:)\s*""?)[^\s"",;]+", RegexOptions.IgnoreCase)]
        private static partial Regex SecretPair();

        [GeneratedRegex(@"ilmokutub://\S+", RegexOptions.IgnoreCase)]
        private static partial Regex ResetLink();

        [GeneratedRegex(@"\b[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}\b")]
        private static partial Regex GroupedCode();

        [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
        private static partial Regex EmailAddress();

        [GeneratedRegex(@"\b\d{5}-\d{7}-\d\b")]
        private static partial Regex NationalId();
    }
}
