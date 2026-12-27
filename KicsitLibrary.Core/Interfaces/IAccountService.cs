using System.Collections.Generic;
using System.Threading.Tasks;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Core.Interfaces
{
    /// <summary>Account requests and administrator approval.</summary>
    public interface IAccountService
    {
        Task<AccountOperationResult> RegisterAsync(AccountRegistrationRequest request);
        Task<IReadOnlyList<AccountListItem>> GetAccountsAsync(string? status = null, string? search = null);
        Task<IReadOnlyList<string>> GetAssignableRolesAsync();
        Task<AccountOperationResult> ApproveAsync(int userId, string roleName, string? remarks);
        Task<AccountOperationResult> RejectAsync(int userId, string reason);
        Task<AccountOperationResult> ChangeRoleAsync(int userId, string roleName);
        Task<AccountOperationResult> DeactivateAsync(int userId, string reason);
        Task<AccountOperationResult> ReactivateAsync(int userId);
        Task<AccountOperationResult> IssueTemporaryPasswordAsync(int userId);
        Task<AccountOperationResult> DisableTwoFactorAsync(int userId);
    }
}
