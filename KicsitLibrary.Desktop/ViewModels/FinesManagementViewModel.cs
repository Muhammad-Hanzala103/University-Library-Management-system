using System;
using System.Collections.Generic;
using System.Globalization;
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
using KicsitLibrary.Reports.Models;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class FinesManagementViewModel : PageViewModel, INavigationTarget, IFinancialYearAware
    {
        private const string LoadFailure = "The fines could not be loaded.";
        private const string Outstanding = "Outstanding";

        private readonly IFineService _fineService;
        private readonly IRecordDetailsService _recordService;
        private readonly IUserPromptService _promptService;
        private readonly IPageExportService _exportService;
        private IReadOnlyList<FineListItem> _items = [];
        private bool _isReady;

        public PagedList<FineListItem> Fines { get; } = new();
        public IReadOnlyList<string> StatusOptions { get; } = [Outstanding, MemberOptions.Any, .. Enum.GetNames<FineStatus>()];
        public IReadOnlyList<string> MaterialOptions { get; } = [MemberOptions.Any, .. Enum.GetNames<MaterialType>()];
        public IReadOnlyList<string> DepartmentOptions { get; } = [MemberOptions.Any, .. LibraryValidator.Departments];
        public IReadOnlyList<string> YearOptions => FinancialYearSelector.Current.FilterYears;

        [ObservableProperty] private FineSummary _summary = new();
        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string _selectedStatus = Outstanding;
        [ObservableProperty] private string _selectedMaterial = MemberOptions.Any;
        [ObservableProperty] private string _selectedDepartment = MemberOptions.Any;
        [ObservableProperty] private string _selectedYear = FinancialYearSelector.AllYears;
        [ObservableProperty] private DateTime? _fromDate;
        [ObservableProperty] private DateTime? _toDate;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelection))]
        [NotifyPropertyChangedFor(nameof(IsOutstanding))]
        [NotifyCanExecuteChangedFor(nameof(CollectPaymentCommand))]
        [NotifyCanExecuteChangedFor(nameof(WaiveCommand))]
        [NotifyCanExecuteChangedFor(nameof(SendReminderCommand))]
        [NotifyCanExecuteChangedFor(nameof(PrintReceiptCommand))]
        [NotifyCanExecuteChangedFor(nameof(OpenProfileCommand))]
        private FineListItem? _selectedFine;

        [ObservableProperty] private string _amount = string.Empty;
        [ObservableProperty] private string _remarks = string.Empty;

        public bool HasSelection => SelectedFine != null;
        public bool IsOutstanding => SelectedFine?.IsOutstanding == true;

        public FinesManagementViewModel(
            IFineService fineService,
            IRecordDetailsService recordService,
            IUserPromptService promptService,
            IPageExportService exportService)
        {
            _fineService = fineService ?? throw new ArgumentNullException(nameof(fineService));
            _recordService = recordService ?? throw new ArgumentNullException(nameof(recordService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
            _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
        }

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
        partial void OnSelectedStatusChanged(string value) => FilterChanged();
        partial void OnSelectedMaterialChanged(string value) => FilterChanged();
        partial void OnSelectedDepartmentChanged(string value) => FilterChanged();
        partial void OnSelectedYearChanged(string value) => FilterChanged();
        partial void OnFromDateChanged(DateTime? value) => FilterChanged();
        partial void OnToDateChanged(DateTime? value) => FilterChanged();

        private void FilterChanged()
        {
            if (_isReady)
            {
                _ = RunDelayedAsync(LoadAsync, LoadFailure);
            }
        }

        partial void OnSelectedFineChanged(FineListItem? value)
        {
            Amount = value?.RemainingAmount.ToString("0.##", CultureInfo.InvariantCulture) ?? string.Empty;
            Remarks = string.Empty;
        }

        [RelayCommand]
        public Task RefreshAsync() => RunAsync(LoadAsync, LoadFailure);

        private async Task LoadAsync()
        {
            var selectedId = SelectedFine?.FineId;
            _items = await _fineService.SearchAsync(new FineFilter
            {
                SearchText = SearchText,
                Department = MemberOptions.Selected(SelectedDepartment),
                FromDate = FromDate,
                ToDate = ToDate,
                FinancialYear = SelectedYear == FinancialYearSelector.AllYears ? null : SelectedYear,
                Status = Enum.TryParse<FineStatus>(SelectedStatus, out var status) ? status : null,
                MaterialType = Enum.TryParse<MaterialType>(SelectedMaterial, out var type) ? type : null,
                OutstandingOnly = SelectedStatus == Outstanding
            });
            Fines.Load(_items);
            SelectedFine = Fines.Items.FirstOrDefault(item => item.FineId == selectedId);
            Summary = await _fineService.GetSummaryAsync();
        }

        [RelayCommand]
        private Task ClearFiltersAsync()
        {
            _isReady = false;
            SearchText = string.Empty;
            SelectedStatus = Outstanding;
            SelectedMaterial = SelectedDepartment = MemberOptions.Any;
            SelectedYear = FinancialYearSelector.AllYears;
            FromDate = ToDate = null;
            _isReady = true;
            return RefreshAsync();
        }

        private bool TryReadAmount(out decimal amount)
        {
            var balance = SelectedFine!.RemainingAmount;
            if (decimal.TryParse(Amount, NumberStyles.Number, CultureInfo.InvariantCulture, out amount) &&
                amount > 0 && amount <= balance)
            {
                return true;
            }

            StatusMessage = string.Empty;
            ErrorMessage = $"Enter an amount from 1 to {balance:N0}.";
            return false;
        }

        [RelayCommand(CanExecute = nameof(IsOutstanding))]
        private async Task CollectPaymentAsync()
        {
            var fine = SelectedFine!;
            if (!TryReadAmount(out var amount) ||
                !_promptService.Confirm(
                    "Collect payment",
                    $"Record Rs. {amount:N0} received from {fine.MemberName} for {fine.FineNumber}?",
                    "Record payment"))
            {
                return;
            }

            FineReceipt? receipt = null;
            await RunAsync(async () =>
            {
                var result = await _fineService.CollectPaymentAsync(fine.FineId, amount, Remarks);
                receipt = result.Receipt;
                await LoadAsync();
                Report(result.Succeeded, result.Message);
            }, "The payment was not recorded.");
            if (receipt != null)
            {
                ShowReceipt(receipt);
            }
        }

        [RelayCommand(CanExecute = nameof(IsOutstanding))]
        private async Task WaiveAsync()
        {
            var fine = SelectedFine!;
            if (!TryReadAmount(out var amount))
            {
                return;
            }

            var reason = _promptService.AskForText(
                "Waive fine",
                $"Waive Rs. {amount:N0} of {fine.FineNumber} for {fine.MemberName}? This is recorded in the activity log.",
                "Reason",
                "Waive fine",
                isDangerous: true);
            if (reason != null)
            {
                await RunAsync(async () =>
                {
                    var result = await _fineService.WaiveAsync(fine.FineId, amount, reason);
                    await LoadAsync();
                    Report(result.Succeeded, result.Message);
                }, "The fine was not waived.");
            }
        }

        [RelayCommand(CanExecute = nameof(IsOutstanding))]
        private Task SendReminderAsync() => RunAsync(async () =>
        {
            var result = await _fineService.SendReminderAsync(SelectedFine!.FineId);
            await LoadAsync();
            Report(result.Succeeded, result.Message);
        }, "The reminder was not sent.");

        private bool CanPrintReceipt() => SelectedFine?.PaidAmount > 0;

        [RelayCommand(CanExecute = nameof(CanPrintReceipt))]
        private async Task PrintReceiptAsync()
        {
            FineReceipt? receipt = null;
            await RunAsync(
                async () => receipt = await _fineService.GetLatestReceiptAsync(SelectedFine!.FineId),
                "The receipt could not be loaded.");
            if (receipt != null)
            {
                ShowReceipt(receipt);
            }
        }

        private void ShowReceipt(FineReceipt receipt) => _promptService.ShowSlip("Fine Receipt",
        [
            new("Receipt number", receipt.ReceiptNumber),
            new("Fine number", receipt.FineNumber),
            new("Member", receipt.MemberName),
            new("Member number", receipt.MemberNumber),
            new("Material", receipt.MaterialTitle),
            new("Accession number", receipt.AccessionNumber),
            new("Fine amount", $"Rs. {receipt.FineAmount:N0}"),
            new("Amount received", $"Rs. {receipt.AmountPaid:N0}"),
            new("Balance", $"Rs. {receipt.BalanceAfterPayment:N0}"),
            new("Payment date", receipt.PaidAt.ToString("dd-MMM-yyyy hh:mm tt")),
            new("Received by", receipt.CollectedBy)
        ]);

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private void OpenProfile() => _recordService.OpenMemberProfile(SelectedFine!.MemberId, SelectedFine.MemberType);

        [RelayCommand]
        private Task ExportAsync(string format) => RunAsync(async () =>
        {
            var result = await _exportService.ExportRowsAsync(
                "Fines",
                ExportColumns.Select(column => new ReportColumn { Key = column.Header, Header = column.Header }).ToList(),
                _items.Select(item =>
                {
                    var row = new ReportRow();
                    foreach (var column in ExportColumns)
                    {
                        row[column.Header] = column.Value(item);
                    }

                    return row;
                }).ToList(),
                DescribeFilters(),
                Enum.Parse<ReportFormat>(format));
            Report(result.Succeeded, result.Message, result.ErrorMessage);
        }, "The fines were not exported.");

        private List<string> DescribeFilters()
        {
            var filters = new List<string> { $"Status: {SelectedStatus}", $"Financial year: {SelectedYear}" };
            if (SelectedDepartment != MemberOptions.Any) filters.Add($"Department: {SelectedDepartment}");
            if (SelectedMaterial != MemberOptions.Any) filters.Add($"Material: {SelectedMaterial}");
            if (FromDate.HasValue) filters.Add($"From: {FromDate:dd-MMM-yyyy}");
            if (ToDate.HasValue) filters.Add($"To: {ToDate:dd-MMM-yyyy}");
            if (!string.IsNullOrWhiteSpace(SearchText)) filters.Add($"Search: {SearchText.Trim()}");
            return filters;
        }

        private static readonly (string Header, Func<FineListItem, object?> Value)[] ExportColumns =
        [
            ("Fine Number", item => item.FineNumber),
            ("Member", item => item.MemberName),
            ("Member Number", item => item.MemberNumber),
            ("Department", item => item.Department),
            ("Accession Number", item => item.AccessionNumber),
            ("Material", item => item.MaterialTitle),
            ("Due Date", item => item.DueDate),
            ("Return Date", item => item.ReturnDate),
            ("Days Overdue", item => item.DaysOverdue),
            ("Fine", item => item.FineAmount),
            ("Paid", item => item.PaidAmount),
            ("Waived", item => item.WaivedAmount),
            ("Balance", item => item.RemainingAmount),
            ("Status", item => item.Status.ToString())
        ];
    }
}
