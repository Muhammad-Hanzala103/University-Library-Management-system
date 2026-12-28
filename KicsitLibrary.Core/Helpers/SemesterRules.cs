using System;
using System.Collections.Generic;
using System.Linq;

namespace KicsitLibrary.Core.Helpers
{
    /// <summary>The order of the semesters. Bachelor programs have eight, master programs have four.</summary>
    public static class SemesterRules
    {
        public static IReadOnlyList<string> All { get; } = ["1st", "2nd", "3rd", "4th", "5th", "6th", "7th", "8th"];

        public static int GetLast(string program) =>
            program.StartsWith("B", StringComparison.OrdinalIgnoreCase) ? 8 : 4;

        /// <summary>Reads 7, 7th or Semester 7. Returns null when the text has no semester number.</summary>
        public static int? Read(string? semester)
        {
            var digits = new string((semester ?? string.Empty).SkipWhile(letter => !char.IsDigit(letter)).TakeWhile(char.IsDigit).ToArray());
            return int.TryParse(digits, out var number) && number >= 1 && number <= All.Count ? number : null;
        }
    }
}
