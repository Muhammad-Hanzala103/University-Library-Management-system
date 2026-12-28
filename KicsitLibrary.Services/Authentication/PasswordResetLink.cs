using System;
using System.Collections.Generic;
using System.Linq;

namespace KicsitLibrary.Services.Authentication
{
    /// <summary>
    /// Password reset link opened by the installed desktop application, for example
    /// ilmokutub://password-reset?account=name&amp;code=ABCD-EFGH-JKMN
    /// </summary>
    public sealed record PasswordResetLink(string Account, string Code)
    {
        public const string Scheme = "ilmokutub";
        private const string Host = "password-reset";

        public override string ToString() =>
            $"{Scheme}://{Host}?account={Uri.EscapeDataString(Account)}&code={Uri.EscapeDataString(Code)}";

        public static bool TryParse(string? value, out PasswordResetLink? link)
        {
            link = null;
            if (!Uri.TryCreate(value?.Trim().Trim('"'), UriKind.Absolute, out var uri) ||
                !uri.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase) ||
                !uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var values = uri.Query.TrimStart('?')
                .Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Split('=', 2))
                .Where(parts => parts.Length == 2)
                .GroupBy(parts => parts[0], StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => Uri.UnescapeDataString(group.First()[1]),
                    StringComparer.OrdinalIgnoreCase);

            var account = values.GetValueOrDefault("account");
            var code = values.GetValueOrDefault("code");
            if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(code) ||
                account.Length > 200 || code.Length > 64)
            {
                return false;
            }

            link = new PasswordResetLink(account, code);
            return true;
        }
    }
}
