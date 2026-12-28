using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Data;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Services.Notifications
{
    /// <summary>Routes a message to the provider whose credentials are saved in Settings.</summary>
    public sealed class ConfiguredSmsTransport(HttpClient httpClient, KicsitLibraryDbContext context) : ISmsTransport
    {
        public async Task<SmsSendResult> SendSmsAsync(
            string toPhone,
            string message,
            bool isWhatsApp = false,
            CancellationToken cancellationToken = default)
        {
            var hasInfobip = await context.SystemSettings
                .AsNoTracking()
                .AnyAsync(
                    setting => setting.Key == "SmsInfobipBaseUrl" && setting.Value != string.Empty,
                    cancellationToken);
            var hasTwilio = await context.SystemSettings
                .AsNoTracking()
                .AnyAsync(
                    setting => setting.Key == "SmsTwilioAccountSid" && setting.Value != string.Empty,
                    cancellationToken);
            ISmsTransport transport = !hasTwilio && hasInfobip && !isWhatsApp
                ? new InfobipSmsTransport(httpClient, context)
                : new TwilioSmsTransport(httpClient, context);
            return await transport.SendSmsAsync(toPhone, message, isWhatsApp, cancellationToken);
        }
    }
}
