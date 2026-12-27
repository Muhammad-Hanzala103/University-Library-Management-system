using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>
    /// Shared behaviour of the pages: one database operation at a time, a busy state, and a clear
    /// message when something fails.
    /// </summary>
    public abstract partial class PageViewModel : ObservableObject
    {
        private static readonly TimeSpan TypingDelay = TimeSpan.FromMilliseconds(300);
        private readonly SemaphoreSlim _gate = new(1, 1);
        private int _delayedVersion;

        [ObservableProperty] private string _statusMessage = string.Empty;
        [ObservableProperty] private string _errorMessage = string.Empty;
        [ObservableProperty] private bool _isBusy;

        /// <summary>Runs an operation and reports a failure on the page. Do not nest calls.</summary>
        protected async Task RunAsync(Func<Task> operation, string failure)
        {
            // An operation started by hand replaces a search that is still waiting for typing to stop.
            Interlocked.Increment(ref _delayedVersion);
            ErrorMessage = StatusMessage = string.Empty;
            await RunCoreAsync(operation, failure);
        }

        /// <summary>Runs only the last of several quick requests, for example while someone types.</summary>
        protected async Task RunDelayedAsync(Func<Task> operation, string failure)
        {
            var version = Interlocked.Increment(ref _delayedVersion);
            await Task.Delay(TypingDelay);
            if (version == Volatile.Read(ref _delayedVersion))
            {
                ErrorMessage = string.Empty;
                await RunCoreAsync(operation, failure);
            }
        }

        /// <summary>Shows the outcome of a service call as a success or as an error.</summary>
        protected void Report(bool succeeded, string message, string? errorMessage = null)
        {
            StatusMessage = succeeded ? message : string.Empty;
            ErrorMessage = succeeded ? string.Empty : errorMessage ?? message;
        }

        private async Task RunCoreAsync(Func<Task> operation, string failure)
        {
            await _gate.WaitAsync();
            IsBusy = true;
            try
            {
                await operation();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"{failure} {ex.Message}".Trim();
            }
            finally
            {
                IsBusy = false;
                _gate.Release();
            }
        }
    }
}
