using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace KicsitLibrary.Services.Authentication
{
    /// <summary>Generates one time secrets with the system cryptographic random source.</summary>
    internal static class OneTimeCode
    {
        // No 0, O, 1, I or L, so a printed code cannot be misread.
        private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

        public static string CreateNumeric() =>
            RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

        public static string CreateGrouped(int groups)
        {
            var builder = new StringBuilder();
            for (var group = 0; group < groups; group++)
            {
                if (group > 0)
                {
                    builder.Append('-');
                }

                for (var index = 0; index < 4; index++)
                {
                    builder.Append(Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]);
                }
            }

            return builder.ToString();
        }

        /// <summary>Accepts codes typed with spaces, without separators or in lower case.</summary>
        public static string Normalize(string? code)
        {
            var characters = (code ?? string.Empty).ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray();
            return new string(characters);
        }

        public static string CreateTemporaryPassword()
        {
            // Always satisfies the password policy: upper case, lower case and digits.
            return $"Lib{CreateGrouped(2).Replace("-", string.Empty).ToLowerInvariant()}{RandomNumberGenerator.GetInt32(10, 100)}";
        }
    }
}
