using System;
using System.Threading.Tasks;

namespace KicsitLibrary.Desktop.Helpers
{
    /// <summary>
    /// Runs a check shortly after the last key stroke. Checks never overlap, because a form shares one database
    /// context. Call <see cref="StopAsync"/> before saving.
    /// </summary>
    public sealed class LiveCheck(Func<Task> check, int delayMilliseconds = 350)
    {
        private int _version;
        private Task _running = Task.CompletedTask;

        public async void Request()
        {
            var version = ++_version;
            await Task.Delay(delayMilliseconds);
            if (version == _version)
            {
                _running = RunAfterAsync(_running);
            }
        }

        public Task StopAsync()
        {
            _version++;
            return _running;
        }

        private async Task RunAfterAsync(Task previous)
        {
            await previous;
            try
            {
                await check();
            }
            catch (Exception)
            {
                // The notice only helps while typing. Saving checks the same rule and reports every problem.
            }
        }
    }
}
