using FluentAssertions;
using Reef.Core.Services;
using Serilog;
using Serilog.Events;

namespace Reef.Tests.Services;

public sealed class ApplicationLogReaderTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
    private readonly ApplicationLogReader _reader;

    public ApplicationLogReaderTests()
    {
        _reader = new(Path.Combine(_directory.FullName, "reef-.log"));
        File.WriteAllText(Path.Combine(_directory.FullName, "reef-20261219.log"), """
            2026-12-19 10:00:00 [INF] [Orders] Starting
            2026-12-19 10:00:01 [WRN] Slow lookup
            2026-12-19 10:00:02 [ERR] [Orders] Could not import
            System.Exception: Record missing
               at Import.Execute(Object[] args)
            2026-12-19 10:00:02 [FTL] Stopping
            """);
    }

    [Fact]
    public async Task FindsTheActiveRollingFileInTheConfiguredDirectory()
    {
        var path = Path.Combine(_directory.FullName, "custom", "service-.log");
        using var logger = new LoggerConfiguration().WriteTo.File(path, rollingInterval: RollingInterval.Day).CreateLogger();
        logger.Warning("Slow query");

        var page = await new ApplicationLogReader(path).ReadAsync(1, 50, null, null, null, TestContext.Current.CancellationToken);

        page.FileName.Should().StartWith("service-").And.EndWith(".log");
        page.Data.Should().ContainSingle().Which.Message.Should().Be("Slow query");
    }

    [Fact]
    public async Task PagesEventsNewestFirstWithTheWholeException()
    {
        var page = await _reader.ReadAsync(1, 2, null, null, null, TestContext.Current.CancellationToken);
        page.TotalCount.Should().Be(4);
        page.Data.Select(e => e.Severity).Should().Equal(LogEventLevel.Fatal, LogEventLevel.Error);
        page.Data[1].Message.Should().Be("[Orders] Could not import");
        page.Data[1].Details.Should().StartWith("System.Exception").And.Contain("Object[] args");
        var next = await _reader.ReadAsync(2, 2, null, null, null, TestContext.Current.CancellationToken);
        next.Data.Select(e => e.Level).Should().Equal("WRN", "INF");
    }

    [Fact]
    public async Task FiltersByExactOrMinimumSeverityAndCountsSearchResultsAcrossPages()
    {
        var page = await _reader.ReadAsync(1, 1, null, "Error", "orders", TestContext.Current.CancellationToken);
        page.Data.Should().ContainSingle().Which.Line.Should().Be(3);
        page.Counts.Should().Contain("Information", 1).And.Contain("Error", 1);
        var errors = await _reader.ReadAsync(1, 50, "ERR", null, null, TestContext.Current.CancellationToken);
        errors.Data.Select(e => e.Level).Should().Equal("FTL", "ERR");
        var trace = await _reader.ReadAsync(1, 50, "Warning", null, "record missing", TestContext.Current.CancellationToken);
        trace.Data.Should().ContainSingle().Which.Level.Should().Be("ERR");
    }

    [Fact]
    public async Task ReturnsAnEmptyPageWhenNoLogFileExists()
    {
        var reader = new ApplicationLogReader(Path.Combine(_directory.FullName, "other-.log"));
        var result = await reader.ReadAsync(1, 100, null, null, null, TestContext.Current.CancellationToken);
        result.Data.Should().BeEmpty();
        result.FileName.Should().BeNull();
    }

    [Fact]
    public async Task HistoryCombinesRollingFilesAndHidesLegacyCredentials()
    {
        const string run = "01JKJVC00JMZFBK6S7VAD0FB58";
        File.WriteAllText(Path.Combine(_directory.FullName, "reef-20261220.log"), """
            2026-12-20 10:00:00 [WRN] Created the first admin account test with one-time password private
            {"@t":"2026-12-20T11:00:00Z","@m":"Finished","EventName":"Workflow.Completed","ExecutionId":"01JKJVC00JMZFBK6S7VAD0FB58","DurationMs":120}
            {"@t":
            """);
        File.SetLastWriteTimeUtc(Path.Combine(_directory.FullName, "reef-20261219.log"), DateTime.UtcNow.AddDays(-2));
        var ct = TestContext.Current.CancellationToken;
        var page = await _reader.ReadAsync(1, 100, null, null, null, ct, new(0, null, null));
        page.TotalCount.Should().Be(6);
        page.Data[0].Details.Should().Contain("DurationMs = 120");
        page.Data[1].Message.Should().NotContain("private");
        var filtered = await _reader.ReadAsync(1, 100, null, null, null, ct, new(null, null, run));
        filtered.Data.Should().ContainSingle().Which.EventName.Should().Be("Workflow.Completed");
    }

    public void Dispose() => _directory.Delete(true);
}
