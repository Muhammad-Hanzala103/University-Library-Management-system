using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace KicsitLibrary.Services.Logging
{
    /// <summary>
    /// Writes one sanitized log file per day and keeps the most recent files. Logging never throws, because a
    /// full disk or a locked file must not stop library work.
    /// </summary>
    public sealed class FileLoggerProvider : ILoggerProvider
    {
        private const string Pattern = "application-*.log";
        private readonly string _folder;
        private readonly int _retainedFiles;
        private readonly object _gate = new();
        private readonly ConcurrentDictionary<string, FileLogger> _loggers = new(StringComparer.Ordinal);

        public FileLoggerProvider(string folder, int retainedFiles = 14)
        {
            _folder = folder ?? throw new ArgumentNullException(nameof(folder));
            _retainedFiles = Math.Max(1, retainedFiles);
            TryRun(() =>
            {
                Directory.CreateDirectory(_folder);
                RemoveOldFiles();
            });
        }

        public string Folder => _folder;

        public ILogger CreateLogger(string categoryName) =>
            _loggers.GetOrAdd(categoryName, name => new FileLogger(this, name));

        public void Dispose() => _loggers.Clear();

        private void Write(LogLevel level, string category, string message, Exception? exception)
        {
            var now = DateTime.Now;
            var line =
                $"{now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} [{level}] {category}: " +
                LogSanitizer.Clean(message) +
                (exception == null ? string.Empty : Environment.NewLine + LogSanitizer.Clean(exception.ToString()));
            var path = Path.Combine(
                _folder,
                $"application-{now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");
            lock (_gate)
            {
                TryRun(() => File.AppendAllText(path, line + Environment.NewLine));
            }
        }

        private void RemoveOldFiles()
        {
            foreach (var file in new DirectoryInfo(_folder).GetFiles(Pattern)
                         .OrderByDescending(file => file.Name, StringComparer.Ordinal)
                         .Skip(_retainedFiles))
            {
                file.Delete();
            }
        }

        private static void TryRun(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Nothing useful can be done when the log itself cannot be written.
            }
        }

        private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel))
                {
                    provider.Write(logLevel, category, formatter(state, exception), exception);
                }
            }
        }
    }
}
