using System;

namespace KicsitLibrary.Core.Helpers
{
    public static class OverdueCalculator
    {
        public static int CalculateOverdueDays(DateTime expectedReturnDate, DateTime asOf)
        {
            var dueDate = expectedReturnDate.Date;
            var currentDate = asOf.Date;

            if (currentDate <= dueDate)
            {
                return 0;
            }

            return Math.Max(0, (currentDate - dueDate).Days);
        }

        public static decimal CalculateFine(int overdueDays, decimal finePerDay)
        {
            return Math.Max(0, overdueDays) * Math.Max(0, finePerDay);
        }

        /// <summary>
        /// Overdue days for stored UTC timestamps, counted in whole local calendar days.
        /// Every screen and service uses this rule, so a loan is never late on its due date.
        /// </summary>
        public static int CalculateOverdueDaysFromUtc(DateTime expectedReturnUtc, DateTime asOfUtc) =>
            CalculateOverdueDays(ToLocal(expectedReturnUtc), ToLocal(asOfUtc));

        private static DateTime ToLocal(DateTime value) =>
            value.Kind == DateTimeKind.Local
                ? value
                : DateTime.SpecifyKind(value, DateTimeKind.Utc).ToLocalTime();
    }
}
