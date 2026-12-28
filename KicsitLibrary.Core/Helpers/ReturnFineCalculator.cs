using System;

namespace KicsitLibrary.Core.Helpers
{
    public sealed record ReturnFine(int OverdueDays, decimal OverdueAmount, decimal ReplacementAmount)
    {
        public decimal Total => OverdueAmount + ReplacementAmount;
    }

    /// <summary>The single fine policy used by the return screen and the circulation service.</summary>
    public static class ReturnFineCalculator
    {
        public const decimal DefaultSurcharge = 200;
        public const string NormalCondition = "Normal";
        public const string DamagedCondition = "Damaged";
        public const string LostCondition = "Lost";

        public static ReturnFine Calculate(
            DateTime expectedReturnUtc,
            DateTime returnedUtc,
            decimal finePerDay,
            string condition,
            decimal purchasePrice,
            decimal surcharge = DefaultSurcharge)
        {
            var days = OverdueCalculator.CalculateOverdueDaysFromUtc(expectedReturnUtc, returnedUtc);
            var replacement = condition is LostCondition or DamagedCondition
                ? Math.Max(0, purchasePrice) + Math.Max(0, surcharge)
                : 0;
            return new ReturnFine(days, OverdueCalculator.CalculateFine(days, finePerDay), replacement);
        }
    }
}
