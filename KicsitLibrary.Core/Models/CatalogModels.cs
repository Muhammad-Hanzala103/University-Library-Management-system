using System;
using System.Collections.Generic;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;

namespace KicsitLibrary.Core.Models
{
    public enum CatalogSort
    {
        Title,
        NewestFirst,
        PublicationYear
    }

    public sealed class CatalogSearch
    {
        /// <summary>Matches title, subtitle, author, ISBN, ISSN, accession number and catalog code.</summary>
        public string? Text { get; set; }
        public MaterialType? MaterialType { get; set; }
        public int? AuthorId { get; set; }
        public int? CategoryId { get; set; }
        public int? DepartmentCategoryId { get; set; }
        public int? PublisherId { get; set; }
        public bool AvailableOnly { get; set; }

        /// <summary>Only titles bought on or after this day.</summary>
        public DateTime? PurchasedSince { get; set; }
        public CatalogSort Sort { get; set; } = CatalogSort.Title;
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 25;
    }

    public sealed class CatalogPage
    {
        public IReadOnlyList<BookMaster> Items { get; init; } = [];
        public int TotalCount { get; init; }
        public int Page { get; init; }
        public int PageCount { get; init; }
    }
}
