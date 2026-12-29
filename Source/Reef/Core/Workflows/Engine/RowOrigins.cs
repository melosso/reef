using System.Runtime.CompilerServices;
using Reef.Core.Workflows.Models;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Reef.Core.Workflows.Engine;

// Remembers which row a rebuilt row was made from, because later steps can rename or drop its ID
public class RowOrigins(bool tracksSteps = false)
{
    private readonly ConditionalWeakTable<Row, Row[]> _origins = [];
    private readonly Dictionary<string, HashSet<object>> _steps = [];

    public Row Link(Row row, params Row[] sources)
    {
        var origins = sources.Where(s => !ReferenceEquals(s, row)).ToArray();
        if (origins.Length > 0)
            _origins.TryAdd(row, origins);
        return row;
    }

    // Keeps the rows of every pass, because a loop replaces the latest output
    public void Record(string stepId, Dictionary<string, WorkflowItems> outputs)
    {
        if (!tracksSteps)
            return;
        if (!_steps.TryGetValue(stepId, out var rows))
            _steps[stepId] = rows = new(ReferenceEqualityComparer.Instance);
        rows.UnionWith(outputs.Values.SelectMany(o => o.Items));
    }

    // The row itself first, then every row it was made from
    public IEnumerable<Row> Trace(Row row) => Walk(row, null);

    // The nearest rows of a step that this row was made from
    public List<Row> From(string stepId, Row row) =>
        _steps.TryGetValue(stepId, out var rows) ? [.. Walk(row, rows).Where(rows.Contains)] : [];

    public CheckpointRows Save(IEnumerable<Row> known, IEnumerable<FailedRow> failures, List<SyncReservation> reservations)
    {
        var ids = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var rows = new List<Row>();
        List<int> positions = [.. known.Select(Id)];
        var count = rows.Count;
        List<CheckpointFailure> failed = [.. failures.Select(f => new CheckpointFailure(Id(f.Row), f.Error))];
        foreach (var reservation in reservations)
            reservation.Numbers = reservation.Ids.ToDictionary(p => Id((Row)p.Key), p => p.Value);
        var links = new List<int[]>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (_origins.TryGetValue(rows[i], out var origins))
                links.Add([i, .. origins.Select(Id)]);
        }
        return new CheckpointRows
        {
            TracksSteps = tracksSteps,
            Positions = positions,
            Others = rows[count..],
            Links = links,
            Steps = _steps.ToDictionary(s => s.Key, s => s.Value.Where(ids.ContainsKey).Select(r => ids[r]).ToList()),
            Failures = failed,
            Reservations = reservations
        };

        int Id(Row row)
        {
            if (ids.TryGetValue(row, out var id))
                return id;
            rows.Add(row);
            return ids[row] = rows.Count - 1;
        }
    }

    // Reading a checkpoint makes a copy of each row per list, so the lists get the same row back
    public static (RowOrigins Origins, List<FailedRow> Failures) Restore(CheckpointRows saved, IEnumerable<List<Row>> lists)
    {
        var rows = new List<Row>();
        var position = 0;
        foreach (var list in lists)
        {
            for (var i = 0; i < list.Count; i++)
            {
                var id = saved.Positions[position++];
                if (id == rows.Count)
                    rows.Add(list[i]);
                else
                    list[i] = rows[id];
            }
        }
        rows.AddRange(saved.Others);
        var origins = new RowOrigins(saved.TracksSteps);
        foreach (var link in saved.Links)
            origins._origins.Add(rows[link[0]], [.. link.Skip(1).Select(id => rows[id])]);
        foreach (var (step, ids) in saved.Steps)
            origins._steps[step] = new(ids.Select(id => rows[id]), ReferenceEqualityComparer.Instance);
        foreach (var reservation in saved.Reservations)
            foreach (var (number, id) in reservation.Numbers)
                reservation.Ids[rows[number]] = id;
        return (origins, [.. saved.Failures.Select(f => new FailedRow(rows[f.Row], f.Error))]);
    }

    private IEnumerable<Row> Walk(Row row, HashSet<object>? stopAt)
    {
        var open = new Stack<Row>([row]);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        while (open.TryPop(out var next))
        {
            if (!seen.Add(next))
                continue;
            yield return next;
            if (stopAt?.Contains(next) != true && _origins.TryGetValue(next, out var origins))
                foreach (var origin in origins)
                    open.Push(origin);
        }
    }
}
