using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class StudentsManagementViewModel : PageViewModel, INavigationTarget
    {
        private readonly IConsumerService _consumerService;
        private readonly IAuthenticationService _authService;
        private readonly IPermissionService _permissionService;
        private readonly IRecordDetailsService _recordService;
        private readonly IUserPromptService _promptService;
        private const string LoadFailure = "Students could not be loaded.";
        private bool _isReady;

        public PagedList<Student> Students { get; } = new();
        public IReadOnlyList<string> Programs { get; } = [MemberOptions.Any, .. LibraryValidator.Programs];
        public IReadOnlyList<string> Departments { get; } = [MemberOptions.Any, .. LibraryValidator.Departments];
        public IReadOnlyList<string> Batches { get; } = [MemberOptions.Any, .. MemberOptions.Batches];
        public IReadOnlyList<string> ClearanceStates { get; } = [MemberOptions.Any, "Not cleared", "Cleared"];
        public IReadOnlyList<string> AccountStates => MemberOptions.StudentStateFilter;

        [ObservableProperty] private string _searchQuery = string.Empty;
        [ObservableProperty] private string _selectedProgram = MemberOptions.Any;
        [ObservableProperty] private string _selectedDepartment = MemberOptions.Any;
        [ObservableProperty] private string _selectedBatch = MemberOptions.Any;
        [ObservableProperty] private string _selectedClearance = MemberOptions.Any;
        [ObservableProperty] private string _selectedAccountState = MemberOptions.Any;
        [ObservableProperty] private bool _canManage;

        public StudentsManagementViewModel(
            IConsumerService consumerService,
            IAuthenticationService authService,
            IPermissionService permissionService,
            IRecordDetailsService recordService,
            IUserPromptService promptService)
        {
            _consumerService = consumerService ?? throw new ArgumentNullException(nameof(consumerService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
            _recordService = recordService ?? throw new ArgumentNullException(nameof(recordService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
        }

        public async Task OnNavigatedToAsync(object? parameter)
        {
            CanManage = await _permissionService.HasAnyAsync(Permissions.ManageMembers);
            _isReady = true;
            await SearchAsync();
        }

        partial void OnSearchQueryChanged(string value) => FilterChanged();
        partial void OnSelectedProgramChanged(string value) => FilterChanged();
        partial void OnSelectedDepartmentChanged(string value) => FilterChanged();
        partial void OnSelectedBatchChanged(string value) => FilterChanged();
        partial void OnSelectedClearanceChanged(string value) => FilterChanged();
        partial void OnSelectedAccountStateChanged(string value) => FilterChanged();

        private void FilterChanged()
        {
            if (_isReady)
            {
                _ = RunDelayedAsync(LoadAsync, LoadFailure);
            }
        }

        [RelayCommand]
        public Task SearchAsync() => RunAsync(LoadAsync, LoadFailure);

        private async Task LoadAsync()
        {
            ClearanceStatus? clearance = SelectedClearance switch
            {
                "Cleared" => ClearanceStatus.Cleared,
                "Not cleared" => ClearanceStatus.NotCleared,
                _ => null
            };
            var state = MemberOptions.Selected(SelectedAccountState);
            Students.Load((await _consumerService.SearchStudentsAsync(
                SearchQuery,
                MemberOptions.Selected(SelectedProgram),
                MemberOptions.Selected(SelectedDepartment),
                MemberOptions.Selected(SelectedBatch),
                clearance,
                null)).Where(student => state == null || student.AccountState == state));
        }

        [RelayCommand]
        private async Task ClearFiltersAsync()
        {
            _isReady = false;
            SearchQuery = string.Empty;
            SelectedProgram = SelectedDepartment = SelectedBatch = SelectedClearance = SelectedAccountState = MemberOptions.Any;
            _isReady = true;
            await SearchAsync();
        }

        /// <summary>Shows what will happen first, because a promotion changes many students at once.</summary>
        [RelayCommand]
        private Task PromoteSemestersAsync() => RunAsync(async () =>
        {
            var userId = _authService.RequireUserId();
            var plan = await _consumerService.PromoteSemestersAsync(userId, checkOnly: true);
            if (plan.Promoted == 0)
            {
                ErrorMessage = "No active student can move to a next semester.";
                return;
            }

            var previous = plan.PreviousPromotion is { } last
                ? $" The last promotion was on {last.ToLocalTime():dd-MMM-yyyy}."
                : string.Empty;
            var warning = plan.PreviousPromotion > DateTime.UtcNow.AddMonths(-4)
                ? " That is less than four months ago. Promote again only when a new semester really started."
                : string.Empty;
            var skipped = new List<string>();
            if (plan.Frozen > 0) skipped.Add($"{plan.Frozen} frozen");
            if (plan.LastSemester > 0) skipped.Add($"{plan.LastSemester} in the last semester");
            if (plan.NotActive > 0) skipped.Add($"{plan.NotActive} cleared, left or inactive");
            if (plan.Unreadable > 0) skipped.Add($"{plan.Unreadable} without a readable semester");
            var unchanged = skipped.Count == 0 ? string.Empty : $" Unchanged: {string.Join(", ", skipped)}.";
            if (!_promptService.Confirm(
                    "Promote semesters",
                    $"{plan.Promoted} student(s) will move to the next semester.{unchanged}{previous}{warning}",
                    "Promote",
                    isDangerous: warning.Length > 0))
            {
                return;
            }

            var result = await _consumerService.PromoteSemestersAsync(userId, checkOnly: false);
            await LoadAsync();
            StatusMessage = $"{result.Promoted} student(s) moved to the next semester.";
        }, "The semesters were not changed.");

        [RelayCommand]
        private Task AddStudentAsync() => ShowFormAsync(null, "The student was added.");

        [RelayCommand]
        private Task EditStudentAsync(Student? student) =>
            student == null ? Task.CompletedTask : ShowFormAsync(student.Id, "The student was updated.");

        private async Task ShowFormAsync(int? studentId, string message)
        {
            if (await _recordService.ShowStudentFormAsync(studentId))
            {
                await SearchAsync();
                StatusMessage = message;
            }
        }

        [RelayCommand]
        private void ViewProfile(Student? student)
        {
            if (student != null)
            {
                _recordService.OpenMemberProfile(student.Id, MemberType.Student);
            }
        }

        [RelayCommand]
        private async Task DeleteStudentAsync(Student? student)
        {
            if (student == null)
            {
                return;
            }

            var reason = _promptService.AskForText(
                "Archive student",
                $"{student.Name} will leave the active list. Loan and fine history is kept.",
                "Reason",
                "Archive",
                isDangerous: true);
            if (reason == null)
            {
                return;
            }

            await RunAsync(async () =>
            {
                await _consumerService.DeleteStudentAsync(student.Id, reason, _authService.RequireUserId());
                await LoadAsync();
                StatusMessage = $"{student.Name} was archived.";
            }, $"{student.Name} was not archived.");
        }
    }
}
