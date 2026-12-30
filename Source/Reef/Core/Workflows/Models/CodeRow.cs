namespace Reef.Core.Workflows.Models;

// Source is the number of the input row, or null for a new row
public sealed record CodeRow(Dictionary<string, object?> Values, int? Source);
