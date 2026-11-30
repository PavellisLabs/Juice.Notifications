using Microsoft.Extensions.Logging;

namespace Juice.Notifications.IntegrationTests
{
    /// <summary>Writes the host's errors to a file next to the tests (errors.log), so a 500 in a test can be explained.</summary>
    public sealed class ErrorLogProvider : ILoggerProvider
    {
        private static readonly object Gate = new();
        public static readonly string Path = System.IO.Path.Combine(AppContext.BaseDirectory, "errors.log");

        public ILogger CreateLogger(string categoryName) => new Logger(categoryName);

        public void Dispose()
        {
        }

        private sealed class Logger(string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            // Errors; and what the stages and the storm guard say below that (a lease lost, a storm begun, a notice that failed), which is what a stall leaves.
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error
                || (logLevel >= LogLevel.Information && (category.StartsWith("Juice.Notifications.Stages", StringComparison.Ordinal) || category.StartsWith("Juice.Notifications.Storms", StringComparison.Ordinal)));

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel))
                {
                    return;
                }
                lock (Gate)
                {
                    File.AppendAllText(Path, $"{DateTimeOffset.UtcNow:O} {logLevel} {category}: {formatter(state, exception)}\n{exception}\n\n");
                }
            }
        }
    }
}
