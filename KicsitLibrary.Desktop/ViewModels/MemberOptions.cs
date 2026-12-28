using System;
using System.Collections.Generic;
using System.Linq;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Helpers;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>Choices shared by the member forms and filters.</summary>
    public static class MemberOptions
    {
        public const string Any = "All";

        public static IReadOnlyList<string> Batches { get; } =
            Enumerable.Range(2018, DateTime.Today.Year + 1 - 2018 + 1).Reverse().Select(year => year.ToString()).ToList();

        public static IReadOnlyList<string> Semesters => SemesterRules.All;

        public static IReadOnlyList<string> Sessions { get; } = ["Morning", "Evening"];

        public static IReadOnlyList<string> AccountStates { get; } = [Any, "Active", "Inactive"];

        public static IReadOnlyList<string> StudentStateFilter { get; } = [Any, .. StudentStates.All];

        public static string? Selected(string? value) =>
            string.IsNullOrWhiteSpace(value) || value == Any ? null : value;

        public static bool? State(string value) => value switch
        {
            "Active" => true,
            "Inactive" => false,
            _ => null
        };
    }
}
