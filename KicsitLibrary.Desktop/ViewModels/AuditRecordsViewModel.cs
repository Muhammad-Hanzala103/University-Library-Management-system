using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;
using KicsitLibrary.Desktop.Views;
using KicsitLibrary.Reports.Models;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class AuditRecordsViewModel : PageViewModel, INavigationTarget, IFinancialYearAware
    {
        private const string LoadFailure = "The audit records could not be loaded.";

        public static IReadOnlyList<string> AuditTypes { get; } =
        [
            "Internal Audit", "External Audit", "Financial Audit", "Stock Audit",
            "HEC Audit", "PEC Audit", "QEC Audit", "NCEAC Audit", "Other"
        ];

        private readonly IAuditRecordService _service;
        private readonly IPageExportService _exportService;
        private readonly IUserPromptService _promptService;
        private bool _isReady;

        public PagedList<AuditRecordListItem> AuditRecords { get; } = new();
        public IReadOnlyList<string> TypeOptions { get; } = [MemberOptions.Any, .. AuditTypes];
        public IReadOnlyList<string> StatusOptions { get; } =
            [MemberOptions.Any, .. Enum.GetNames<AuditStatus>().Select(Labels.Split)];
        public IReadOnlyList<string> YearOptions => FinancialYearSelector.Current.FilterYears;

        [ObservableProperty] private AuditStatusSummary _summary = new();
        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string _selectedType = MemberOptions.Any;
        [ObservableProperty] private string _selectedStatus = MemberOptions.Any;
        [ObservableProperty] private string _selectedYear = FinancialYearState.SelectedYear;
        [ObservableProperty] private DateTime? _fromDate;
        [ObservableProperty] private DateTime? _toDate;
        [ObservableProperty] private bool _pendingActionOnly;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(EditCommand))]
        [NotifyCanExecuteChangedFor(nameof(ViewDetailsCommand))]
        [NotifyCanExecuteChangedFor(nameof(AdvanceStatusCommand))]
        [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
        [NotifyPropertyChangedFor(nameof(NextStatusLabel))]
        private AuditRecordListItem? _selectedRecord;

        public AuditRecordsViewModel(
            IAuditRecordService service,
            IPageExportService exportService,
            IUserPromptService promptService)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
        }

        public string NextStatusLabel => NextStatus is { } next ? $"Mark {Labels.Split(next.ToString())}" : "Mark Next Status";

        private AuditStatus? NextStatus =>
            SelectedRecord is { Status: < AuditStatus.Closed } record ? record.Status + 1 : null;

        public Task OnNavigatedToAsync(object? parameter)
        {
            _isReady = true;
            return RefreshAsync();
        }

        public Task ApplyFinancialYearAsync(string financialYear)
        {
            SelectedYear = financialYear;
            return Task.CompletedTask;
        }

        partial void OnSearchTextChanged(string value) => FilterChanged();
        partial void OnSelectedTypeChanged(string value) => FilterChanged();
        partial void OnSelectedStatusChanged(string value) => FilterChanged();
        partial void OnSelectedYearChanged(string value) => FilterChanged();
        partial void OnFromDateChanged(DateTime? value) => FilterChanged();
        partial void OnToDateChanged(DateTime? value) => FilterChanged();
        partial void OnPendingActionOnlyChanged(bool value) => FilterChanged();

        private void FilterChanged()
        {
            if (_isReady)
            {
                _ = RunDelayedAsync(LoadAsync, LoadFailure);
            }
        }

        [RelayCommand]
        public Task RefreshAsync() => RunAsync(LoadAsync, LoadFailure);

        private string? YearFilter => SelectedYear == FinancialYearSelector.AllYears ? null : SelectedYear;
        private AuditStatus? StatusFilter =>
            Enum.TryParse<AuditStatus>(SelectedStatus.Replace(" ", string.Empty), true, out var status) ? status : null;

        private async Task LoadAsync()
        {
            var selectedId = SelectedRecord?.AuditRecordId;
            AuditRecords.Load(await _service.GetAuditRecordsAsync(new AuditRecordFilter
            {
                SearchText = SearchText,
                AuditType = MemberOptions.Selected(SelectedType),
                Status = StatusFilter,
                FinancialYear = YearFilter,
                FromDate = FromDate,
                ToDate = ToDate,
                PendingActionOnly = PendingActionOnly
            }));
            SelectedRecord = AuditRecords.Items.FirstOrDefault(item => item.AuditRecordId == selectedId);
            Summary = await _service.GetAuditStatusSummaryAsync();
        }

        [RelayCommand]
        private Task ClearFiltersAsync()
        {
            _isReady = false;
            SearchText = string.Empty;
            SelectedType = SelectedStatus = MemberOptions.Any;
            SelectedYear = FinancialYearSelector.AllYears;
            FromDate = ToDate = null;
            PendingActionOnly = false;
            _isReady = true;
            return RefreshAsync();
        }

        private bool HasSelection() => SelectedRecord != null;
        private bool HasNextStatus() => NextStatus != null;

        [RelayCommand]
        private Task AddAsync() => ShowFormAsync(null, "The audit record was added.");

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private Task EditAsync() => ShowFormAsync(SelectedRecord!.AuditRecordId, "The audit record was updated.");

        private async Task ShowFormAsync(int? id, string message)
        {
            var form = new AuditRecordFormViewModel(_service);
            if (await form.LoadAsync(id) is { } error)
            {
                Report(false, error);
                return;
            }

            if (DialogHost.ShowDialog(new AuditRecordFormWindow { DataContext = form }))
            {
                await RefreshAsync();
                StatusMessage = message;
            }
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private async Task ViewDetailsAsync()
        {
            AuditRecordDetails? details = null;
            await RunAsync(
                async () => details = await _service.GetAuditRecordDetailsAsync(SelectedRecord!.AuditRecordId),
                "The audit record could not be opened.");
            if (details == null)
            {
                return;
            }

            var lines = new List<SlipLine>
            {
                new("Audit number", details.AuditNumber),
                new("Audit type", details.AuditType),
                new("Audit date", details.AuditDate.ToString("dd-MMM-yyyy")),
                new("Financial year", details.FinancialYear),
                new("Status", Labels.Split(details.Status.ToString())),
                new("Responsible person", details.ResponsiblePerson),
                new("Inspection detail", details.InspectionDetail),
                new("Financial detail", details.FinancialDetail),
                new("Observations", details.Observations),
                new("Findings", details.Findings),
                new("Suggestions", details.Suggestions),
                new("Action required", details.ActionRequired),
                new("Action taken", details.ActionTaken),
                new("Remarks", details.Remarks),
                new("Recorded by", details.CreatedBy),
                new("Recorded on", details.CreatedAt.ToLocalTime().ToString("dd-MMM-yyyy hh:mm tt"))
            };
            lines.AddRange(details.Attachments.Select(file => new SlipLine("Attachment", file.FileName)));
            _promptService.ShowSlip("Audit Record", lines.Where(line => !string.IsNullOrWhiteSpace(line.Value)).ToList());
        }

        [RelayCommand(CanExecute = nameof(HasNextStatus))]
        private Task AdvanceStatusAsync()
        {
            var record = SelectedRecord!;
            var next = NextStatus!.Value;
            var remarks = _promptService.AskForText(
                "Change audit status",
                $"Audit {record.AuditNumber} will change from {Labels.Split(record.Status.ToString())} to {Labels.Split(next.ToString())}.",
                "Remarks",
                "Change status");
            return remarks == null
                ? Task.CompletedTask
                : RunActionAsync(() => _service.ChangeAuditStatusAsync(record.AuditRecordId, next, remarks));
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private Task DeleteAsync()
        {
            var record = SelectedRecord!;
            var reason = _promptService.AskForText(
                "Archive audit record",
                $"Audit {record.AuditNumber} will leave the list. Its number is not used again.",
                "Reason",
                "Archive",
                isDangerous: true);
            return reason == null
                ? Task.CompletedTask
                : RunActionAsync(() => _service.DeleteAuditRecordAsync(record.AuditRecordId, reason));
        }

        private Task RunActionAsync(Func<Task<AuditActionResult>> action) => RunAsync(async () =>
        {
            var result = await action();
            await LoadAsync();
            Report(result.Succeeded, result.Message, result.ErrorMessage);
        }, "The audit record was not changed.");

        [RelayCommand]
        private Task ExportAsync(string format) => RunAsync(async () =>
        {
            var result = await _exportService.ExportReportAsync(
                "audit",
                [
                    Filter("SearchText", "Search", ReportFilterType.Text, SearchText),
                    Filter("AuditType", "Audit type", ReportFilterType.Text, MemberOptions.Selected(SelectedType)),
                    Filter("Status", "Status", ReportFilterType.Enum, StatusFilter?.ToString()),
                    Filter("FinancialYear", "Financial year", ReportFilterType.Text, YearFilter),
                    Filter("DateRange", "Audit date", ReportFilterType.DateRange, FromDate, ToDate),
                    Filter("PendingActionOnly", "Pending action only", ReportFilterType.Boolean, PendingActionOnly)
                ],
                Enum.Parse<ReportFormat>(format));
            Report(result.Succeeded, result.Message, result.ErrorMessage);
        }, "The audit records were not exported.");

        private static ReportFilter Filter(string key, string label, ReportFilterType type, object? value, object? second = null) =>
            new() { Key = key, Label = label, Type = type, Value = value, SecondaryValue = second };
    }
}
