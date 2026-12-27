using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Core.Interfaces
{
    /// <summary>Adds many books or members from an Excel or CSV file.</summary>
    public interface IImportService
    {
        IReadOnlyList<ImportColumn> GetColumns(ImportKind kind);

        /// <summary>Writes an empty Excel file with the expected columns and a guide.</summary>
        Task CreateTemplateAsync(ImportKind kind, string filePath, CancellationToken cancellationToken = default);

        /// <summary>Reads the file and reports every row without saving anything.</summary>
        Task<ImportResult> CheckAsync(ImportRequest request, CancellationToken cancellationToken = default);

        /// <summary>Checks the file again and saves the rows without problems, all together or not at all.</summary>
        Task<ImportResult> ImportAsync(ImportRequest request, int userId, CancellationToken cancellationToken = default);
    }
}
