using System;
using System.Collections.Generic;

namespace KicsitLibrary.Core.Helpers
{
    /// <summary>
    /// Pakistani financial year (1 July to 30 June). Every financial filter uses these boundaries.
    /// </summary>
    public static class FinancialYearState
    {
        private const int FirstSelectableStartYear = 2023;

        public static bool IsCurrentYear { get; set; } = true;

        private static string _customYear = GetCurrentFinancialYear();

        public static string SelectedYear
        {
            get => IsCurrentYear ? GetCurrentFinancialYear() : _customYear;
            set
            {
                if (TryGetRange(value, out _, out _))
                {
                    _customYear = value.Trim();
                }
            }
        }

        public static string GetCurrentFinancialYear() => GetFinancialYear(DateTime.Today);

        public static string GetFinancialYear(DateTime localDate)
        {
            var startYear = localDate.Month >= 7 ? localDate.Year : localDate.Year - 1;
            return $"{startYear}-{startYear + 1}";
        }

        /// <summary>Selectable years, always including the current year and the one after it.</summary>
        public static IReadOnlyList<string> GetSelectableYears()
        {
            var today = DateTime.Today;
            var currentStart = today.Month >= 7 ? today.Year : today.Year - 1;
            var lastStart = Math.Max(2027, currentStart + 1);
            var years = new List<string>();
            for (var year = FirstSelectableStartYear; year <= lastStart; year++)
            {
                years.Add($"{year}-{year + 1}");
            }

            return years;
        }

        /// <summary>
        /// Resolves a financial year label to inclusive local start and end dates.
        /// </summary>
        public static bool TryGetRange(string? financialYear, out DateTime startDate, out DateTime endDate)
        {
            startDate = default;
            endDate = default;
            var parts = financialYear?.Trim().Split('-');
            if (parts is not { Length: 2 } ||
                !int.TryParse(parts[0], out var start) ||
                !int.TryParse(parts[1], out var end) ||
                start < 1900 || start > 9998 || end != start + 1)
            {
                return false;
            }

            startDate = new DateTime(start, 7, 1);
            endDate = new DateTime(end, 6, 30);
            return true;
        }
    }
}
