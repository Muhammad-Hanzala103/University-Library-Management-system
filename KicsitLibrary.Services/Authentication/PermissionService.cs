using System;
using System.Threading.Tasks;
using KicsitLibrary.Core.Interfaces;

namespace KicsitLibrary.Services.Authentication
{
    public sealed class PermissionService(IAuthenticationService authenticationService) : IPermissionService
    {
        public async Task<bool> HasAnyAsync(params string[] permissionCodes)
        {
            var user = authenticationService.CurrentUser;
            if (user == null)
            {
                return false;
            }

            foreach (var code in permissionCodes)
            {
                if (await authenticationService.VerifyUserPermissionAsync(user.Id, code))
                {
                    return true;
                }
            }

            return false;
        }

        public async Task RequireAnyAsync(params string[] permissionCodes)
        {
            if (!await HasAnyAsync(permissionCodes))
            {
                throw new UnauthorizedAccessException("Your account does not have permission for this action.");
            }
        }
    }
}
