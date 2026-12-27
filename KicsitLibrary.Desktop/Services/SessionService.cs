using System;
using System.Threading.Tasks;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Desktop.ViewModels;
using KicsitLibrary.Desktop.Views;
using KicsitLibrary.Services.Authentication;
using Microsoft.Extensions.DependencyInjection;

namespace KicsitLibrary.Desktop.Services
{
    public interface ISessionService
    {
        /// <summary>Shows the login window until someone signs in. Returns false when it is closed.</summary>
        Task<bool> SignInAsync();

        void ShowAccountSecurity();

        /// <summary>Opens the reset workflow for a link that was clicked in an email.</summary>
        void OpenPasswordReset(PasswordResetLink link);
    }

    public sealed class SessionService(
        IServiceScopeFactory scopeFactory,
        IAuthenticationService authenticationService) : ISessionService
    {
        private PasswordResetLink? _pendingLink;
        private LoginViewModel? _activeLogin;

        public async Task<bool> SignInAsync()
        {
            while (true)
            {
                using (var scope = scopeFactory.CreateScope())
                {
                    var viewModel = scope.ServiceProvider.GetRequiredService<LoginViewModel>();
                    _activeLogin = viewModel;
                    var link = _pendingLink;
                    _pendingLink = null;
                    var window = new LoginWindow { DataContext = viewModel };
                    window.Loaded += async (_, _) =>
                    {
                        await viewModel.InitializeAsync();
                        if (link != null)
                        {
                            viewModel.OpenPasswordReset(link);
                        }
                    };
                    var signedIn = window.ShowDialog() == true;
                    _activeLogin = null;
                    if (!signedIn)
                    {
                        return false;
                    }
                }

                if (authenticationService.CurrentUser?.RequiresPasswordChange != true)
                {
                    return true;
                }

                ShowAccountSecurity(isPasswordChangeRequired: true);
                if (authenticationService.CurrentUser?.RequiresPasswordChange != true)
                {
                    return true;
                }

                await authenticationService.LogoutAsync();
            }
        }

        public void ShowAccountSecurity() => ShowAccountSecurity(isPasswordChangeRequired: false);

        public void OpenPasswordReset(PasswordResetLink link)
        {
            if (_activeLogin != null)
            {
                _activeLogin.OpenPasswordReset(link);
            }
            else if (authenticationService.CurrentUser == null)
            {
                _pendingLink = link;
            }
            else
            {
                ShowPasswordReset(link);
            }
        }

        private void ShowPasswordReset(PasswordResetLink link)
        {
            using var scope = scopeFactory.CreateScope();
            var viewModel = scope.ServiceProvider.GetRequiredService<ForgotPasswordViewModel>();
            viewModel.UseLink(link);
            DialogHost.ShowDialog(new ForgotPasswordWindow { DataContext = viewModel });
        }

        private void ShowAccountSecurity(bool isPasswordChangeRequired)
        {
            using var scope = scopeFactory.CreateScope();
            var viewModel = scope.ServiceProvider.GetRequiredService<ChangePasswordViewModel>();
            viewModel.IsPasswordChangeRequired = isPasswordChangeRequired;
            DialogHost.ShowDialog(new ChangePasswordWindow { DataContext = viewModel });
        }
    }
}
