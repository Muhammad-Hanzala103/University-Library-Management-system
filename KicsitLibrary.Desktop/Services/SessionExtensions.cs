using System;
using KicsitLibrary.Core.Interfaces;

namespace KicsitLibrary.Desktop.Services
{
    public static class SessionExtensions
    {
        /// <summary>Records must always carry the real user, so there is no fallback identity.</summary>
        public static int RequireUserId(this IAuthenticationService authenticationService) =>
            authenticationService.CurrentUser?.Id ??
            throw new InvalidOperationException("Your session has ended. Sign in again.");
    }
}
