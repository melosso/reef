using System.Text.RegularExpressions;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;

namespace Reef.Core.Services;

public sealed partial class SafeLogSink(Logger target) : ILogEventSink, IDisposable
{
    private const string Hidden = "[redacted]";
    private static readonly MessageTemplate Redacted = new MessageTemplateParser().Parse(Hidden);

    public void Emit(LogEvent source)
    {
        var properties = source.Properties.Select(p => new LogEventProperty(p.Key, SafeValue(p.Key, p.Value)));
        var template = SensitiveText().IsMatch(source.MessageTemplate.Text) ? Redacted : source.MessageTemplate;
        var clean = new LogEvent(source.Timestamp.ToUniversalTime(), source.Level, null, template,
            properties, source.TraceId ?? default, source.SpanId ?? default);
        if (source.Exception is { } ex)
        {
            clean.AddOrUpdateProperty(new("ExceptionType", new ScalarValue(ex.GetType().Name)));
            clean.AddOrUpdateProperty(new("StackTrace", new ScalarValue(ex.StackTrace)));
            if (source.Level == LogEventLevel.Fatal && ex is InvalidOperationException)
                clean.AddOrUpdateProperty(new("StartupError", new ScalarValue(Scrub(ex.Message))));
        }
        target.Write(clean);
    }

    public static bool IsSensitive(string name) => SensitiveName().IsMatch(name);

    private static LogEventPropertyValue SafeValue(string name, LogEventPropertyValue value)
    {
        if (IsSensitive(name) || value is not ScalarValue scalar)
            return new ScalarValue(Hidden);
        if (scalar.Value is not string text) return scalar;
        return new ScalarValue(Scrub(text).ReplaceLineEndings(" "));
    }

    public static string Scrub(string text) => SensitiveText().IsMatch(text) ? Hidden : text;

    [GeneratedRegex(@"password|secret|token|authorization|cookie|api.?key|connectionstring|webhookkey|privatekey|url$|uri$|^(@?body|payload|config|query|command|sql|parameters|requestpath|error|errormessage|response|headers|message)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveName();

    [GeneratedRegex("""one.time password|\bbearer\s+|(?:password|passwd|pwd|token|api[_-]?key|secret|authorization|cookie|signature|accesskey)["']?\s*[:=]|://[^\s/]+@|/webhooks/|\b(?:query|command|config):\s""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveText();

    public void Dispose() => target.Dispose();
}
