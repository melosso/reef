namespace Reef.Core.Workflows.Models;

public sealed record FailedRow(Dictionary<string, object?> Row, string Error)
{
    public const string Column = "error";

    public Dictionary<string, object?> WithError() => new(Row) { [Column] = Error };
}
