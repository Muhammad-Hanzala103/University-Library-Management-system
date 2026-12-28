using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Identity.Client;

namespace KicsitLibrary.Services.Authentication
{
    /// <summary>
    /// Microsoft sign in through MSAL and Google sign in through the authorization code flow with PKCE.
    /// Both use the system browser. Tokens stay in memory for the length of the call and are never logged.
    /// </summary>
    public sealed class ExternalLoginService(KicsitLibraryDbContext context, HttpClient httpClient) : IExternalLoginService
    {
        private const string GoogleAuthorizeEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
        private const string GoogleTokenEndpoint = "https://oauth2.googleapis.com/token";
        private static readonly TimeSpan BrowserTimeout = TimeSpan.FromMinutes(3);

        // Shared tenants let anyone choose the email claim, so they cannot be matched to local accounts safely.
        private static readonly string[] UnsafeTenants = ["common", "organizations", "consumers"];

        public async Task<ExternalLoginStatus> GetStatusAsync(string provider)
        {
            var settings = await ReadSettingsAsync();
            var problem = provider switch
            {
                ExternalProviders.Microsoft => DescribeMicrosoftProblem(settings),
                ExternalProviders.Google => DescribeGoogleProblem(settings),
                _ => "This sign in provider is not supported."
            };
            return new ExternalLoginStatus
            {
                Provider = provider,
                IsConfigured = problem == null,
                Message = problem ?? $"Sign in with your {provider} account."
            };
        }

        public async Task<ExternalIdentity> AuthenticateAsync(
            string provider,
            CancellationToken cancellationToken = default)
        {
            var status = await GetStatusAsync(provider);
            if (!status.IsConfigured)
            {
                throw new InvalidOperationException(status.Message);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(BrowserTimeout);
            var settings = await ReadSettingsAsync();
            return provider == ExternalProviders.Microsoft
                ? await AuthenticateMicrosoftAsync(settings, timeout.Token)
                : await AuthenticateGoogleAsync(settings, timeout.Token);
        }

        private static string? DescribeMicrosoftProblem(IReadOnlyDictionary<string, string> settings)
        {
            if (!IsTrue(settings, "MicrosoftLoginEnabled"))
                return "Microsoft sign in is not set up. An administrator can configure it in Settings, External Login.";
            if (!Guid.TryParse(Get(settings, "MicrosoftClientId"), out _))
                return "Microsoft sign in needs a valid application (client) ID.";
            var tenant = Get(settings, "MicrosoftTenantId");
            if (string.IsNullOrWhiteSpace(tenant) || UnsafeTenants.Contains(tenant, StringComparer.OrdinalIgnoreCase))
                return "Microsoft sign in needs the tenant ID of your institution.";
            return null;
        }

        private static string? DescribeGoogleProblem(IReadOnlyDictionary<string, string> settings)
        {
            if (!IsTrue(settings, "GoogleLoginEnabled"))
                return "Google sign in is not set up. An administrator can configure it in Settings, External Login.";
            if (!Get(settings, "GoogleClientId").EndsWith(".apps.googleusercontent.com", StringComparison.OrdinalIgnoreCase))
                return "Google sign in needs a valid desktop client ID.";
            return string.IsNullOrWhiteSpace(Get(settings, "GoogleClientSecret"))
                ? "Google sign in needs the client secret of the desktop client."
                : null;
        }

        private static async Task<ExternalIdentity> AuthenticateMicrosoftAsync(
            IReadOnlyDictionary<string, string> settings,
            CancellationToken cancellationToken)
        {
            var application = PublicClientApplicationBuilder
                .Create(Get(settings, "MicrosoftClientId"))
                .WithAuthority(AzureCloudInstance.AzurePublic, Get(settings, "MicrosoftTenantId"))
                .WithRedirectUri("http://localhost")
                .Build();
            try
            {
                var result = await application
                    .AcquireTokenInteractive(["User.Read"])
                    .WithUseEmbeddedWebView(false)
                    .WithPrompt(Prompt.SelectAccount)
                    .ExecuteAsync(cancellationToken);
                return new ExternalIdentity
                {
                    Provider = ExternalProviders.Microsoft,
                    Subject = $"{result.TenantId}:{result.UniqueId}",
                    Email = result.Account.Username,
                    // The user principal name is assigned by the configured institution tenant.
                    IsEmailVerified = true
                };
            }
            catch (MsalClientException ex) when (ex.ErrorCode == MsalError.AuthenticationCanceledError)
            {
                throw new OperationCanceledException("Microsoft sign in was cancelled.", ex);
            }
            catch (MsalException ex)
            {
                throw new InvalidOperationException($"Microsoft sign in failed ({ex.ErrorCode}).", ex);
            }
        }

        private async Task<ExternalIdentity> AuthenticateGoogleAsync(
            IReadOnlyDictionary<string, string> settings,
            CancellationToken cancellationToken)
        {
            var clientId = Get(settings, "GoogleClientId");
            var verifier = CreateRandomValue(48);
            var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            var state = CreateRandomValue(24);
            var nonce = CreateRandomValue(24);
            var redirectUri = $"http://127.0.0.1:{GetFreePort()}/";

            using var listener = new HttpListener();
            listener.Prefixes.Add(redirectUri);
            listener.Start();
            await using var stopOnCancel = cancellationToken.Register(listener.Stop);
            OpenBrowser(
                $"{GoogleAuthorizeEndpoint}?response_type=code&scope={Uri.EscapeDataString("openid email profile")}" +
                $"&redirect_uri={Uri.EscapeDataString(redirectUri)}&client_id={Uri.EscapeDataString(clientId)}" +
                $"&state={state}&nonce={nonce}&code_challenge={challenge}&code_challenge_method=S256&prompt=select_account");

            var code = await ReceiveCodeAsync(listener, state, cancellationToken);
            using var response = await httpClient.PostAsync(
                GoogleTokenEndpoint,
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["code"] = code,
                    ["client_id"] = clientId,
                    ["client_secret"] = Get(settings, "GoogleClientSecret"),
                    ["redirect_uri"] = redirectUri,
                    ["code_verifier"] = verifier
                }),
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException("Google did not accept the sign in. Check the client ID and client secret.");
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var idToken = document.RootElement.TryGetProperty("id_token", out var element) ? element.GetString() : null;
            return ReadGoogleIdentity(idToken, clientId, nonce, DateTimeOffset.UtcNow);
        }

        private static async Task<string> ReceiveCodeAsync(
            HttpListener listener,
            string expectedState,
            CancellationToken cancellationToken)
        {
            while (true)
            {
                HttpListenerContext request;
                try
                {
                    request = await listener.GetContextAsync();
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new InvalidOperationException("The browser response could not be received.", ex);
                }

                var query = request.Request.QueryString;
                if (query["code"] == null && query["error"] == null)
                {
                    // Browsers also ask for an icon. Keep waiting for the real answer.
                    request.Response.StatusCode = 404;
                    request.Response.Close();
                    continue;
                }

                var accepted = query["code"] != null && query["state"] == expectedState;
                var page = Encoding.UTF8.GetBytes(
                    $"<!doctype html><meta charset=\"utf-8\"><title>{ProductBrand.Name}</title>" +
                    "<body style=\"font-family:Segoe UI;padding:40px\"><h2>" +
                    (accepted ? "You can close this window" : "Sign in was not completed") +
                    $"</h2><p>Return to {ProductBrand.Name}.</p></body>");
                request.Response.ContentType = "text/html; charset=utf-8";
                request.Response.ContentLength64 = page.Length;
                await request.Response.OutputStream.WriteAsync(page, cancellationToken);
                request.Response.Close();
                return accepted
                    ? query["code"]!
                    : throw new OperationCanceledException("Google sign in was cancelled.");
            }
        }

        /// <summary>
        /// Validates the claims of an ID token received directly from Google over TLS.
        /// </summary>
        internal static ExternalIdentity ReadGoogleIdentity(
            string? idToken,
            string clientId,
            string nonce,
            DateTimeOffset now)
        {
            var parts = idToken?.Split('.');
            if (parts is not { Length: 3 })
            {
                throw new InvalidOperationException("Google returned an unexpected response.");
            }

            using var payload = JsonDocument.Parse(FromBase64Url(parts[1]));
            var root = payload.RootElement;
            string Claim(string name) =>
                root.TryGetProperty(name, out var value) ? value.ToString() : string.Empty;
            var issuer = Claim("iss");
            var isValid =
                issuer is "https://accounts.google.com" or "accounts.google.com" &&
                Claim("aud") == clientId &&
                Claim("nonce") == nonce &&
                long.TryParse(Claim("exp"), out var expires) &&
                DateTimeOffset.FromUnixTimeSeconds(expires) > now &&
                !string.IsNullOrWhiteSpace(Claim("sub"));
            if (!isValid)
            {
                throw new InvalidOperationException("The Google response could not be verified.");
            }

            return new ExternalIdentity
            {
                Provider = ExternalProviders.Google,
                Subject = Claim("sub"),
                Email = Claim("email"),
                IsEmailVerified = Claim("email_verified").Equals("true", StringComparison.OrdinalIgnoreCase)
            };
        }

        private async Task<IReadOnlyDictionary<string, string>> ReadSettingsAsync()
        {
            // Entities are loaded so that protected values are decrypted.
            var settings = await context.SystemSettings
                .AsNoTracking()
                .Where(setting => setting.Key.StartsWith("Microsoft") || setting.Key.StartsWith("Google"))
                .ToListAsync();
            return settings.ToDictionary(setting => setting.Key, setting => setting.Value.Trim());
        }

        private static void OpenBrowser(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("The web browser could not be opened.", ex);
            }
        }

        private static int GetFreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private static string CreateRandomValue(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

        private static string Base64Url(byte[] value) =>
            Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static byte[] FromBase64Url(string value)
        {
            var text = value.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(text.PadRight(text.Length + (4 - text.Length % 4) % 4, '='));
        }

        private static string Get(IReadOnlyDictionary<string, string> settings, string key) =>
            settings.TryGetValue(key, out var value) ? value : string.Empty;

        private static bool IsTrue(IReadOnlyDictionary<string, string> settings, string key) =>
            bool.TryParse(Get(settings, key), out var value) && value;
    }
}
