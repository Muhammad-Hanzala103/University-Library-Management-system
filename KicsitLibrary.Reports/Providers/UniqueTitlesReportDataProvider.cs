using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Data;
using KicsitLibrary.Reports.Models;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Reports.Providers
{
    /// <summary>One row for each title. A title counts once, even when the library owns a hundred copies of it.</summary>
    public sealed class UniqueTitlesReportDataProvider(KicsitLibraryDbContext context) : ReportDataProviderBase(context)
    {
        private static readonly ReportDefinition ReportDefinition = new()
        {
            Key = ReportKeys.UniqueTitles,
            Title = "Unique Titles Report",
            Description = "Every title once, with its number of copies and a count for each department.",
            Category = "Catalog Reports",
            Columns =
            [
                Column("Code", "Catalog Code"),
                Column("Title", "Title"),
                Column("Author", "Author"),
                Column("Edition", "Edition"),
                Column("Publisher", "Publisher"),
                Column("Department", "Department"),
                Column("Category", "Category"),
                Column("LiteratureCategory", "Literature Category"),
                Column("StandardNumber", "ISBN / ISSN"),
                Column("Copies", "Copies"),
                Column("Available", "Available")
            ],
            Filters =
            [
                Filter(ReportFilterKeys.SearchText, "Search Text", ReportFilterType.Text),
                Filter(ReportFilterKeys.Department, "Department", ReportFilterType.Text),
                Filter(ReportFilterKeys.Category, "Category", ReportFilterType.Text),
                Filter(ReportFilterKeys.LiteratureCategory, "Literature Category", ReportFilterType.Text)
            ]
        };

        public override ReportDefinition Definition => ReportDefinition;

        public override async Task<ReportResult> GenerateAsync(
            IReadOnlyCollection<ReportFilter> filters,
            string generatedBy,
            CancellationToken cancellationToken = default)
        {
            var titles = await Context.BookMasters.AsNoTracking()
                .Select(book => new
                {
                    book.Id,
                    book.UniqueTitleNumber,
                    book.Title,
                    book.Edition,
                    StandardNumber = book.ISBN ?? book.ISSN,
                    Publisher = book.Publisher.Name,
                    Department = book.DepartmentCategory.Name,
                    Category = book.Category.Name,
                    LiteratureCategory = book.LiteratureCategory.Name
                })
                .ToListAsync(cancellationToken);
            var authors = (await Context.BookAuthors.AsNoTracking()
                    .Select(item => new { item.BookMasterId, item.Author.Name })
                    .ToListAsync(cancellationToken))
                .ToLookup(item => item.BookMasterId, item => item.Name);
            var copies = await Context.BookCopies.AsNoTracking()
                .GroupBy(copy => copy.BookMasterId)
                .Select(group => new
                {
                    group.Key,
                    Total = group.Count(),
                    Available = group.Count(copy => copy.AvailabilityStatus == BookStatus.Available)
                })
                .ToDictionaryAsync(item => item.Key, cancellationToken);

            var search = FilterReader.Text(filters, ReportFilterKeys.SearchText);
            var department = FilterReader.Text(filters, ReportFilterKeys.Department);
            var category = FilterReader.Text(filters, ReportFilterKeys.Category);
            var literature = FilterReader.Text(filters, ReportFilterKeys.LiteratureCategory);
            var rows = titles
                .Select(book => (Book: book, Author: string.Join(", ", authors[book.Id].Order()), Copies: copies.GetValueOrDefault(book.Id)))
                .Where(item =>
                    TextMatches(search, item.Book.Title, item.Author, item.Book.StandardNumber, item.Book.UniqueTitleNumber) &&
                    Same(department, item.Book.Department) &&
                    Same(category, item.Book.Category) &&
                    Same(literature, item.Book.LiteratureCategory))
                .OrderBy(item => item.Book.Department, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Book.Title, StringComparer.OrdinalIgnoreCase)
                .Select(item => Row(
                    ("Code", item.Book.UniqueTitleNumber),
                    ("Title", item.Book.Title),
                    ("Author", item.Author),
                    ("Edition", item.Book.Edition),
                    ("Publisher", item.Book.Publisher),
                    ("Department", item.Book.Department),
                    ("Category", item.Book.Category),
                    ("LiteratureCategory", item.Book.LiteratureCategory),
                    ("StandardNumber", item.Book.StandardNumber),
                    ("Copies", item.Copies?.Total ?? 0),
                    ("Available", item.Copies?.Available ?? 0)))
                .ToList();

            var summary = new Dictionary<string, string>
            {
                ["Unique Titles"] = rows.Count.ToString(),
                ["Copies"] = rows.Sum(row => Convert.ToInt32(row["Copies"])).ToString()
            };
            foreach (var group in rows.GroupBy(row => row["Department"]?.ToString() ?? string.Empty).OrderByDescending(group => group.Count()).Take(6))
            {
                summary[$"{group.Key} Titles"] = group.Count().ToString();
            }

            return await CreateResultAsync(filters, generatedBy, rows, summary, cancellationToken);
        }

        private static bool Same(string? filter, string? value) =>
            string.IsNullOrWhiteSpace(filter) || string.Equals(filter.Trim(), value, StringComparison.OrdinalIgnoreCase);
    }
}
