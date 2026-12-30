namespace Reef.Core.Workflows.Models;

public class WorkflowItems
{
    public List<WorkflowColumn> Columns { get; init; } = new();
    public List<Dictionary<string, object?>> Items { get; init; } = new();
    public List<WorkflowFile> Files { get; init; } = new();
    public WorkflowSplit? Split { get; init; }

    public static WorkflowItems FromRows(IEnumerable<Dictionary<string, object?>> rows, List<WorkflowColumn>? columns = null)
    {
        var items = rows.ToList();
        return new() { Items = items, Columns = columns ?? WorkflowColumn.Infer(items) };
    }

    public WorkflowItems WithFiles(List<WorkflowFile> files) => new() { Columns = Columns, Items = Items, Files = files, Split = Split };

    // One batch per split value
    public IEnumerable<WorkflowBatch> Batches()
    {
        if (Split is null)
        {
            yield return new(null, [.. Items.Select(Row)]);
            yield break;
        }
        foreach (var group in Items.GroupBy(r => SplitKey(r.GetValueOrDefault(Split.Column))))
            yield return new(group.Key, [.. group.Select(r => Row(r).Where(c => !Split.ExcludeColumn || c.Key != Split.Column).ToDictionary())]);
    }

    private static Dictionary<string, object> Row(Dictionary<string, object?> row) => row.ToDictionary(c => c.Key, c => Engine.RowValues.Flat(c.Value) ?? DBNull.Value);

    private static string SplitKey(object? value) => value is null or DBNull ? "_NULL_" : value.ToString()?.Trim() is { Length: > 0 } text ? text : "_EMPTY_";

    public bool IsEmpty => Items.Count == 0 && Files.Count == 0;

    public static WorkflowItems Combine(IEnumerable<WorkflowItems> parts)
    {
        var list = parts.ToList();
        if (list.Count == 1)
            return list[0];
        return new WorkflowItems
        {
            Columns = [.. list.SelectMany(p => p.Columns).DistinctBy(c => c.Name)],
            Items = [.. list.SelectMany(p => p.Items)],
            Files = [.. list.SelectMany(p => p.Files).Distinct()],
            Split = list.Select(p => p.Split).FirstOrDefault(s => s is not null)
        };
    }

    // Files belong to the rows, a step that filters out every row passes no files
    public WorkflowItems WithRows(IEnumerable<Dictionary<string, object?>> rows, List<WorkflowColumn>? columns = null)
    {
        var items = rows.ToList();
        return new() { Columns = columns ?? Columns, Items = items, Files = items.Count == 0 && Items.Count > 0 ? [] : Files, Split = Split };
    }
}
