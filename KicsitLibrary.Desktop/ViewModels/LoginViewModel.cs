using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Services;
using KicsitLibrary.Desktop.Views;
using KicsitLibrary.Services.Authentication;
using Microsoft.Extensions.DependencyInjection;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class LoginViewModel : ObservableObject, IDialogViewModel
    {
        private readonly ISignInService _signInService;
        private readonly IExternalLoginService _externalLoginService;
        private readonly ISettingsManagementService _settingsService;
        private readonly IServiceProvider _serviceProvider;
        private CancellationTokenSource? _externalSignIn;

        public event Action<bool>? CloseRequested;

        [ObservableProperty] private string _username = string.Empty;
        [ObservableProperty] private string _password = string.Empty;
        [ObservableProperty] private string _verificationCode = string.Empty;
        [ObservableProperty] private string _errorMessage = string.Empty;
        [ObservableProperty] private string _infoMessage = string.Empty;
        [ObservableProperty] private bool _isBusy;
        [ObservableProperty] private bool _isTwoFactorStep;
        [ObservableProperty] private bool _isWaitingForBrowser;
        [ObservableProperty] private bool _canRequestAccount = true;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SignInWithMicrosoftCommand))]
        private bool _isMicrosoftReady;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SignInWithGoogleCommand))]
        private bool _isGoogleReady;

        [ObservableProperty] private string _microsoftHint = "Checking the Microsoft sign in setup.";
        [ObservableProperty] private string _googleHint = "Checking the Google sign in setup.";

        public LoginViewModel(
            ISignInService signInService,
            IExternalLoginService externalLoginService,
            ISettingsManagementService settingsService,
            IServiceProvider serviceProvider)
        {
            _signInService = signInService ?? throw new ArgumentNullException(nameof(signInService));
            _externalLoginService = externalLoginService ?? throw new ArgumentNullException(nameof(externalLoginService));
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        }

        public async Task InitializeAsync()
        {
            try
            {
                var microsoft = await _externalLoginService.GetStatusAsync(ExternalProviders.Microsoft);
                var google = await _externalLoginService.GetStatusAsync(ExternalProviders.Google);
                IsMicrosoftReady = microsoft.IsConfigured;
                MicrosoftHint = microsoft.Message;
                IsGoogleReady = google.IsConfigured;
                GoogleHint = google.Message;
                var requests = await _settingsService.GetSettingDetailsAsync("AllowAccountRequests");
                CanRequestAccount = requests?.Value != "False";
            }
            catch (Exception)
            {
                MicrosoftHint = GoogleHint = "The sign in setup could not be read.";
            }
        }

        [RelayCommand]
        private Task LoginAsync() => RunAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(Username))
            {
                ErrorMessage = "Enter your username.";
                return;
            }

            if (string.IsNullOrEmpty(Password))
            {
                ErrorMessage = "Enter your password.";
                return;
            }

            Handle(await _signInService.SignInAsync(Username, Password));
        });

        [RelayCommand]
        private Task VerifyCodeAsync() => RunAsync(async () =>
            Handle(await _signInService.CompleteTwoFactorAsync(VerificationCode)));

        [RelayCommand]
        private Task ResendCodeAsync() => RunAsync(async () =>
        {
            var result = await _signInService.ResendTwoFactorCodeAsync();
            if (result.Status == SignInStatus.TwoFactorRequired)
            {
                InfoMessage = result.Message;
            }
            else
            {
                ErrorMessage = result.Message;
            }
        });

        [RelayCommand]
        private void BackToPassword()
        {
            _signInService.CancelTwoFactor();
            IsTwoFactorStep = false;
            VerificationCode = Password = ErrorMessage = InfoMessage = string.Empty;
        }

        private bool CanUseMicrosoft() => IsMicrosoftReady;
        private bool CanUseGoogle() => IsGoogleReady;

        [RelayCommand(CanExecute = nameof(CanUseMicrosoft))]
        private Task SignInWithMicrosoftAsync() => SignInWithProviderAsync(ExternalProviders.Microsoft);

        [RelayCommand(CanExecute = nameof(CanUseGoogle))]
        private Task SignInWithGoogleAsync() => SignInWithProviderAsync(ExternalProviders.Google);

        [RelayCommand]
        private void CancelBrowserSignIn() => _externalSignIn?.Cancel();

        private Task SignInWithProviderAsync(string provider) => RunAsync(async () =>
        {
            using var cancellation = _externalSignIn = new CancellationTokenSource();
            IsWaitingForBrowser = true;
            InfoMessage = $"Continue the {provider} sign in in your web browser.";
            try
            {
                var result = await _signInService.SignInWithProviderAsync(provider, cancellation.Token);
                InfoMessage = string.Empty;
                Handle(result);
            }
            finally
            {
                IsWaitingForBrowser = false;
                _externalSignIn = null;
            }
        });

        [RelayCommand]
        private void ForgotPassword() => ShowPasswordReset(null);

        public void OpenPasswordReset(PasswordResetLink link) => ShowPasswordReset(link);

        private void ShowPasswordReset(PasswordResetLink? link)
        {
            var viewModel = _serviceProvider.GetRequiredService<ForgotPasswordViewModel>();
            if (link != null)
            {
                viewModel.UseLink(link);
            }
            else
            {
                viewModel.Identifier = Username;
            }

            if (DialogHost.ShowDialog(new ForgotPasswordWindow { DataContext = viewModel }))
            {
                ErrorMessage = string.Empty;
                InfoMessage = "Your password was changed. Sign in with the new password.";
                Password = string.Empty;
            }
        }

        [RelayCommand]
        private void CreateAccount()
        {
            var viewModel = _serviceProvider.GetRequiredService<CreateAccountViewModel>();
            if (DialogHost.ShowDialog(new CreateAccountWindow { DataContext = viewModel }))
            {
                ErrorMessage = string.Empty;
                InfoMessage = viewModel.SuccessMessage;
            }
        }

        [RelayCommand]
        private void Close() => CloseRequested?.Invoke(false);

        private void Handle(SignInResult result)
        {
            switch (result.Status)
            {
                case SignInStatus.Succeeded:
                    Password = VerificationCode = string.Empty;
                    CloseRequested?.Invoke(true);
                    break;
                case SignInStatus.TwoFactorRequired when !IsTwoFactorStep:
                    IsTwoFactorStep = true;
                    Password = string.Empty;
                    InfoMessage = result.Message;
                    break;
                case SignInStatus.TwoFactorDeliveryFailed:
                    IsTwoFactorStep = true;
                    Password = string.Empty;
                    ErrorMessage = result.Message;
                    break;
                default:
                    ErrorMessage = result.Message;
                    break;
            }
        }

        private async Task RunAsync(Func<Task> operation)
        {
            if (IsBusy)
            {
                return;
            }

            IsBusy = true;
            ErrorMessage = string.Empty;
            InfoMessage = string.Empty;
            try
            {
                await operation();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Sign in could not be completed. {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
