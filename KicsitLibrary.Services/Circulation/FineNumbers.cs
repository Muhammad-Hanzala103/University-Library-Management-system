using System;
using System.Globalization;

namespace KicsitLibrary.Services.Circulation
{
    internal static class FineNumbers
    {
        public static string CreateFineNumber() => $"FINE-{Suffix()}";

        public static string CreateReceiptNumber() =>
            $"RCP-{DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{Suffix()}";

        private static string Suffix() => Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
    }
}
