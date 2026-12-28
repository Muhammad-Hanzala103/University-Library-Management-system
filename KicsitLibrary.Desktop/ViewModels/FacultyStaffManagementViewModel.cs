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
    public partial class FacultyStaffManagementViewModel : PageViewModel, INavigationTarget
    {
        private readonly IConsumerService _consumerService;
        private readonly IAuthenticationService _authService;
        private readonly IPermissionService _permissionService;
        private readonly IRecordDetailsService _recordService;
        private readonly IUserPromptService _promptService;
        private const string LoadFailure = "Members could not be loaded.";
        private bool _isReady;

        public PagedList<FacultyStaff> Members { get; } = new();
        public IReadOnlyList<string> Departments { get; } = [MemberOptions.Any, .. LibraryValidator.Departments];
        public IReadOnlyList<string> Categories { get; } = [MemberOptions.Any, "Permanent faculty", "Visiting faculty", "Staff", "Guest"];
        public IReadOnlyList<string> AccountStates => MemberOptions.AccountStates;

        [ObservableProperty] private string _searchQuery = string.Empty;
        [ObservableProperty] private string _selectedDepartment = MemberOptions.Any;
        [ObservableProperty] private string _selectedCategory = MemberOptions.Any;
        [ObservableProperty] private string _selectedAccountState = MemberOptions.Any;
        [ObservableProperty] private bool _canManage;

        public FacultyStaffManagementViewModel(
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
        partial void OnSelectedDepartmentChanged(string value) => FilterChanged();
        partial void OnSelectedCategoryChanged(string value) => FilterChanged();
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
            var category = Categories.ToList().IndexOf(SelectedCategory) - 1;
            Members.Load(await _consumerService.SearchFacultyStaffAsync(
                SearchQuery,
                category < 0 ? null : (FacultyType)category,
                MemberOptions.Selected(SelectedDepartment),
                MemberOptions.State(SelectedAccountState)));
        }

        [RelayCommand]
        private async Task ClearFiltersAsync()
        {
            _isReady = false;
            SearchQuery = string.Empty;
            SelectedCategory = SelectedDepartment = SelectedAccountState = MemberOptions.Any;
            _isReady = true;
            await SearchAsync();
        }

        [RelayCommand]
        private Task AddMemberAsync() => ShowFormAsync(null, "The member was added.");

        [RelayCommand]
        private Task EditMemberAsync(FacultyStaff? member) =>
            member == null ? Task.CompletedTask : ShowFormAsync(member.Id, "The member was updated.");

        private async Task ShowFormAsync(int? memberId, string message)
        {
            if (await _recordService.ShowFacultyFormAsync(memberId))
            {
                await SearchAsync();
                StatusMessage = message;
            }
        }

        [RelayCommand]
        private void ViewProfile(FacultyStaff? member)
        {
            if (member != null)
            {
                _recordService.OpenMemberProfile(member.Id, MemberType.FacultyStaff);
            }
        }

        [RelayCommand]
        private async Task DeleteMemberAsync(FacultyStaff? member)
        {
            if (member == null)
            {
                return;
            }

            var reason = _promptService.AskForText(
                "Archive member",
                $"{member.Name} will leave the active list. Loan and fine history is kept.",
                "Reason",
                "Archive",
                isDangerous: true);
            if (reason == null)
            {
                return;
            }

            await RunAsync(async () =>
            {
                await _consumerService.DeleteFacultyStaffAsync(member.Id, reason, _authService.RequireUserId());
                await LoadAsync();
                StatusMessage = $"{member.Name} was archived.";
            }, $"{member.Name} was not archived.");
        }
    }
}
