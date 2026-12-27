using System.Collections.Generic;
using System.Linq;

namespace KicsitLibrary.Core.Models
{
    public enum ImportKind
    {
        Books,
        Students,
        FacultyAndStaff
    }

    public enum ImportRowState
    {
        Ready,
        AlreadyExists,
        Problem
    }

    /// <summary>One column of an import file.</summary>
    public sealed record ImportColumn(string Name, bool IsRequired, string Help, params string[] OtherNames);

    /// <summary>What will happen, or has happened, with one row of the file.</summary>
    public sealed record ImportRow(int RowNumber, string Number, string Name, ImportRowState State, string Message);

    public sealed class ImportRequest
    {
        public ImportKind Kind { get; init; }
        public string FilePath { get; init; } = string.Empty;

        /// <summary>Adds unknown book categories instead of reporting them.</summary>
        public bool CreateMissingCategories { get; init; }
    }

    public sealed class ImportResult
    {
        /// <summary>False when the file could not be read or saved at all. The message says why.</summary>
        public bool Succeeded { get; init; }
        public string Message { get; init; } = string.Empty;
        public IReadOnlyList<ImportRow> Rows { get; init; } = [];

        /// <summary>Columns of the file that are not used, for example because of a typing mistake.</summary>
        public IReadOnlyList<string> UnknownColumns { get; init; } = [];

        public int ReadyCount => Count(ImportRowState.Ready);
        public int ExistingCount => Count(ImportRowState.AlreadyExists);
        public int ProblemCount => Count(ImportRowState.Problem);

        private int Count(ImportRowState state) => Rows.Count(row => row.State == state);
    }
}
