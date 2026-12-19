using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Overflow.ServiceDefaults;

namespace Overflow.UnitTests;

public class StandardJsonConsoleFormatterTests
{
    private static JsonElement Format(LogLevel level, string message, Exception? exception = null)
    {
        var options = Options.Create(new StandardJsonConsoleFormatterOptions { ServiceName = "overflow-test" });
        var formatter = new StandardJsonConsoleFormatter(options);
        var entry = new LogEntry<string>(level, "Test.Category", new EventId(1), message, exception, (s, _) => s);
        using var writer = new StringWriter();
        formatter.Write(in entry, null, writer);
        var text = writer.ToString();
        Assert.Single(text.TrimEnd().Split('\n'));
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Theory]
    [InlineData(LogLevel.Trace, "trace")]
    [InlineData(LogLevel.Debug, "debug")]
    [InlineData(LogLevel.Information, "info")]
    [InlineData(LogLevel.Warning, "warn")]
    [InlineData(LogLevel.Error, "error")]
    [InlineData(LogLevel.Critical, "error")]
    public void Writes_lower_case_level(LogLevel level, string expected)
    {
        Assert.Equal(expected, Format(level, "hello").GetProperty("level").GetString());
    }

    [Fact]
    public void Writes_required_fields_on_one_line()
    {
        var json = Format(LogLevel.Information, "line one\nline two");
        Assert.Equal("line one\nline two", json.GetProperty("message").GetString());
        Assert.Equal("overflow-test", json.GetProperty("service.name").GetString());
        Assert.EndsWith("Z", json.GetProperty("timestamp").GetString());
        Assert.False(json.TryGetProperty("trace_id", out _));
    }

    [Fact]
    public void Writes_error_fields_for_exceptions()
    {
        var json = Format(LogLevel.Error, "failed", new InvalidOperationException("boom"));
        Assert.Equal("System.InvalidOperationException", json.GetProperty("error.type").GetString());
        Assert.Equal("boom", json.GetProperty("error.message").GetString());
    }

    [Fact]
    public void Writes_trace_and_span_ids_inside_an_activity()
    {
        using var source = new ActivitySource("test");
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        using var activity = source.StartActivity("op");
        Assert.NotNull(activity);

        var json = Format(LogLevel.Information, "in span");
        Assert.Equal(activity!.TraceId.ToHexString(), json.GetProperty("trace_id").GetString());
        Assert.Equal(activity.SpanId.ToHexString(), json.GetProperty("span_id").GetString());
    }
}
