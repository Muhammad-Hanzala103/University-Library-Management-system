using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;
using KicsitLibrary.Reports.Models;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class StockVerificationViewModel : PageViewModel, INavigationTarget
    {
        private const string LoadFailure = "The stock verification could not be loaded.";

        private readonly IStockVerificationService _service;
        private readonly IPageExportService _exportService;
        private readonly IUserPromptService _promptService;
        private int? _sessionId;
        private bool _isReady;

        public PagedList<StockVerificationItem> Items { get; } = new();
        public IReadOnlyList<BookStatus> ActualStatuses { get; } =
        [
            BookStatus.Available, BookStatus.Issued, BookStatus.Reserved, BookStatus.Lost,
            BookStatus.Damaged, BookStatus.Missing, BookStatus.UnderRepair
        ];
        public IReadOnlyList<string> ViewOptions { get; } = [MemberOptions.Any, "Not verified", "Mismatch"];

        [ObservableProperty] private StockVerificationSummary _summary = new();
        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string _category = string.Empty;
        [ObservableProperty] private string _department = string.Empty;
        [ObservableProperty] private string _rack = string.Empty;
        [ObservableProperty] private string _shelf = string.Empty;
        [ObservableProperty] private string _selectedView = MemberOptions.Any;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
        [NotifyCanExecuteChangedFor(nameof(ReconcileCommand))]
        [NotifyPropertyChangedFor(nameof(HasSelection))]
        private StockVerificationItem? _selectedItem;

        [ObservableProperty] private BookStatus _actualStatus = BookStatus.Available;
        [ObservableProperty] private string _remarks = string.Empty;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(MarkRemainingMissingCommand))]
        [NotifyCanExecuteChangedFor(nameof(CompleteSessionCommand))]
        [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
        private bool _hasSession;

        public bool HasSelection => SelectedItem != null;

        public StockVerificationViewModel(
            IStockVerificationService service,
            IPageExportService exportService,
            IUserPromptService promptService)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
        }

        public Task OnNavigatedToAsync(object? parameter)
        {
            _isReady = true;
            return RefreshAsync();
        }

        partial void OnSearchTextChanged(string value) => FilterChanged();
        partial void OnCategoryChanged(string value) => FilterChanged();
        partial void OnDepartmentChanged(string value) => FilterChanged();
        partial void OnRackChanged(string value) => FilterChanged();
        partial void OnShelfChanged(string value) => FilterChanged();
        partial void OnSelectedViewChanged(string value) => FilterChanged();

        private void FilterChanged()
        {
            if (_isReady)
            {
                _ = RunDelayedAsync(LoadAsync, LoadFailure);
            }
        }

        partial void OnSelectedItemChanged(StockVerificationItem? value)
        {
            if (value != null)
            {
                // Most copies are where they should be, so the expected state is proposed.
                ActualStatus = value.ActualStatus ?? (ActualStatuses.Contains(value.ExpectedStatus) ? value.ExpectedStatus : BookStatus.Missing);
                Remarks = value.VerificationRemarks;
            }
        }

        [RelayCommand]
        public Task RefreshAsync() => RunAsync(LoadAsync, LoadFailure);

        private async Task LoadAsync()
        {
            var selectedId = SelectedItem?.BookCopyId;
            var items = await _service.GetStockVerificationItemsAsync(new StockVerificationFilter
            {
                SessionId = _sessionId,
                SearchText = SearchText,
                Category = Category,
                Department = Department,
                Rack = Rack,
                Shelf = Shelf,
                MismatchedOnly = SelectedView == "Mismatch",
                UnverifiedOnly = SelectedView == "Not verified"
            });
            _sessionId ??= items.FirstOrDefault()?.SessionId;
            HasSession = _sessionId.HasValue;
            Items.Load(items);
            SelectedItem = Items.Items.FirstOrDefault(item => item.BookCopyId == selectedId);
            if (_sessionId is { } id)
            {
                Summary = await _service.GetStockVerificationSummaryAsync(id);
            }
        }

        [RelayCommand]
        private Task ClearFiltersAsync()
        {
            _isReady = false;
            SearchText = Category = Department = Rack = Shelf = string.Empty;
            SelectedView = MemberOptions.Any;
            _isReady = true;
            return RefreshAsync();
        }

        [RelayCommand]
        private Task StartSessionAsync()
        {
            var remarks = _promptService.AskForText(
                "Start stock verification",
                "Every copy is added to a new list with its current status. Only one verification can be open.",
                "Title or remarks",
                "Start");
            return remarks == null
                ? Task.CompletedTask
                : RunAsync(async () =>
                {
                    var result = await _service.StartVerificationSessionAsync(remarks);
                    if (result.Succeeded)
                    {
                        _sessionId = result.Session!.StockVerificationSessionId;
                        await LoadAsync();
                    }

                    Report(result.Succeeded, result.Message, result.ErrorMessage);
                }, "The verification was not started.");
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private Task VerifyAsync() => RunActionAsync(() => _service.VerifyBookCopyAsync(
            SelectedItem!.SessionId, SelectedItem.BookCopyId, ActualStatus, Remarks, false, string.Empty));

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private Task ReconcileAsync()
        {
            var item = SelectedItem!;
            var reason = _promptService.AskForText(
                "Update the catalog",
                $"Copy {item.AccessionNumber} will change from {item.ExpectedStatus} to {ActualStatus} in the catalog.",
                "Reason",
                "Update copy",
                isDangerous: true);
            return reason == null
                ? Task.CompletedTask
                : RunActionAsync(() => _service.VerifyBookCopyAsync(
                    item.SessionId,
                    item.BookCopyId,
                    ActualStatus,
                    string.IsNullOrWhiteSpace(Remarks) ? reason : Remarks,
                    true,
                    reason));
        }

        [RelayCommand(CanExecute = nameof(HasSession))]
        private Task MarkRemainingMissingAsync()
        {
            var remarks = _promptService.AskForText(
                "Mark remaining copies as missing",
                $"{Summary.UnverifiedCount} copies were not verified. Those on loan are confirmed and the others are recorded as missing. The catalog does not change.",
                "Remarks",
                "Mark as missing",
                isDangerous: true);
            return remarks == null
                ? Task.CompletedTask
                : RunActionAsync(() => _service.BulkMarkUnverifiedAsync(_sessionId!.Value, remarks));
        }

        [RelayCommand(CanExecute = nameof(HasSession))]
        private Task CompleteSessionAsync() =>
            _promptService.Confirm(
                "Complete verification",
                $"{Summary.UnverifiedCount} copies are not verified and {Summary.MismatchedCount} have a mismatch. A completed verification cannot be changed.",
                "Complete")
                ? RunActionAsync(() => _service.CompleteVerificationSessionAsync(_sessionId!.Value, string.Empty))
                : Task.CompletedTask;

        private Task RunActionAsync(Func<Task<StockVerificationResult>> action) => RunAsync(async () =>
        {
            var result = await action();
            await LoadAsync();
            Report(result.Succeeded, result.Message, result.ErrorMessage);
        }, "The verification was not changed.");

        [RelayCommand(CanExecute = nameof(HasSession))]
        private Task ExportAsync(string format) => RunAsync(async () =>
        {
            var result = await _exportService.ExportReportAsync("stock-verification", [], Enum.Parse<ReportFormat>(format));
            Report(result.Succeeded, result.Message, result.ErrorMessage);
        }, "The verification was not exported.");
    }
}
