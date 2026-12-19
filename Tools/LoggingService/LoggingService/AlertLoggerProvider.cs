using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LoggingService;

// Turns Error and Critical log entries into alerts on the queue. Never blocks, never throws.
public sealed class AlertLoggerProvider(AlertQueue queue, IHostEnvironment env, TimeProvider time) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new AlertLogger(categoryName, queue, env, time);

    public void Dispose() { }

    private sealed class AlertLogger(string category, AlertQueue queue, IHostEnvironment env, TimeProvider time) : ILogger
    {
        // A failed alert must never raise another alert: skip the library's own logs and its HttpClient's.
        private readonly bool _isOwn = category.StartsWith("LoggingService", StringComparison.Ordinal)
            || category.StartsWith($"System.Net.Http.HttpClient.{AlertsExtensions.HttpClientName}", StringComparison.Ordinal);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel is LogLevel.Error or LogLevel.Critical && !_isOwn;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            // Never call formatter: the rendered message carries the log arguments (emails, ids).
            var template = (state as IEnumerable<KeyValuePair<string, object?>>)?
                .FirstOrDefault(p => p.Key == "{OriginalFormat}").Value as string ?? "(no message template)";

            queue.Write(new Alert(
                env.ApplicationName, env.EnvironmentName, Environment.MachineName, logLevel.ToString(), category,
                eventId.Id, Alert.Cut(template, Alert.MaxTemplateLength), Alert.Summarize(exception),
                Activity.Current?.TraceId.ToHexString(), time.GetUtcNow()));
        }
    }
}
