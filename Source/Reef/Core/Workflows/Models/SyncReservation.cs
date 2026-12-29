using System.Text.Json.Serialization;
using Reef.Core.Services;
using Reef.Core.Workflows.Engine;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Reef.Core.Workflows.Models;

// The output rows of one Smart Sync step, kept through a pause so a later failure can send them again
public class SyncReservation
{
    public required string NodeId { get; init; }
    public required string Scope { get; init; }
    public required string[] Keys { get; init; }
    public required string Normalization { get; init; }
    public Dictionary<string, SyncReservedRow> Rows { get; init; } = [];
    // Row numbers in the checkpoint with their ID
    public Dictionary<int, string> Numbers { get; set; } = [];
    [JsonIgnore]
    public Dictionary<object, string> Ids { get; } = new(ReferenceEqualityComparer.Instance);

    public HashSet<string> FailedIds(List<FailedRow> failures, RowOrigins origins)
    {
        var failed = new HashSet<string>();
        foreach (var failure in failures)
        {
            var traced = origins.Trace(failure.Row).Where(Ids.ContainsKey).Select(r => Ids[r]).ToList();
            if (traced.Count > 0)
                failed.UnionWith(traced);
            else if (Id(failure.Row) is { } id)
                failed.Add(id);
        }
        // Rows that failed before this step can have another ID here
        var failedRows = failures.Select(f => f.Row).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        if (failedRows.Count > 0)
            failed.UnionWith(Ids.Where(p => origins.Trace((Row)p.Key).Any(failedRows.Contains)).Select(p => p.Value));
        return failed;
    }

    public string? Id(Row row)
    {
        var values = Keys.Select(key => row.FirstOrDefault(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value).ToArray();
        return values.Any(v => v is null or DBNull) ? null : DeltaSyncIdentityService.Key(values!, Normalization);
    }
}
