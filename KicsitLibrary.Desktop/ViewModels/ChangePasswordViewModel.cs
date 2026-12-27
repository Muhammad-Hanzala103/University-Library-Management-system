using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>Account security: password and two factor authentication of the signed in person.</summary>
    public partial class ChangePasswordViewModel : ObservableObject, IDialogViewModel
    {
        private readonly IAuthenticationService _authService;
        private readonly ISignInService _signInService;
        private readonly IUserPromptService _promptService;

        public event Action<bool>? CloseRequested;

        [ObservableProperty] private string _currentPassword = string.Empty;
        [ObservableProperty] private string _newPassword = string.Empty;
        [ObservableProperty] private string _confirmPassword = string.Empty;
        [ObservableProperty] private string _errorMessage = string.Empty;
        [ObservableProperty] private string _successMessage = string.Empty;
        [ObservableProperty] private string _twoFactorPassword = string.Empty;
        [ObservableProperty] private string _twoFactorCode = string.Empty;
        [ObservableProperty] private string _twoFactorError = string.Empty;
        [ObservableProperty] private string _twoFactorMessage = string.Empty;
        [ObservableProperty] private bool _isTwoFactorEnabled;
        [ObservableProperty] private bool _isCodeSent;
        [ObservableProperty] private bool _isBusy;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanManageTwoFactor))]
        private bool _isPasswordChangeRequired;

        public bool CanManageTwoFactor => !IsPasswordChangeRequired;

        public ChangePasswordViewModel(
            IAuthenticationService authService,
            ISignInService signInService,
            IUserPromptService promptService)
        {
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _signInService = signInService ?? throw new ArgumentNullException(nameof(signInService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
            IsTwoFactorEnabled = _authService.CurrentUser?.IsTwoFactorEnabled == true;
        }

        [RelayCommand]
        private async Task ChangePasswordAsync()
        {
            ErrorMessage = SuccessMessage = string.Empty;
            if (_authService.CurrentUser == null)
            {
                ErrorMessage = "Your session has ended. Sign in again.";
                return;
            }

            if (string.IsNullOrEmpty(CurrentPassword))
            {
                ErrorMessage = "Enter your current password.";
                return;
            }

            var problem = LibraryValidator.GetPasswordProblem(NewPassword);
            if (problem != null)
            {
                ErrorMessage = problem;
                return;
            }

            if (NewPassword == CurrentPassword)
            {
                ErrorMessage = "Choose a password that is different from the current one.";
                return;
            }

            if (NewPassword != ConfirmPassword)
            {
                ErrorMessage = "The two new passwords do not match.";
                return;
            }

            IsBusy = true;
            try
            {
                if (!await _authService.ChangePasswordAsync(_authService.CurrentUser.Id, CurrentPassword, NewPassword))
                {
                    ErrorMessage = "The current password is not correct.";
                    return;
                }

                CurrentPassword = NewPassword = ConfirmPassword = string.Empty;
                SuccessMessage = "Your password was changed.";
                if (IsPasswordChangeRequired)
                {
                    CloseRequested?.Invoke(true);
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The password could not be changed. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private Task SendTwoFactorCodeAsync() => RunTwoFactorAsync(async () =>
        {
            var result = await _signInService.BeginTwoFactorSetupAsync();
            IsCodeSent = result.Succeeded;
            return result;
        });

        [RelayCommand]
        private Task ConfirmTwoFactorAsync() => RunTwoFactorAsync(async () =>
        {
            var result = await _signInService.ConfirmTwoFactorSetupAsync(TwoFactorCode);
            if (result.Succeeded)
            {
                IsTwoFactorEnabled = true;
                IsCodeSent = false;
                TwoFactorCode = string.Empty;
                _promptService.ShowSecret(
                    "Recovery codes",
                    "Keep these codes in a safe place. Each one works once if you cannot receive email.",
                    string.Join(Environment.NewLine, result.RecoveryCodes));
            }

            return result.Succeeded
                ? AccountOperationResult.Success("Two factor authentication is on.")
                : result;
        });

        [RelayCommand]
        private Task DisableTwoFactorAsync() => RunTwoFactorAsync(async () =>
        {
            var result = await _signInService.DisableTwoFactorAsync(TwoFactorPassword);
            TwoFactorPassword = string.Empty;
            if (result.Succeeded)
            {
                IsTwoFactorEnabled = false;
            }

            return result;
        });

        [RelayCommand]
        private void Close() => CloseRequested?.Invoke(false);

        private async Task RunTwoFactorAsync(Func<Task<AccountOperationResult>> operation)
        {
            TwoFactorError = TwoFactorMessage = string.Empty;
            IsBusy = true;
            try
            {
                var result = await operation();
                if (result.Succeeded)
                {
                    TwoFactorMessage = result.Message;
                }
                else
                {
                    TwoFactorError = result.Message;
                }
            }
            catch (Exception ex)
            {
                TwoFactorError = $"The change could not be saved. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
