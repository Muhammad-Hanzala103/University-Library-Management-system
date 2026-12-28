using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Services.Import;

/// <summary>The columns of each import file. Upper and lower case, spaces and signs in a heading do not matter.</summary>
internal static class ImportColumns
{
    private static string Departments => $"One of: {string.Join(", ", LibraryValidator.Departments)}";

    public static IReadOnlyList<ImportColumn> Books { get; } =
    [
        new("Accession number", false, "Number of this copy. Empty gives the next free number", "Accession no", "Acc no", "Accession"),
        new("Title", true, "Rows with the same title, authors and edition become copies of one title", "Book title", "Book name"),
        new("Subtitle", false, "", "Sub title"),
        new("Authors", false, "Required for books. Separate several authors with ;", "Author", "Author name"),
        new("Publisher", false, "A new publisher is added. Empty is saved as Not recorded", "Publisher name"),
        new("Category", false, "Subject category. Empty is saved as General", "Subject category", "Subject"),
        new("Department", false, "Department section, for example CS. Empty is saved as General", "Dept"),
        new("Literature type", false, "For example Urdu or English. Empty is saved as General", "Literature category", "Literature"),
        new("Material type", false, $"One of: {string.Join(", ", Enum.GetNames<MaterialType>())}. Empty is Book", "Type"),
        new("ISBN", false, "10 or 13 characters"),
        new("ISSN", false, "8 characters, for journals and magazines"),
        new("Edition", false, ""),
        new("Publication year", false, "For example 2019", "Year", "Publishing year"),
        new("Language", false, "Empty is English"),
        new("Call number", false, "", "Call no"),
        new("Dewey number", false, "", "Dewey", "DDC", "Classification number", "Class no"),
        new("Price", false, "In rupees", "Purchase price", "Price Rs"),
        new("Purchase date", false, "For example 2024-03-31. Empty is today", "Date of purchase"),
        new("Supplier", false, "", "Vendor"),
        new("Library", false, "Library room or hall, for example Library 1", "Library no", "Library number", "Floor"),
        new("Rack", false, "", "Rack no", "Rack number", "Almirah"),
        new("Shelf", false, "", "Shelf no", "Shelf number"),
        new("Copies", false, "Only without an accession number: how many copies to add. Empty is 1", "No of copies", "Quantity")
    ];

    public static IReadOnlyList<ImportColumn> Students =>
    [
        new("Registration number", true, "Numbers only", "Registration no", "Reg no", "Reg number", "Registration"),
        new("Name", true, "", "Student name", "Full name"),
        new("Program", true, $"One of: {string.Join(", ", LibraryValidator.Programs)}", "Programme", "Degree"),
        new("Department", true, Departments, "Dept"),
        new("Batch", false, "For example 2023"),
        new("Roll number", false, "Empty uses the registration number", "Roll no"),
        new("Admission number", false, "", "Admission no"),
        new("Father name", false, "", "Fathers name", "Father"),
        new("Semester", false, "For example 7th"),
        new("Session", false, "Morning or Evening", "Shift"),
        new("CNIC", false, "13 digits, with or without dashes"),
        new("Email", false, "", "Email address"),
        new("Phone", false, "", "Phone number", "Mobile", "Mobile no", "Contact", "Contact no"),
        new("Address", false, "")
    ];

    public static IReadOnlyList<ImportColumn> FacultyAndStaff =>
    [
        new("Personnel number", true, "P number. Visiting faculty and guests may leave it empty when the CNIC is filled", "Personnel no", "Employee no", "Employee id", "Staff no"),
        new("Name", true, "", "Full name", "Member name"),
        new("Department", true, Departments, "Dept"),
        new("Designation", true, "", "Post"),
        new("Category", false, "One of: Permanent faculty, Visiting faculty, Staff, Guest. Empty is Permanent faculty", "Type", "Faculty type"),
        new("CNIC", false, "13 digits, with or without dashes"),
        new("Email", false, "", "Email address"),
        new("Phone", false, "", "Phone number", "Mobile", "Mobile no", "Contact", "Contact no"),
        new("Joining date", false, "For example 2020-08-15. Empty is today", "Date of joining"),
        new("Address", false, "")
    ];

    public static IReadOnlyList<ImportColumn> For(ImportKind kind) => kind switch
    {
        ImportKind.Books => Books,
        ImportKind.Students => Students,
        ImportKind.FacultyAndStaff => FacultyAndStaff,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>Compares headings by their letters and digits only.</summary>
    public static string Normalize(string heading) =>
        string.Concat(heading.Where(char.IsLetterOrDigit)).ToLowerInvariant();
}
