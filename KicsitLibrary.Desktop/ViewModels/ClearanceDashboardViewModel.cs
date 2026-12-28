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
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    public sealed class ClearanceRow
    {
        public ClearanceRow(Student student)
        {
            Member = new MemberCard(student);
            IsCleared = student.ClearanceStatus == ClearanceStatus.Cleared;
        }

        public ClearanceRow(FacultyStaff member)
        {
            Member = new MemberCard(member);
            IsCleared = member.ClearanceStatus == ClearanceStatus.Cleared;
        }

        public MemberCard Member { get; }
        public bool IsCleared { get; }
        public string State => IsCleared ? "Cleared" : "Not cleared";
    }

    /// <summary>Library clearance for students and for faculty and staff.</summary>
    public partial class ClearanceDashboardViewModel : PageViewModel, INavigationTarget
    {
        private const string LoadFailure = "The members could not be loaded.";

        private readonly IConsumerService _consumerService;
        private readonly IClearanceService _clearanceService;
        private readonly IRecordDetailsService _recordService;
        private readonly IUserPromptService _promptService;
        private bool _isReady;

        public PagedList<ClearanceRow> Members { get; } = new();
        public IReadOnlyList<MemberCategory> Categories => MemberCategory.All;
        public IReadOnlyList<string> DepartmentOptions { get; } = [MemberOptions.Any, .. LibraryValidator.Departments];
        public IReadOnlyList<string> StatusOptions { get; } = [MemberOptions.Any, "Not cleared", "Cleared"];

        [ObservableProperty] private MemberCategory _selectedCategory = MemberCategory.All[0];
        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string _selectedDepartment = MemberOptions.Any;
        [ObservableProperty] private string _selectedStatus = MemberOptions.Any;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelection))]
        [NotifyCanExecuteChangedFor(nameof(OpenProfileCommand))]
        [NotifyCanExecuteChangedFor(nameof(ShowHistoryCommand))]
        [NotifyCanExecuteChangedFor(nameof(RevokeCommand))]
        [NotifyCanExecuteChangedFor(nameof(CreateCertificateCommand))]
        [NotifyCanExecuteChangedFor(nameof(ApproveCommand))]
        private ClearanceRow? _selectedMember;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(ApproveCommand))]
        private ClearanceCheckResult? _checkResult;

        public bool HasSelection => SelectedMember != null;

        public ClearanceDashboardViewModel(
            IConsumerService consumerService,
            IClearanceService clearanceService,
            IRecordDetailsService recordService,
            IUserPromptService promptService)
        {
            _consumerService = consumerService ?? throw new ArgumentNullException(nameof(consumerService));
            _clearanceService = clearanceService ?? throw new ArgumentNullException(nameof(clearanceService));
            _recordService = recordService ?? throw new ArgumentNullException(nameof(recordService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
        }

        public Task OnNavigatedToAsync(object? parameter)
        {
            _isReady = true;
            return RefreshAsync();
        }

        partial void OnSelectedCategoryChanged(MemberCategory value) => FilterChanged();
        partial void OnSearchTextChanged(string value) => FilterChanged();
        partial void OnSelectedDepartmentChanged(string value) => FilterChanged();
        partial void OnSelectedStatusChanged(string value) => FilterChanged();

        private void FilterChanged()
        {
            if (_isReady)
            {
                _ = RunDelayedAsync(LoadAsync, LoadFailure);
            }
        }

        [RelayCommand]
        public Task RefreshAsync() => RunAsync(LoadAsync, LoadFailure);

        private async Task LoadAsync()
        {
            var selected = SelectedMember?.Member;
            var department = MemberOptions.Selected(SelectedDepartment);
            var rows = SelectedCategory.Type == MemberType.Student
                ? (await _consumerService.SearchStudentsAsync(SearchText, null, department, null, null, null))
                    .Select(item => new ClearanceRow(item))
                : (await _consumerService.SearchFacultyStaffAsync(SearchText, null, department, null))
                    .Select(item => new ClearanceRow(item));
            Members.Load(rows.Where(row => SelectedStatus == MemberOptions.Any || row.State == SelectedStatus));
            SelectedMember = Members.Items.FirstOrDefault(row => row.Member.Id == selected?.Id && row.Member.Type == selected.Type);
        }

        [RelayCommand]
        private Task ClearFiltersAsync()
        {
            _isReady = false;
            SearchText = string.Empty;
            SelectedDepartment = SelectedStatus = MemberOptions.Any;
            _isReady = true;
            return RefreshAsync();
        }

        partial void OnSelectedMemberChanged(ClearanceRow? value)
        {
            CheckResult = null;
            if (value != null && !IsBusy)
            {
                // The last message was about the member selected before.
                Report(true, string.Empty);
                _ = RunDelayedAsync(() => CheckAsync(value.Member), "The clearance could not be checked.");
            }
        }

        private async Task CheckAsync(MemberCard member)
        {
            var result = member.Type == MemberType.Student
                ? await _clearanceService.CheckStudentClearanceAsync(member.Id)
                : await _clearanceService.CheckFacultyStaffClearanceAsync(member.Id);
            if (SelectedMember?.Member.Id == member.Id)
            {
                CheckResult = result;
            }
        }

        private bool CanApprove() => SelectedMember?.IsCleared == false && CheckResult?.CanClear == true;
        private bool IsCleared() => SelectedMember?.IsCleared == true;

        [RelayCommand(CanExecute = nameof(CanApprove))]
        private Task ApproveAsync()
        {
            var member = SelectedMember!.Member;
            var remarks = _promptService.AskForText(
                "Approve clearance",
                $"{member.Name} will be cleared and cannot borrow until the clearance is revoked.",
                "Remarks",
                "Approve clearance");
            return remarks == null
                ? Task.CompletedTask
                : RunActionAsync(() => member.Type == MemberType.Student
                    ? _clearanceService.ApproveStudentClearanceAsync(member.Id, remarks)
                    : _clearanceService.ApproveFacultyStaffClearanceAsync(member.Id, remarks));
        }

        [RelayCommand(CanExecute = nameof(IsCleared))]
        private Task RevokeAsync()
        {
            var member = SelectedMember!.Member;
            var reason = _promptService.AskForText(
                "Revoke clearance",
                $"The clearance of {member.Name} will be removed.",
                "Reason",
                "Revoke clearance",
                isDangerous: true);
            return reason == null
                ? Task.CompletedTask
                : RunActionAsync(() => member.Type == MemberType.Student
                    ? _clearanceService.RevokeStudentClearanceAsync(member.Id, reason)
                    : _clearanceService.RevokeFacultyStaffClearanceAsync(member.Id, reason));
        }

        [RelayCommand(CanExecute = nameof(IsCleared))]
        private Task CreateCertificateAsync()
        {
            var member = SelectedMember!.Member;
            return RunActionAsync(() => _clearanceService.GenerateClearanceCertificateAsync(member.Type, member.Id));
        }

        private Task RunActionAsync(Func<Task<ClearanceActionResult>> action) => RunAsync(async () =>
        {
            var result = await action();
            await LoadAsync();
            if (SelectedMember != null)
            {
                await CheckAsync(SelectedMember.Member);
            }

            Report(
                result.Succeeded,
                result.Message,
                result.ErrorMessage);
        }, "The clearance was not changed.");

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private void OpenProfile() =>
            _recordService.OpenMemberProfile(SelectedMember!.Member.Id, SelectedMember.Member.Type);

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private async Task ShowHistoryAsync()
        {
            var member = SelectedMember!.Member;
            List<SlipLine>? lines = null;
            await RunAsync(async () =>
            {
                lines =
                [
                    new("Member", member.Name),
                    new("Member number", member.Number)
                ];
                foreach (var item in (await _clearanceService.GetClearanceHistoryAsync())
                             .Where(item => item.MemberType == member.Type && item.MemberId == member.Id))
                {
                    lines.Add(SlipLine.Heading(item.Action));
                    lines.Add(new SlipLine("Date", item.PerformedAt.ToString("dd-MMM-yyyy hh:mm tt")));
                    lines.Add(new SlipLine("By", item.PerformedBy));
                    lines.Add(new SlipLine("Remarks", item.Remarks));
                }
            }, "The clearance history could not be loaded.");
            if (lines is { Count: 2 })
            {
                StatusMessage = $"{member.Name} has no clearance history.";
            }
            else if (lines != null)
            {
                _promptService.ShowSlip("Clearance History", lines);
            }
        }
    }
}
