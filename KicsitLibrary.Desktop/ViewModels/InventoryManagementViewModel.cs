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
    public partial class InventoryManagementViewModel : PageViewModel, INavigationTarget, IFinancialYearAware
    {
        private const string LoadFailure = "The inventory could not be loaded.";

        private readonly IInventoryService _service;
        private readonly IPageExportService _exportService;
        private readonly IUserPromptService _promptService;
        private bool _isReady;

        public PagedList<InventoryItemListItem> Items { get; } = new();
        public IReadOnlyList<string> TypeOptions { get; } =
            [MemberOptions.Any, .. Enum.GetNames<InventoryItemType>().Select(Labels.Split)];
        public IReadOnlyList<string> YearOptions => FinancialYearSelector.Current.FilterYears;

        [ObservableProperty] private InventoryStatusSummary _summary = new();
        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string _selectedType = MemberOptions.Any;
        [ObservableProperty] private string _selectedYear = FinancialYearSelector.AllYears;
        [ObservableProperty] private string _condition = string.Empty;
        [ObservableProperty] private string _location = string.Empty;
        [ObservableProperty] private bool _damagedOnly;
        [ObservableProperty] private bool _lowQuantityOnly;
        [ObservableProperty] private bool _showArchived;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(EditCommand))]
        [NotifyCanExecuteChangedFor(nameof(AdjustCommand))]
        [NotifyCanExecuteChangedFor(nameof(ViewDetailsCommand))]
        [NotifyCanExecuteChangedFor(nameof(MarkDamagedCommand))]
        [NotifyCanExecuteChangedFor(nameof(MarkRepairedCommand))]
        [NotifyCanExecuteChangedFor(nameof(ArchiveCommand))]
        [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
        private InventoryItemListItem? _selectedItem;

        [ObservableProperty] private string _quantity = "1";

        public InventoryManagementViewModel(
            IInventoryService service,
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

        public Task ApplyFinancialYearAsync(string financialYear)
        {
            SelectedYear = financialYear;
            return Task.CompletedTask;
        }

        partial void OnSearchTextChanged(string value) => FilterChanged();
        partial void OnSelectedTypeChanged(string value) => FilterChanged();
        partial void OnSelectedYearChanged(string value) => FilterChanged();
        partial void OnConditionChanged(string value) => FilterChanged();
        partial void OnLocationChanged(string value) => FilterChanged();
        partial void OnDamagedOnlyChanged(bool value) => FilterChanged();
        partial void OnLowQuantityOnlyChanged(bool value) => FilterChanged();
        partial void OnShowArchivedChanged(bool value) => FilterChanged();

        private void FilterChanged()
        {
            if (_isReady)
            {
                _ = RunDelayedAsync(LoadAsync, LoadFailure);
            }
        }

        [RelayCommand]
        public Task RefreshAsync() => RunAsync(LoadAsync, LoadFailure);

        private InventoryItemType? TypeFilter =>
            Enum.TryParse<InventoryItemType>(SelectedType.Replace(" ", string.Empty), true, out var type) ? type : null;

        private (DateTime? From, DateTime? To) YearRange =>
            FinancialYearState.TryGetRange(SelectedYear, out var from, out var to) ? (from, to) : (null, null);

        private async Task LoadAsync()
        {
            var selectedId = SelectedItem?.InventoryItemId;
            Items.Load(await _service.GetInventoryItemsAsync(new InventoryFilter
            {
                SearchText = SearchText,
                ItemType = TypeFilter,
                Condition = Condition,
                Location = Location,
                DamagedOnly = DamagedOnly,
                LowQuantityOnly = LowQuantityOnly,
                IncludeDeleted = ShowArchived,
                FromDate = YearRange.From,
                ToDate = YearRange.To
            }));
            SelectedItem = Items.Items.FirstOrDefault(item => item.InventoryItemId == selectedId);
            Summary = await _service.GetInventorySummaryAsync();
        }

        [RelayCommand]
        private Task ClearFiltersAsync()
        {
            _isReady = false;
            SearchText = Condition = Location = string.Empty;
            SelectedType = MemberOptions.Any;
            SelectedYear = FinancialYearSelector.AllYears;
            DamagedOnly = LowQuantityOnly = ShowArchived = false;
            _isReady = true;
            return RefreshAsync();
        }

        private bool HasSelection() => SelectedItem != null;
        private bool IsActive() => SelectedItem != null && !IsArchived();
        private bool IsArchived() => SelectedItem?.Status == "Deleted";

        [RelayCommand]
        private Task AddAsync() => ShowFormAsync(null, "The item was added.");

        [RelayCommand(CanExecute = nameof(IsActive))]
        private Task EditAsync() => ShowFormAsync(SelectedItem!.InventoryItemId, "The item was updated.");

        private async Task ShowFormAsync(int? id, string message)
        {
            var form = new InventoryItemFormViewModel(_service);
            await RunAsync(() => form.LoadAsync(id), "The item could not be opened.");
            if (ErrorMessage.Length == 0 && DialogHost.ShowDialog(new InventoryItemFormWindow { DataContext = form }))
            {
                await RefreshAsync();
                StatusMessage = message;
            }
        }

        [RelayCommand(CanExecute = nameof(IsActive))]
        private async Task AdjustAsync()
        {
            var form = new InventoryAdjustmentViewModel(_service, SelectedItem!);
            if (DialogHost.ShowDialog(new InventoryAdjustmentWindow { DataContext = form }))
            {
                await RefreshAsync();
                StatusMessage = "The quantities were adjusted.";
            }
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private async Task ViewDetailsAsync()
        {
            InventoryItemDetails? item = null;
            await RunAsync(
                async () => item = await _service.GetInventoryItemDetailsAsync(SelectedItem!.InventoryItemId),
                "The item could not be opened.");
            if (item != null)
            {
                _promptService.ShowSlip("Inventory Item", new List<SlipLine>
                {
                    new("Item", item.ItemName),
                    new("Type", Labels.Split(item.ItemType.ToString())),
                    new("Total quantity", item.Quantity.ToString()),
                    new("Available", item.AvailableQuantity.ToString()),
                    new("Damaged", item.DamagedQuantity.ToString()),
                    new("Location", item.Location),
                    new("Condition", item.Condition),
                    new("Purchase date", item.PurchaseDate.ToString("dd-MMM-yyyy")),
                    new("Purchase price", $"Rs. {item.PurchasePrice:N0}"),
                    new("Supplier", item.Supplier),
                    new("Remarks", item.Remarks),
                    new("Recorded by", item.CreatedBy)
                }.Where(line => !string.IsNullOrWhiteSpace(line.Value)).ToList());
            }
        }

        [RelayCommand(CanExecute = nameof(IsActive))]
        private Task MarkDamagedAsync() => ChangeQuantityAsync(
            "Mark as damaged", "will be marked as damaged", "was marked as damaged", _service.MarkInventoryDamagedAsync);

        [RelayCommand(CanExecute = nameof(IsActive))]
        private Task MarkRepairedAsync() => ChangeQuantityAsync(
            "Mark as repaired", "will return to the available stock", "returned to the available stock", _service.MarkInventoryRepairedAsync);

        private Task ChangeQuantityAsync(
            string title,
            string effect,
            string outcome,
            Func<int, int, string, System.Threading.CancellationToken, Task<InventoryActionResult>> operation)
        {
            if (!int.TryParse(Quantity, out var quantity) || quantity <= 0)
            {
                Report(false, "Enter a quantity of 1 or more.");
                return Task.CompletedTask;
            }

            var item = SelectedItem!;
            var reason = _promptService.AskForText(title, $"{quantity} of {item.ItemName} {effect}.", "Reason", title);
            return reason == null
                ? Task.CompletedTask
                : RunActionAsync(() => operation(item.InventoryItemId, quantity, reason, default), $"{quantity} of {item.ItemName} {outcome}.");
        }

        [RelayCommand(CanExecute = nameof(IsActive))]
        private Task ArchiveAsync()
        {
            var item = SelectedItem!;
            var reason = _promptService.AskForText(
                "Archive item", $"{item.ItemName} will leave the active inventory.", "Reason", "Archive", isDangerous: true);
            return reason == null
                ? Task.CompletedTask
                : RunActionAsync(() => _service.SoftDeleteInventoryItemAsync(item.InventoryItemId, reason), $"{item.ItemName} was archived.");
        }

        [RelayCommand(CanExecute = nameof(IsArchived))]
        private Task RestoreAsync()
        {
            var item = SelectedItem!;
            var reason = _promptService.AskForText(
                "Restore item", $"{item.ItemName} will return to the active inventory.", "Reason", "Restore");
            return reason == null
                ? Task.CompletedTask
                : RunActionAsync(() => _service.RestoreInventoryItemAsync(item.InventoryItemId, reason), $"{item.ItemName} was restored.");
        }

        private Task RunActionAsync(Func<Task<InventoryActionResult>> action, string successMessage) => RunAsync(async () =>
        {
            var result = await action();
            await LoadAsync();
            Report(result.Succeeded, successMessage, result.ErrorMessage);
        }, "The item was not changed.");

        [RelayCommand]
        private Task ExportAsync(string format) => RunAsync(async () =>
        {
            var result = await _exportService.ExportReportAsync(
                "inventory",
                [
                    Filter("SearchText", "Search", ReportFilterType.Text, SearchText),
                    Filter("ItemType", "Item type", ReportFilterType.Enum, TypeFilter?.ToString()),
                    Filter("Condition", "Condition", ReportFilterType.Text, Condition),
                    Filter("Location", "Location", ReportFilterType.Text, Location),
                    Filter("DateRange", "Purchase date", ReportFilterType.DateRange, YearRange.From, YearRange.To)
                ],
                Enum.Parse<ReportFormat>(format));
            Report(result.Succeeded, result.Message, result.ErrorMessage);
        }, "The inventory was not exported.");

        private static ReportFilter Filter(string key, string label, ReportFilterType type, object? value, object? second = null) =>
            new() { Key = key, Label = label, Type = type, Value = value, SecondaryValue = second };
    }
}
