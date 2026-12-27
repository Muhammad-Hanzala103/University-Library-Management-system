using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class VisitRecordsViewModel : PageViewModel, INavigationTarget
    {
        private readonly IConsumerService _consumerService;
        private readonly IAuthenticationService _authService;
        private readonly IRecordDetailsService _recordService;
        private readonly IUserPromptService _promptService;
        private IReadOnlyList<VisitorFeedback> _allFeedback = [];

        public PagedList<VisitRecord> Visits { get; } = new();
        public PagedList<VisitorFeedback> Feedback { get; } = new();
        public IReadOnlyList<string> FeedbackStates { get; } = [MemberOptions.Any, "New", "Reviewed", "Closed"];

        [ObservableProperty] private int _selectedTab;
        [ObservableProperty] private string _searchOrganization = string.Empty;
        [ObservableProperty] private DateTime? _searchDate;
        [ObservableProperty] private string _searchPurpose = string.Empty;
        [ObservableProperty] private string _feedbackSearch = string.Empty;
        [ObservableProperty] private string _selectedFeedbackState = MemberOptions.Any;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(MarkReviewedCommand))]
        [NotifyCanExecuteChangedFor(nameof(CloseFeedbackCommand))]
        private VisitorFeedback? _selectedFeedback;

        public VisitRecordsViewModel(
            IConsumerService consumerService,
            IAuthenticationService authService,
            IRecordDetailsService recordService,
            IUserPromptService promptService)
        {
            _consumerService = consumerService ?? throw new ArgumentNullException(nameof(consumerService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _recordService = recordService ?? throw new ArgumentNullException(nameof(recordService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
        }

        public async Task OnNavigatedToAsync(object? parameter)
        {
            SelectedTab = parameter as string == ViewNames.VisitorFeedback ? 1 : 0;
            await SearchAsync();
        }

        partial void OnFeedbackSearchChanged(string value) => FilterFeedback();
        partial void OnSelectedFeedbackStateChanged(string value) => FilterFeedback();

        [RelayCommand]
        public Task SearchAsync() => RunAsync(LoadAsync, "The visitor records could not be loaded.");

        private async Task LoadAsync()
        {
            Visits.Load(await _consumerService.SearchVisitRecordsAsync(SearchOrganization, SearchDate, SearchPurpose));
            _allFeedback = (await _consumerService.GetAllVisitorFeedbacksAsync()).ToList();
            FilterFeedback();
        }

        private void FilterFeedback()
        {
            var term = FeedbackSearch.Trim();
            Feedback.Load(_allFeedback.Where(item =>
                (SelectedFeedbackState == MemberOptions.Any || item.Status == SelectedFeedbackState) &&
                (term.Length == 0 ||
                 item.VisitorName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                 item.FeedbackText.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                 item.VisitPurpose.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                 (item.Phone?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                 (item.CNIC?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))));
        }

        [RelayCommand]
        private async Task ClearFiltersAsync()
        {
            SearchOrganization = SearchPurpose = FeedbackSearch = string.Empty;
            SearchDate = null;
            SelectedFeedbackState = MemberOptions.Any;
            await SearchAsync();
        }

        [RelayCommand]
        private Task AddVisitAsync() => ShowVisitAsync(null, "The visit was recorded.");

        [RelayCommand]
        private Task EditVisitAsync(VisitRecord? record) =>
            record == null ? Task.CompletedTask : ShowVisitAsync(record.Id, "The visit was updated.");

        private async Task ShowVisitAsync(int? id, string message)
        {
            if (await _recordService.ShowVisitFormAsync(id))
            {
                await SearchAsync();
                StatusMessage = message;
            }
        }

        [RelayCommand]
        private Task RecordExitAsync(VisitRecord? record) => record == null
            ? Task.CompletedTask
            : RunAsync(async () =>
            {
                var current = await _consumerService.GetVisitRecordByIdAsync(record.Id) ??
                              throw new InvalidOperationException("The visit was not found.");
                if (current.ExitTime.HasValue)
                {
                    throw new InvalidOperationException("The exit time is already recorded.");
                }

                current.ExitTime = DateTime.Now;
                current.UpdatedByUserId = _authService.RequireUserId();
                await _consumerService.UpdateVisitRecordAsync(current);
                await LoadAsync();
                StatusMessage = $"Exit of {current.VisitNumber} was recorded.";
            }, "The exit time was not recorded.");

        [RelayCommand]
        private Task DeleteVisitAsync(VisitRecord? record)
        {
            if (record == null)
            {
                return Task.CompletedTask;
            }

            var reason = _promptService.AskForText(
                "Archive visit",
                $"Visit {record.VisitNumber} will leave the list.",
                "Reason",
                "Archive",
                isDangerous: true);
            return reason == null
                ? Task.CompletedTask
                : RunAsync(async () =>
                {
                    await _consumerService.DeleteVisitRecordAsync(record.Id, reason, _authService.RequireUserId());
                    await LoadAsync();
                    StatusMessage = $"Visit {record.VisitNumber} was archived.";
                }, "The visit was not archived.");
        }

        [RelayCommand]
        private Task AddFeedbackAsync() => ShowFeedbackAsync(null, "The feedback was saved.");

        [RelayCommand]
        private Task EditFeedbackAsync(VisitorFeedback? feedback) =>
            feedback == null ? Task.CompletedTask : ShowFeedbackAsync(feedback, "The feedback was updated.");

        private async Task ShowFeedbackAsync(VisitorFeedback? feedback, string message)
        {
            if (_recordService.ShowFeedbackForm(feedback))
            {
                await SearchAsync();
                StatusMessage = message;
            }
        }

        private bool CanReview() => SelectedFeedback?.Status == "New";
        private bool CanCloseFeedback() => SelectedFeedback is { Status: not "Closed" };

        [RelayCommand(CanExecute = nameof(CanReview))]
        private Task MarkReviewedAsync() => ChangeFeedbackAsync("Reviewed", "Review feedback", "Mark reviewed");

        [RelayCommand(CanExecute = nameof(CanCloseFeedback))]
        private Task CloseFeedbackAsync() => ChangeFeedbackAsync("Closed", "Close feedback", "Close feedback");

        private Task ChangeFeedbackAsync(string state, string title, string action)
        {
            var feedback = SelectedFeedback!;
            var remarks = _promptService.AskForText(title, $"Feedback from {feedback.VisitorName}.", "Remarks", action);
            return remarks == null
                ? Task.CompletedTask
                : RunAsync(async () =>
                {
                    feedback.Status = state;
                    feedback.ReviewedRemarks = remarks;
                    feedback.ReviewedByUserId = _authService.RequireUserId();
                    await _consumerService.UpdateVisitorFeedbackAsync(feedback);
                    await LoadAsync();
                    StatusMessage = $"The feedback is now {state.ToLowerInvariant()}.";
                }, "The feedback was not updated.");
        }
    }
}
