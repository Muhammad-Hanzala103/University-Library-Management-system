using System.Net;
using System.Net.Sockets;
using System.Text;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Services.Notifications;
using Xunit;

namespace KicsitLibrary.Tests;

/// <summary>Sends through a small mail server on this computer. No message leaves it.</summary>
public class MailKitEmailTransportTests
{
    [Fact]
    public async Task AcceptedMessage_IsReportedAsSent()
    {
        var (result, received) = await SendAsync(acceptRecipient: true);

        Assert.True(result.Succeeded, result.FailureReason);
        Assert.Contains("queued as 42", result.ProviderMessageId);
        Assert.Contains("Subject: Return your book", received);
        Assert.Contains("The book is due tomorrow.", received);
    }

    [Fact]
    public async Task RejectedRecipient_IsNeverReportedAsSent()
    {
        var (result, received) = await SendAsync(acceptRecipient: false);

        Assert.False(result.Succeeded);
        Assert.Contains("No such mailbox", result.FailureReason);
        Assert.DoesNotContain("The book is due tomorrow.", received);
    }

    private static async Task<(EmailSendResult Result, string Received)> SendAsync(bool acceptRecipient)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = ServeAsync(listener, acceptRecipient, timeout.Token);
        var result = await new MailKitEmailTransport().SendAsync(
            new EmailMessage
            {
                FromName = "Library",
                FromEmail = "library@example.com",
                ToName = "Member",
                ToEmail = "member@example.com",
                Subject = "Return your book",
                PlainTextBody = "The book is due tomorrow."
            },
            new EmailTransportOptions
            {
                Host = "127.0.0.1",
                Port = ((IPEndPoint)listener.LocalEndpoint).Port,
                User = "library",
                Password = "test",
                UseSsl = false
            },
            timeout.Token);
        return (result, await server);
    }

    private static async Task<string> ServeAsync(TcpListener listener, bool acceptRecipient, CancellationToken token)
    {
        using var client = await listener.AcceptTcpClientAsync(token);
        using var reader = new StreamReader(client.GetStream(), Encoding.UTF8);
        await using var writer = new StreamWriter(client.GetStream(), new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
        var message = new StringBuilder();
        await writer.WriteLineAsync("220 test");
        while (await reader.ReadLineAsync(token) is { } line)
        {
            switch (line.Split(' ')[0].ToUpperInvariant())
            {
                case "EHLO":
                    await writer.WriteLineAsync("250-test\r\n250 AUTH PLAIN");
                    break;
                case "AUTH":
                    await writer.WriteLineAsync("235 ok");
                    break;
                case "RCPT" when !acceptRecipient:
                    await writer.WriteLineAsync("550 No such mailbox");
                    break;
                case "DATA":
                    await writer.WriteLineAsync("354 go");
                    while (await reader.ReadLineAsync(token) is { } text && text != ".")
                    {
                        message.AppendLine(text);
                    }

                    await writer.WriteLineAsync("250 queued as 42");
                    break;
                case "QUIT":
                    await writer.WriteLineAsync("221 bye");
                    return message.ToString();
                default:
                    await writer.WriteLineAsync("250 ok");
                    break;
            }
        }

        return message.ToString();
    }
}
