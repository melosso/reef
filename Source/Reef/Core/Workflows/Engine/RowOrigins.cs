using System.Runtime.CompilerServices;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Reef.Core.Workflows.Engine;

// Remembers which row a rebuilt row was made from, because later steps can rename or drop its ID
public class RowOrigins
{
    // shortcut: links end at an approval pause, save them in the checkpoint when failures before a pause must come back
    private readonly ConditionalWeakTable<Row, Row[]> _origins = [];

    public Row Link(Row row, params Row[] sources)
    {
        var origins = sources.Where(s => !ReferenceEquals(s, row)).ToArray();
        if (origins.Length > 0)
            _origins.TryAdd(row, origins);
        return row;
    }

    // The row itself first, then every row it was made from
    public IEnumerable<Row> Trace(Row row)
    {
        var open = new Stack<Row>([row]);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        while (open.TryPop(out var next))
        {
            if (!seen.Add(next))
                continue;
            yield return next;
            if (_origins.TryGetValue(next, out var origins))
                foreach (var origin in origins)
                    open.Push(origin);
        }
    }
}
