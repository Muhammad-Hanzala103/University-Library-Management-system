using System.Collections.Generic;

namespace KicsitLibrary.Core.Models
{
    /// <summary>Racks from one number to another, each with the same shelves A, B, C and so on.</summary>
    public sealed record RackPlan(string? LibraryName, int FirstRack, int LastRack, int ShelvesPerRack);

    public sealed record RackPlanResult(int AddedRacks, int AddedShelves);

    public sealed record RackSummary(int Id, string? LibraryName, string Name, IReadOnlyList<string> Shelves, int CopyCount)
    {
        public string ShelfList => string.Join(", ", Shelves);
    }
}
