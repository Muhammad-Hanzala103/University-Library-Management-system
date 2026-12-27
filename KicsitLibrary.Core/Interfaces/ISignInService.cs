using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Core.Interfaces
{
    /// <summary>
    /// Interactive sign in. A session only exists after every required step has succeeded.
    /// </summary>
    public interface ISignInService
    {
        Task<SignInResult> SignInAsync(string usernameOrEmail, string password);
        Task<SignInResult> CompleteTwoFactorAsync(string code);
        Task<SignInResult> ResendTwoFactorCodeAsync();
        void CancelTwoFactor();

        Task<SignInResult> SignInWithProviderAsync(string provider, CancellationToken cancellationToken = default);

        Task<PasswordResetRequestResult> BeginPasswordResetAsync(string identifier);

        Task<AccountOperationResult> BeginTwoFactorSetupAsync();
        Task<AccountOperationResult> ConfirmTwoFactorSetupAsync(string code);
        Task<AccountOperationResult> DisableTwoFactorAsync(string password);
    }
}
