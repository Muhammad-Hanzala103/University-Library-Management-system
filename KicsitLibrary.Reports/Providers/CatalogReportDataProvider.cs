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
    public sealed class CatalogReportDataProvider : ReportDataProviderBase
    {
        private static readonly ReportDefinition ReportDefinition = new()
        {
            Key = ReportKeys.Catalog,
            Title = "Library Catalog Report",
            Description = "Physical library copies with catalog and shelf metadata.",
            Category = "Catalog Reports",
            Columns =
            [
                Column("AccessionNumber", "Accession Number"),
                Column("Title", "Title"),
                Column("Author", "Author"),
                Column("Publisher", "Publisher"),
                Column("Category", "Category"),
                Column("Department", "Department"),
                Column("LiteratureCategory", "Literature Category"),
                Column("ISBN", "ISBN"),
                Column("ISSN", "ISSN"),
                Column("Status", "Status"),
                Column("Rack", "Rack"),
                Column("Shelf", "Shelf")
            ],
            Filters =
            [
                Filter(ReportFilterKeys.SearchText, "Search Text", ReportFilterType.Text),
                Filter(ReportFilterKeys.Category, "Category", ReportFilterType.Text),
                Filter(ReportFilterKeys.Department, "Department", ReportFilterType.Text),
                Filter(ReportFilterKeys.LiteratureCategory, "Literature Category", ReportFilterType.Text),
                Filter(ReportFilterKeys.Status, "Status", ReportFilterType.Enum, Enum.GetNames<BookStatus>()),
                Filter(ReportFilterKeys.Author, "Author", ReportFilterType.Text),
                Filter(ReportFilterKeys.Publisher, "Publisher", ReportFilterType.Text)
            ]
        };

        public CatalogReportDataProvider(KicsitLibraryDbContext context)
            : base(context)
        {
        }

        public override ReportDefinition Definition => ReportDefinition;

        public override async Task<ReportResult> GenerateAsync(
            IReadOnlyCollection<ReportFilter> filters,
            string generatedBy,
            CancellationToken cancellationToken = default)
        {
            // Titles are read once and shared by their copies.
            var books = await Context.BookMasters
                .AsNoTracking()
                .Select(book => new
                {
                    book.Id,
                    book.Title,
                    book.ISBN,
                    book.ISSN,
                    Publisher = book.Publisher.Name,
                    Category = book.Category.Name,
                    Department = book.DepartmentCategory.Name,
                    LiteratureCategory = book.LiteratureCategory.Name
                })
                .ToDictionaryAsync(book => book.Id, cancellationToken);
            var authors = (await Context.BookAuthors
                    .AsNoTracking()
                    .Select(item => new { item.BookMasterId, item.Author.Name })
                    .ToListAsync(cancellationToken))
                .Where(item => !string.IsNullOrEmpty(item.Name))
                .GroupBy(item => item.BookMasterId)
                .ToDictionary(group => group.Key, group => group.Select(item => item.Name).Order().ToArray());
            var copies = (await Context.BookCopies
                    .AsNoTracking()
                    .OrderBy(copy => copy.AccessionNumber)
                    .Select(copy => new { copy.BookMasterId, copy.AccessionNumber, copy.AvailabilityStatus, copy.RackNumber, copy.ShelfNumber })
                    .ToListAsync(cancellationToken))
                .Where(copy => books.ContainsKey(copy.BookMasterId))
                .Select(copy => (Copy: copy, Book: books[copy.BookMasterId], Authors: authors.GetValueOrDefault(copy.BookMasterId, [])));

            var search = FilterReader.Text(filters, ReportFilterKeys.SearchText);
            var category = FilterReader.Text(filters, ReportFilterKeys.Category);
            var department = FilterReader.Text(filters, ReportFilterKeys.Department);
            var literature = FilterReader.Text(filters, ReportFilterKeys.LiteratureCategory);
            var status = FilterReader.Text(filters, ReportFilterKeys.Status);
            var author = FilterReader.Text(filters, ReportFilterKeys.Author);
            var publisher = FilterReader.Text(filters, ReportFilterKeys.Publisher);

            var rows = copies
                .Where(item =>
                    Matches(search, item.Copy.AccessionNumber, item.Book.Title, item.Book.ISBN, item.Book.ISSN) &&
                    MatchesExact(category, item.Book.Category) &&
                    MatchesExact(department, item.Book.Department) &&
                    MatchesExact(literature, item.Book.LiteratureCategory) &&
                    MatchesExact(status, item.Copy.AvailabilityStatus.ToString()) &&
                    Matches(author, item.Authors) &&
                    Matches(publisher, item.Book.Publisher))
                .Select(item => Row(
                    ("AccessionNumber", item.Copy.AccessionNumber),
                    ("Title", item.Book.Title),
                    ("Author", string.Join(", ", item.Authors)),
                    ("Publisher", item.Book.Publisher ?? string.Empty),
                    ("Category", item.Book.Category ?? string.Empty),
                    ("Department", item.Book.Department ?? string.Empty),
                    ("LiteratureCategory", item.Book.LiteratureCategory ?? string.Empty),
                    ("ISBN", item.Book.ISBN),
                    ("ISSN", item.Book.ISSN),
                    ("Status", item.Copy.AvailabilityStatus.ToString()),
                    ("Rack", item.Copy.RackNumber),
                    ("Shelf", item.Copy.ShelfNumber)))
                .ToList();

            return await CreateResultAsync(
                filters,
                generatedBy,
                rows,
                new Dictionary<string, string>
                {
                    ["Total Copies"] = rows.Count.ToString(),
                    ["Available"] = rows.Count(row =>
                        Equals(row["Status"], BookStatus.Available.ToString())).ToString()
                },
                cancellationToken);
        }

        private static bool Matches(string? filter, params string?[] values)
        {
            return string.IsNullOrWhiteSpace(filter) ||
                values.Any(value =>
                    value?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true);
        }

        private static bool MatchesExact(string? filter, string? value)
        {
            return string.IsNullOrWhiteSpace(filter) ||
                string.Equals(filter, value, StringComparison.OrdinalIgnoreCase);
        }
    }
}
