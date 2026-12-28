using System;

namespace KicsitLibrary.Core.Models
{
    /// <summary>What a semester promotion does, or would do when it is only checked.</summary>
    public sealed record SemesterPromotion(
        int Promoted,
        int Frozen,
        int LastSemester,
        int NotActive,
        int Unreadable,
        DateTime? PreviousPromotion);
}
