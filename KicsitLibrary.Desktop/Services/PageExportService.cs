using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Reports.Contracts;
using KicsitLibrary.Reports.Models;

namespace KicsitLibrary.Desktop.Services
{
    /// <summary>Exports the records of a page with the report exporters.</summary>
    public interface IPageExportService
    {
        Task<ReportExportResult> ExportReportAsync(string reportKey, IReadOnlyCollection<ReportFilter> filters, ReportFormat format);

        /// <summary>Exports exactly the rows that are shown on the page.</summary>
        Task<ReportExportResult> ExportRowsAsync(
            string title,
            IReadOnlyList<ReportColumn> columns,
            IReadOnlyList<ReportRow> rows,
            IReadOnlyList<string> appliedFilters,
            ReportFormat format);
    }

    public sealed class PageExportService(
        IReportService reportService,
        IReportExportService exportService,
        IAuthenticationService authenticationService) : IPageExportService
    {
        private string UserName => authenticationService.CurrentUser?.FullName ?? string.Empty;

        public async Task<ReportExportResult> ExportReportAsync(
            string reportKey,
            IReadOnlyCollection<ReportFilter> filters,
            ReportFormat format) =>
            await ExportAsync(await reportService.GenerateAsync(reportKey, filters, UserName), format);

        public Task<ReportExportResult> ExportRowsAsync(
            string title,
            IReadOnlyList<ReportColumn> columns,
            IReadOnlyList<ReportRow> rows,
            IReadOnlyList<string> appliedFilters,
            ReportFormat format) =>
            ExportAsync(
                new ReportResult
                {
                    ReportTitle = title,
                    InstitutionName = UiPreferences.Current.OrganizationName,
                    GeneratedAt = DateTime.UtcNow,
                    GeneratedBy = UserName,
                    AppliedFilters = appliedFilters,
                    Columns = columns,
                    Rows = rows,
                    TotalCount = rows.Count,
                    SummaryItems = new Dictionary<string, string> { ["Total Records"] = rows.Count.ToString() }
                },
                format);

        private Task<ReportExportResult> ExportAsync(ReportResult report, ReportFormat format) =>
            exportService.ExportAsync(report, new ReportExportRequest { Format = format }, authenticationService.CurrentUser?.Id);
    }
}
