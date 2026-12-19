using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace Overflow.ServiceDefaults;

/// <summary>
/// Writes one JSON object per line following the Olympus observability standard:
/// <c>timestamp</c> (RFC 3339 UTC), lower-case <c>level</c>, <c>message</c>, <c>service.name</c>,
/// <c>trace_id</c>/<c>span_id</c> inside a span, and <c>error.type</c>/<c>error.message</c> on errors.
/// A single line per entry also keeps multi-line messages from being split by the log collector.
/// </summary>
public sealed class StandardJsonConsoleFormatter : ConsoleFormatter
{
    public const string FormatterName = "standard-json";

    private readonly string _serviceName;

    public StandardJsonConsoleFormatter(IOptions<StandardJsonConsoleFormatterOptions> options)
        : base(FormatterName)
    {
        _serviceName = options.Value.ServiceName;
    }

    public override void Write<TState>(
        in LogEntry<TState> logEntry,
        IExternalScopeProvider? scopeProvider,
        TextWriter textWriter)
    {
        var message = logEntry.Formatter?.Invoke(logEntry.State, logEntry.Exception);
        if (message is null && logEntry.Exception is null)
        {
            return;
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("timestamp", DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"));
            writer.WriteString("level", LevelName(logEntry.LogLevel));
            writer.WriteString("message", message ?? logEntry.Exception?.Message ?? string.Empty);
            writer.WriteString("service.name", _serviceName);
            writer.WriteString("category", logEntry.Category);

            var activity = Activity.Current;
            if (activity is not null)
            {
                writer.WriteString("trace_id", activity.TraceId.ToHexString());
                writer.WriteString("span_id", activity.SpanId.ToHexString());
            }

            if (logEntry.Exception is { } exception)
            {
                writer.WriteString("error.type", exception.GetType().FullName);
                writer.WriteString("error.message", exception.Message);
            }

            writer.WriteEndObject();
        }

        textWriter.WriteLine(System.Text.Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length));
    }

    internal static string LevelName(LogLevel level) => level switch
    {
        LogLevel.Trace => "trace",
        LogLevel.Debug => "debug",
        LogLevel.Information => "info",
        LogLevel.Warning => "warn",
        _ => "error",
    };
}

public sealed class StandardJsonConsoleFormatterOptions : ConsoleFormatterOptions
{
    public string ServiceName { get; set; } = "unknown";
}
