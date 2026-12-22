using FluentAssertions;
using Reef.Core.Services;
using Serilog;
using Serilog.Context;
using Serilog.Formatting.Compact;

namespace Reef.Tests.Services;

public sealed class LogTemplateTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    public void Dispose() => _folder.Delete(true);

    [Fact]
    public void StructuredEventsKeepContextAndRemoveSensitiveValues()
    {
        var output = Path.Combine(_folder.FullName, "test.log");
        var target = new LoggerConfiguration().WriteTo.File(new RenderedCompactJsonFormatter(), output).CreateLogger();
        using var logger = new LoggerConfiguration().Enrich.FromLogContext().WriteTo.Sink(new SafeLogSink(target)).CreateLogger();
        using (LogContext.PushProperty("NodeId", "orders"))
            logger.Error(new InvalidOperationException("private exception"), "Failed {Password} {Token} {Query} {Name} {Value}",
                "private password", "private token", "private query", "line\nforged", "pwd=private");
        logger.Information("Finished");

        var lines = File.ReadAllLines(output);
        lines.Should().HaveCount(2);
        lines[0].Should().Contain("orders").And.Contain("InvalidOperationException").And.Contain("line forged").And.NotContain("private");
        lines[1].Should().NotContain("orders");
    }
}
