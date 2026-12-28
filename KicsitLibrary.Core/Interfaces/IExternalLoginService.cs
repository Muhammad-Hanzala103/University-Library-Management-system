using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Core.Interfaces
{
    public interface IExternalLoginService
    {
        Task<ExternalLoginStatus> GetStatusAsync(string provider);

        /// <summary>
        /// Opens the system browser and returns the verified identity. Throws InvalidOperationException
        /// with a safe message when the provider is not configured or rejects the request.
        /// </summary>
        Task<ExternalIdentity> AuthenticateAsync(string provider, CancellationToken cancellationToken = default);
    }

    public static class ExternalProviders
    {
        public const string Microsoft = "Microsoft";
        public const string Google = "Google";
    }
}
