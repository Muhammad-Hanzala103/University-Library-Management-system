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

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class ReservationManagementViewModel : PageViewModel, INavigationTarget
    {
        private const string LoadFailure = "The reservations could not be loaded.";

        private static readonly Dictionary<string, ReservationStatus> StatusByName = new()
        {
            ["Active"] = ReservationStatus.Pending,
            ["Ready for Pickup"] = ReservationStatus.Available,
            ["Expired"] = ReservationStatus.Expired,
            ["Cancelled"] = ReservationStatus.Cancelled,
            ["Completed"] = ReservationStatus.Issued
        };

        private readonly IReservationService _reservationService;
        private readonly IReservationDialogService _dialogService;
        private readonly IRecordDetailsService _recordService;
        private readonly IUserPromptService _promptService;
        private bool _isReady;

        public PagedList<ReservationQueueItem> Reservations { get; } = new();
        public IReadOnlyList<string> StatusOptions { get; } = [MemberOptions.Any, .. StatusByName.Keys];
        public IReadOnlyList<string> CategoryOptions { get; } = [MemberOptions.Any, .. MemberCategory.All.Select(item => item.Name)];

        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string _selectedStatus = MemberOptions.Any;
        [ObservableProperty] private string _selectedCategory = MemberOptions.Any;
        [ObservableProperty] private DateTime? _fromDate;
        [ObservableProperty] private DateTime? _toDate;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelection))]
        [NotifyCanExecuteChangedFor(nameof(CancelReservationCommand))]
        [NotifyCanExecuteChangedFor(nameof(ExpireReservationCommand))]
        [NotifyCanExecuteChangedFor(nameof(MarkReadyCommand))]
        [NotifyCanExecuteChangedFor(nameof(NotifyMemberCommand))]
        [NotifyCanExecuteChangedFor(nameof(IssueReservationCommand))]
        [NotifyCanExecuteChangedFor(nameof(ViewQueueCommand))]
        [NotifyCanExecuteChangedFor(nameof(OpenProfileCommand))]
        private ReservationQueueItem? _selectedReservation;

        public bool HasSelection => SelectedReservation != null;

        public ReservationManagementViewModel(
            IReservationService reservationService,
            IReservationDialogService dialogService,
            IRecordDetailsService recordService,
            IUserPromptService promptService)
        {
            _reservationService = reservationService ?? throw new ArgumentNullException(nameof(reservationService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _recordService = recordService ?? throw new ArgumentNullException(nameof(recordService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
        }

        public async Task OnNavigatedToAsync(object? parameter)
        {
            _isReady = true;
            await RefreshAsync();
            if (parameter is ReservationRequest request)
            {
                await CreateAsync(request);
            }
        }

        partial void OnSearchTextChanged(string value) => FilterChanged();
        partial void OnSelectedStatusChanged(string value) => FilterChanged();
        partial void OnSelectedCategoryChanged(string value) => FilterChanged();
        partial void OnFromDateChanged(DateTime? value) => FilterChanged();
        partial void OnToDateChanged(DateTime? value) => FilterChanged();

        private void FilterChanged()
        {
            if (_isReady)
            {
                _ = RunDelayedAsync(LoadAsync, LoadFailure);
            }
        }

        /// <summary>Expires old reservations and holds free copies before the list is read.</summary>
        [RelayCommand]
        public Task RefreshAsync() => RunAsync(async () =>
        {
            var expired = await _reservationService.ExpireOldReservationsAsync();
            var held = await _reservationService.ProcessQueuesAsync();
            await LoadAsync();
            if (expired > 0 || held > 0)
            {
                StatusMessage = $"{expired} reservation(s) expired and {held} copy(ies) were set aside for waiting members.";
            }
        }, LoadFailure);

        private async Task LoadAsync()
        {
            var selectedId = SelectedReservation?.ReservationId;
            Reservations.Load(await _reservationService.GetReservationsAsync(
                SearchText,
                StatusByName.TryGetValue(SelectedStatus, out var status) ? status : null,
                MemberCategory.All.FirstOrDefault(item => item.Name == SelectedCategory)?.Type,
                FromDate,
                ToDate));
            SelectedReservation = Reservations.Items.FirstOrDefault(item => item.ReservationId == selectedId);
        }

        [RelayCommand]
        private Task ClearFiltersAsync()
        {
            _isReady = false;
            SearchText = string.Empty;
            SelectedStatus = SelectedCategory = MemberOptions.Any;
            FromDate = ToDate = null;
            _isReady = true;
            return RunAsync(LoadAsync, LoadFailure);
        }

        [RelayCommand]
        private Task NewReservationAsync() => CreateAsync(null);

        private async Task CreateAsync(ReservationRequest? request)
        {
            var message = await _dialogService.ShowCreateAsync(request);
            if (message != null)
            {
                await RefreshAsync();
                StatusMessage = message;
            }
        }

        private bool IsOpen() => SelectedReservation?.Status is ReservationStatus.Pending or ReservationStatus.Available;
        private bool IsWaiting() => SelectedReservation?.Status == ReservationStatus.Pending;
        private bool IsReadyForPickup() => SelectedReservation?.Status == ReservationStatus.Available;

        [RelayCommand(CanExecute = nameof(IsOpen))]
        private Task CancelReservationAsync() =>
            CloseAsync("Cancel reservation", "cancelled", _reservationService.CancelReservationAsync);

        [RelayCommand(CanExecute = nameof(IsOpen))]
        private Task ExpireReservationAsync() =>
            CloseAsync("Expire reservation", "marked as expired", _reservationService.ExpireReservationAsync);

        private Task CloseAsync(
            string title,
            string outcome,
            Func<int, string, System.Threading.CancellationToken, Task<ReservationActionResult>> operation)
        {
            var item = SelectedReservation!;
            var reason = _promptService.AskForText(
                title,
                $"{item.ReservationNumber} of {item.MemberName} will be {outcome}.",
                "Reason",
                title,
                isDangerous: true);
            return reason == null
                ? Task.CompletedTask
                : RunActionAsync(() => operation(item.ReservationId, reason, default));
        }

        [RelayCommand(CanExecute = nameof(IsWaiting))]
        private Task MarkReadyAsync() => RunActionAsync(async () =>
            await _reservationService.MarkReservationAvailableAsync(SelectedReservation!.BookMasterId));

        [RelayCommand(CanExecute = nameof(IsReadyForPickup))]
        private Task NotifyMemberAsync() =>
            RunActionAsync(() => _reservationService.NotifyMemberAsync(SelectedReservation!.ReservationId));

        [RelayCommand(CanExecute = nameof(IsOpen))]
        private Task IssueReservationAsync()
        {
            var item = SelectedReservation!;
            return _promptService.Confirm(
                "Issue reserved material",
                $"Issue {item.BookTitle} to {item.MemberName}?",
                "Issue material")
                ? RunActionAsync(async () => await _reservationService.FulfillReservationAsync(item.ReservationId))
                : Task.CompletedTask;
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private Task ViewQueueAsync() =>
            _dialogService.ShowQueueAsync(SelectedReservation!.BookMasterId, SelectedReservation.BookTitle);

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private void OpenProfile() =>
            _recordService.OpenMemberProfile(SelectedReservation!.MemberId, SelectedReservation.MemberType);

        private Task RunActionAsync(Func<Task<ReservationActionResult>> action) => RunAsync(async () =>
        {
            var result = await action();
            await LoadAsync();
            StatusMessage = result.Succeeded ? result.Message : string.Empty;
            ErrorMessage = result.Succeeded ? string.Empty : result.ErrorMessage ?? result.Message;
        }, "The reservation was not changed.");
    }
}
