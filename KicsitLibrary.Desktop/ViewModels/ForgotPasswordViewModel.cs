using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Services.Authentication;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class ForgotPasswordViewModel : ObservableObject, IDialogViewModel
    {
        private readonly IAuthenticationService _authService;
        private readonly ISignInService _signInService;

        public event Action<bool>? CloseRequested;

        [ObservableProperty] private string _identifier = string.Empty;
        [ObservableProperty] private string _resetCode = string.Empty;
        [ObservableProperty] private string _newPassword = string.Empty;
        [ObservableProperty] private string _confirmPassword = string.Empty;
        [ObservableProperty] private string _infoMessage = string.Empty;
        [ObservableProperty] private string _errorMessage = string.Empty;
        [ObservableProperty] private bool _isBusy;
        [ObservableProperty] private bool _isCodeStep;

        public ForgotPasswordViewModel(IAuthenticationService authService, ISignInService signInService)
        {
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _signInService = signInService ?? throw new ArgumentNullException(nameof(signInService));
        }

        /// <summary>Fills the form from a reset link that was opened from an email.</summary>
        public void UseLink(PasswordResetLink link)
        {
            Identifier = link.Account;
            ResetCode = link.Code;
            IsCodeStep = true;
            InfoMessage = "Choose a new password to finish the reset.";
        }

        [RelayCommand]
        private async Task RequestResetAsync()
        {
            ErrorMessage = InfoMessage = string.Empty;
            IsBusy = true;
            try
            {
                var result = await _signInService.BeginPasswordResetAsync(Identifier);
                if (result.CanEnterCode)
                {
                    IsCodeStep = true;
                    InfoMessage = result.Message;
                }
                else
                {
                    ErrorMessage = result.Message;
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = $"The request could not be completed. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private void EnterCode()
        {
            if (string.IsNullOrWhiteSpace(Identifier))
            {
                ErrorMessage = "Enter your username, email or phone number first.";
                return;
            }

            ErrorMessage = InfoMessage = string.Empty;
            IsCodeStep = true;
        }

        [RelayCommand]
        private void Back()
        {
            ErrorMessage = InfoMessage = ResetCode = NewPassword = ConfirmPassword = string.Empty;
            IsCodeStep = false;
        }

        [RelayCommand]
        private async Task ResetPasswordAsync()
        {
            ErrorMessage = string.Empty;
            if (string.IsNullOrWhiteSpace(ResetCode))
            {
                ErrorMessage = "Enter the reset code from the message.";
                return;
            }

            var problem = LibraryValidator.GetPasswordProblem(NewPassword);
            if (problem != null)
            {
                ErrorMessage = problem;
                return;
            }

            if (NewPassword != ConfirmPassword)
            {
                ErrorMessage = "The two passwords do not match.";
                return;
            }

            IsBusy = true;
            try
            {
                if (await _authService.ResetPasswordAsync(Identifier, ResetCode, NewPassword))
                {
                    CloseRequested?.Invoke(true);
                }
                else
                {
                    ErrorMessage = "The code is not valid any more. Check it or request a new one.";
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
        private void Cancel() => CloseRequested?.Invoke(false);
    }
}
