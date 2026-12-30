using System;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace KicsitLibrary.Services.Notifications
{
    public class MailKitEmailTransport : IEmailTransport
    {
        private const int TimeoutMilliseconds = 20_000;

        public async Task<EmailSendResult> SendAsync(
            EmailMessage message,
            EmailTransportOptions options,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(message);
            ArgumentNullException.ThrowIfNull(options);

            try
            {
                var mimeMessage = new MimeMessage();
                mimeMessage.From.Add(new MailboxAddress(message.FromName, message.FromEmail));
                mimeMessage.To.Add(new MailboxAddress(message.ToName, message.ToEmail));
                mimeMessage.Subject = message.Subject;

                var bodyBuilder = new BodyBuilder
                {
                    TextBody = message.PlainTextBody
                };
                if (!string.IsNullOrWhiteSpace(message.HtmlBody))
                {
                    bodyBuilder.HtmlBody = message.HtmlBody;
                }
                mimeMessage.Body = bodyBuilder.ToMessageBody();

                using var client = new SmtpClient { Timeout = TimeoutMilliseconds };
                var socketOptions = options.UseSsl
                    ? options.Port == 465
                        ? SecureSocketOptions.SslOnConnect
                        : SecureSocketOptions.StartTls
                    : SecureSocketOptions.None;

                await client.ConnectAsync(
                    options.Host,
                    options.Port,
                    socketOptions,
                    cancellationToken);
                await client.AuthenticateAsync(
                    options.User,
                    options.Password,
                    cancellationToken);
                // A recipient that the server rejects raises an exception, so a result always means that it was accepted.
                var result = await client.SendAsync(new SendRequest(mimeMessage), cancellationToken);
                await client.DisconnectAsync(true, cancellationToken);

                return new EmailSendResult
                {
                    Succeeded = true,
                    ProviderMessageId = result.ResponseText,
                    SentAt = DateTime.UtcNow
                };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (AuthenticationException)
            {
                return Failed(
                    "The mail server rejected the user name or password. Gmail accounts need an app password.");
            }
            catch (SslHandshakeException)
            {
                return Failed("A secure connection could not be established. Check the port and the SSL setting.");
            }
            catch (Exception ex) when (ex is System.Net.Sockets.SocketException or TimeoutException)
            {
                return Failed("The mail server could not be reached. Check the host, the port and the internet connection.");
            }
            catch (Exception ex)
            {
                return Failed(ex.Message);
            }
        }

        private static EmailSendResult Failed(string reason) =>
            new() { Succeeded = false, FailureReason = reason };
    }
}
