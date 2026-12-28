using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Services.Authentication;
using Microsoft.Win32;

namespace KicsitLibrary.Desktop.Services
{
    /// <summary>
    /// Connects reset links with the desktop application. Windows starts the program with the link, and when a
    /// copy is already running the link is handed to it through a pipe that only the same Windows user can open.
    /// </summary>
    public static class ApplicationActivation
    {
        private static readonly string PipeName = CreatePipeName();

        /// <summary>Registers the link type for the current Windows user. No administrator rights are needed.</summary>
        public static bool TryRegisterLinkType()
        {
            var executable = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executable) ||
                !Path.GetFileName(executable).StartsWith("KicsitLibrary.Desktop", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                var command = $"\"{executable}\" \"%1\"";
                using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{PasswordResetLink.Scheme}");
                using var commandKey = key.CreateSubKey(@"shell\open\command");
                if (commandKey.GetValue(null) as string == command)
                {
                    return true;
                }

                key.SetValue(null, "URL:Ilm-o-Kutub password reset");
                key.SetValue("URL Protocol", string.Empty);
                commandKey.SetValue(null, command);
                return true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                return false;
            }
        }

        /// <summary>Hands the link to the copy that is already running.</summary>
        public static async Task<bool> TrySendToRunningInstanceAsync(PasswordResetLink link)
        {
            try
            {
                await using var client = new NamedPipeClientStream(
                    ".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await client.ConnectAsync(3000);
                await using var writer = new StreamWriter(client, Encoding.UTF8);
                await writer.WriteLineAsync(link.ToString());
                return true;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        public static async Task ListenAsync(Action<PasswordResetLink> onLink, CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                        PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(cancellationToken);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    if (PasswordResetLink.TryParse(await reader.ReadLineAsync(cancellationToken), out var link))
                    {
                        onLink(link!);
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (IOException)
                {
                    await Task.Delay(1000, CancellationToken.None);
                }
            }
        }

        private static string CreatePipeName()
        {
            var identity = Encoding.UTF8.GetBytes($"{Environment.UserDomainName}\\{Environment.UserName}");
            return $"IlmOKutub.Activation.{Convert.ToHexString(SHA256.HashData(identity))[..16]}";
        }
    }
}
