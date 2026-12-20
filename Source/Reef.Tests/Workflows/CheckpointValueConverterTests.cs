using System.Text.Json;
using FluentAssertions;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;

namespace Reef.Tests.Workflows;

public class CheckpointValueConverterTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new CheckpointValueConverter() } };

    [Fact]
    public void RowsKeepTheirTypesThroughACheckpoint()
    {
        var row = new Dictionary<string, object?>
        {
            ["Text"] = "Noor",
            ["Flag"] = true,
            ["Null"] = null,
            ["DbNull"] = DBNull.Value,
            ["Int"] = 7,
            ["Long"] = 9_000_000_000L,
            ["Short"] = (short)3,
            ["Byte"] = (byte)2,
            ["Decimal"] = 4120.50m,
            ["Double"] = 0.1,
            ["Float"] = 1.5f,
            ["Date"] = new DateTime(2026, 12, 18, 10, 40, 0, DateTimeKind.Utc),
            ["Local"] = new DateTime(2026, 12, 18, 10, 40, 0, DateTimeKind.Unspecified),
            ["Offset"] = new DateTimeOffset(2026, 12, 18, 10, 40, 0, TimeSpan.FromHours(1)),
            ["Day"] = new DateOnly(2026, 12, 18),
            ["Time"] = new TimeOnly(10, 40),
            ["Span"] = TimeSpan.FromMinutes(90),
            ["Guid"] = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
            ["Bytes"] = new byte[] { 1, 2, 3 },
            ["Nested"] = new Dictionary<string, object?> { ["At"] = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
            ["List"] = new List<object?> { 1m, "two" }
        };
        var items = new WorkflowItems { Items = [row] };
        var state = new Dictionary<string, object> { ["remaining"] = new List<Dictionary<string, object?>> { new() { ["Id"] = 1L } } };

        var back = JsonSerializer.Deserialize<WorkflowItems>(JsonSerializer.Serialize(items, Json), Json)!.Items[0];
        var kept = JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(state, Json), Json)!;

        foreach (var (key, value) in row.Where(r => r.Key is not "Nested" and not "List"))
        {
            back[key].Should().BeEquivalentTo(value, key);
            back[key]?.GetType().Should().Be(value?.GetType(), key);
        }
        ((DateTime)back["Date"]!).Kind.Should().Be(DateTimeKind.Utc);
        ((Dictionary<string, object?>)back["Nested"]!)["At"].Should().Be(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        back["List"].Should().BeEquivalentTo(new List<object?> { 1m, "two" });
        kept["remaining"].Should().BeOfType<List<Dictionary<string, object?>>>().Which[0]["Id"].Should().Be(1L);
    }
}
