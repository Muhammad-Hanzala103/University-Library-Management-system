using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KicsitLibrary.Core.Helpers
{
    /// <summary>
    /// The place for backups, reports, certificates and uploaded documents. This is the Documents folder of the user.
    /// Windows can forbid a program to write there (Controlled folder access of Windows Security). The files then go
    /// to a folder beside the program, or to the application data of the user when that is not allowed either.
    /// </summary>
    public static class UserFiles
    {
        public const string FallbackFolderName = "Library Files";
        private static readonly Lazy<string> ChosenRoot = new(() => Choose(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            [
                Path.Combine(AppContext.BaseDirectory, FallbackFolderName),
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    ProductBrand.Name,
                    FallbackFolderName)
            ],
            CanWrite));

        public static string Root => ChosenRoot.Value;

        /// <summary>A fallback that is already in use stays in use, so the files never spread over two places.</summary>
        internal static string Choose(string documents, IReadOnlyList<string> fallbacks, Func<string, bool> canWrite) =>
            fallbacks.FirstOrDefault(Directory.Exists) ??
            (canWrite(documents) ? documents : fallbacks.FirstOrDefault(canWrite) ?? documents);

        internal static bool CanWrite(string folder)
        {
            if (string.IsNullOrEmpty(folder))
            {
                return false;
            }

            try
            {
                Directory.CreateDirectory(folder);
                using var probe = new FileStream(
                    Path.Combine(folder, $"{Guid.NewGuid():N}.tmp"),
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    1,
                    FileOptions.DeleteOnClose);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        /// Creates a folder and proves that files can be saved in it. Windows reports a forbidden folder as a file
        /// that was not found, which helps nobody.
        /// </summary>
        public static void EnsureFolder(string folder)
        {
            if (!CanWrite(folder))
            {
                throw new IOException(
                    $"This program cannot save files in {folder}. Choose another folder, or allow the program in " +
                    "Windows Security under Ransomware protection.");
            }
        }
    }
}
