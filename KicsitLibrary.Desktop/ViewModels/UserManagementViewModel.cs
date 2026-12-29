using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class UserManagementViewModel : ObservableObject, INavigationTarget
    {
        private const string AllAccounts = "All accounts";

        private static readonly Dictionary<string, string?> StatusFilters = new()
        {
            ["Pending requests"] = AccountStatuses.PendingApproval,
            ["Approved"] = AccountStatuses.Approved,
            ["Deactivated"] = AccountStatuses.Deactivated,
            ["Rejected"] = AccountStatuses.Rejected,
            [AllAccounts] = null
        };

        private readonly IAccountService _accountService;
        private readonly IUserPromptService _promptService;

        public IReadOnlyList<string> StatusOptions { get; } = StatusFilters.Keys.ToList();

        [ObservableProperty] private ObservableCollection<AccountListItem> _accounts = [];
        [ObservableProperty] private ObservableCollection<string> _roles = [];
        [ObservableProperty] private string _selectedStatus = "Pending requests";
        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string? _selectedRole;
        [ObservableProperty] private int _pendingCount;
        [ObservableProperty] private string _statusMessage = string.Empty;
        [ObservableProperty] private string _errorMessage = string.Empty;
        [ObservableProperty] private bool _isBusy;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelection))]
        [NotifyCanExecuteChangedFor(nameof(ApproveCommand))]
        [NotifyCanExecuteChangedFor(nameof(RejectCommand))]
        [NotifyCanExecuteChangedFor(nameof(ChangeRoleCommand))]
        [NotifyCanExecuteChangedFor(nameof(DeactivateCommand))]
        [NotifyCanExecuteChangedFor(nameof(ReactivateCommand))]
        [NotifyCanExecuteChangedFor(nameof(ResetPasswordCommand))]
        [NotifyCanExecuteChangedFor(nameof(DisableTwoFactorCommand))]
        private AccountListItem? _selectedAccount;

        public bool HasSelection => SelectedAccount != null;

        public UserManagementViewModel(IAccountService accountService, IUserPromptService promptService)
        {
            _accountService = accountService ?? throw new ArgumentNullException(nameof(accountService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
        }

        public async Task OnNavigatedToAsync(object? parameter)
        {
            Roles = new ObservableCollection<string>(await _accountService.GetAssignableRolesAsync());
            await RefreshAsync();
            if (PendingCount == 0)
            {
                SelectedStatus = AllAccounts;
            }
        }

        partial void OnSelectedStatusChanged(string value) => _ = RefreshAsync();

        partial void OnSelectedAccountChanged(AccountListItem? value)
        {
            var role = value == null ? null : value.AssignedRole.Length > 0 ? value.AssignedRole : value.RequestedRole;
            SelectedRole = Roles.Contains(role ?? string.Empty) ? role : null;
        }

        [RelayCommand]
        public async Task RefreshAsync()
        {
            IsBusy = true;
            ErrorMessage = string.Empty;
            try
            {
                var selectedId = SelectedAccount?.UserId;
                var all = await _accountService.GetAccountsAsync(null, SearchText);
                PendingCount = all.Count(item => item.IsPending);
                var status = StatusFilters.GetValueOrDefault(SelectedStatus);
                Accounts = new ObservableCollection<AccountListItem>(
                    all.Where(item => status == null || item.Status == status));
                SelectedAccount = Accounts.FirstOrDefault(item => item.UserId == selectedId) ?? Accounts.FirstOrDefault();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Accounts could not be loaded. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private bool IsPendingSelected() => SelectedAccount?.IsPending == true;
        private bool IsApprovedSelected() => SelectedAccount?.IsActive == true;
        private bool IsDeactivatedSelected() => SelectedAccount?.Status == AccountStatuses.Deactivated;
        private bool HasTwoFactor() => SelectedAccount is { IsActive: true, IsTwoFactorEnabled: true };

        [RelayCommand(CanExecute = nameof(IsPendingSelected))]
        private Task ApproveAsync()
        {
            var account = SelectedAccount!;
            if (string.IsNullOrWhiteSpace(SelectedRole))
            {
                ErrorMessage = "Choose the role for this account first.";
                return Task.CompletedTask;
            }

            var warning = account.HasLinkedRecord || string.IsNullOrWhiteSpace(account.MemberNumber)
                ? string.Empty
                : $"\n\n{account.LinkedRecord}.";
            return _promptService.Confirm(
                "Approve account",
                $"{account.FullName} will be able to sign in as {SelectedRole}.{warning}",
                "Approve")
                ? RunAsync(() => _accountService.ApproveAsync(account.UserId, SelectedRole, null))
                : Task.CompletedTask;
        }

        [RelayCommand(CanExecute = nameof(IsPendingSelected))]
        private Task RejectAsync()
        {
            var account = SelectedAccount!;
            var reason = _promptService.AskForText(
                "Reject request",
                $"The request from {account.FullName} will be closed.",
                "Reason",
                "Reject",
                isDangerous: true);
            return reason == null
                ? Task.CompletedTask
                : RunAsync(() => _accountService.RejectAsync(account.UserId, reason));
        }

        [RelayCommand(CanExecute = nameof(IsApprovedSelected))]
        private Task ChangeRoleAsync()
        {
            var account = SelectedAccount!;
            if (string.IsNullOrWhiteSpace(SelectedRole) || SelectedRole == account.AssignedRole)
            {
                ErrorMessage = "Choose a different role first.";
                return Task.CompletedTask;
            }

            return _promptService.Confirm("Change role", $"{account.FullName} will become {SelectedRole}.", "Change role")
                ? RunAsync(() => _accountService.ChangeRoleAsync(account.UserId, SelectedRole))
                : Task.CompletedTask;
        }

        [RelayCommand(CanExecute = nameof(IsApprovedSelected))]
        private Task DeactivateAsync()
        {
            var account = SelectedAccount!;
            var reason = _promptService.AskForText(
                "Deactivate account",
                $"{account.FullName} will not be able to sign in. The records stay in the system.",
                "Reason",
                "Deactivate",
                isDangerous: true);
            return reason == null
                ? Task.CompletedTask
                : RunAsync(() => _accountService.DeactivateAsync(account.UserId, reason));
        }

        [RelayCommand(CanExecute = nameof(IsDeactivatedSelected))]
        private Task ReactivateAsync() =>
            RunAsync(() => ShowPasswordAsync(_accountService.ReactivateAsync(SelectedAccount!.UserId)));

        [RelayCommand(CanExecute = nameof(IsApprovedSelected))]
        private async Task ResetPasswordAsync()
        {
            var account = SelectedAccount!;
            if (!_promptService.Confirm(
                    "Set temporary password",
                    $"The current password of {account.FullName} will stop working.",
                    "Set password",
                    isDangerous: true))
            {
                return;
            }

            await RunAsync(() => ShowPasswordAsync(_accountService.IssueTemporaryPasswordAsync(account.UserId)));
        }

        /// <summary>Shows a new temporary password once. It cannot be read again later.</summary>
        private async Task<AccountOperationResult> ShowPasswordAsync(Task<AccountOperationResult> operation)
        {
            var result = await operation;
            if (result is { Succeeded: true, TemporaryPassword: not null })
            {
                _promptService.ShowSecret("Temporary password", result.Message, result.TemporaryPassword);
            }

            return result;
        }

        [RelayCommand(CanExecute = nameof(HasTwoFactor))]
        private Task DisableTwoFactorAsync()
        {
            var account = SelectedAccount!;
            return _promptService.Confirm(
                "Turn off two factor authentication",
                $"{account.FullName} will sign in with the password only. Verify the person before you continue.",
                "Turn off",
                isDangerous: true)
                ? RunAsync(() => _accountService.DisableTwoFactorAsync(account.UserId))
                : Task.CompletedTask;
        }

        private async Task RunAsync(Func<Task<AccountOperationResult>> operation)
        {
            IsBusy = true;
            ErrorMessage = StatusMessage = string.Empty;
            try
            {
                var result = await operation();
                await RefreshAsync();
                if (result.Succeeded)
                {
                    StatusMessage = result.Message;
                }
                else
                {
                    ErrorMessage = result.Message;
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The change could not be saved. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
