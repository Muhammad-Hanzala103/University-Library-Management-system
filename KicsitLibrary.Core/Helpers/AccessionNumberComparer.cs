using System;
using System.Collections.Generic;

namespace KicsitLibrary.Core.Helpers
{
    /// <summary>Sorts accession numbers as people read them, so ACC-9 comes before ACC-10.</summary>
    public sealed class AccessionNumberComparer : IComparer<string>
    {
        public static AccessionNumberComparer Instance { get; } = new();

        /// <summary>Both ends belong to the range. An empty end is open.</summary>
        public static bool IsInRange(string number, string? from, string? to) =>
            (string.IsNullOrWhiteSpace(from) || Instance.Compare(number, from.Trim()) >= 0) &&
            (string.IsNullOrWhiteSpace(to) || Instance.Compare(number, to.Trim()) <= 0);

        public int Compare(string? x, string? y)
        {
            x ??= string.Empty;
            y ??= string.Empty;
            int i = 0, j = 0;
            while (i < x.Length && j < y.Length)
            {
                int result;
                if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
                {
                    var left = ReadNumber(x, ref i);
                    var right = ReadNumber(y, ref j);
                    result = left.Length != right.Length
                        ? left.Length.CompareTo(right.Length)
                        : string.CompareOrdinal(left, right);
                }
                else
                {
                    result = char.ToUpperInvariant(x[i++]).CompareTo(char.ToUpperInvariant(y[j++]));
                }

                if (result != 0)
                {
                    return result;
                }
            }

            return (x.Length - i).CompareTo(y.Length - j);
        }

        /// <summary>The digits without leading zeros, so numbers of any length can be compared.</summary>
        private static string ReadNumber(string text, ref int index)
        {
            var start = index;
            while (index < text.Length && char.IsAsciiDigit(text[index]))
            {
                index++;
            }

            return text[start..index].TrimStart('0');
        }
    }
}
