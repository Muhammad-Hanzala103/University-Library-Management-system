using System;
using System.Collections.Generic;
using System.Linq;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>Choices shared by the member forms and filters.</summary>
    public static class MemberOptions
    {
        public const string Any = "All";

        public static IReadOnlyList<string> Batches { get; } =
            Enumerable.Range(2018, DateTime.Today.Year + 1 - 2018 + 1).Reverse().Select(year => year.ToString()).ToList();

        public static IReadOnlyList<string> Semesters { get; } =
            ["1st", "2nd", "3rd", "4th", "5th", "6th", "7th", "8th"];

        public static IReadOnlyList<string> Sessions { get; } = ["Morning", "Evening"];

        public static IReadOnlyList<string> AccountStates { get; } = [Any, "Active", "Inactive"];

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
