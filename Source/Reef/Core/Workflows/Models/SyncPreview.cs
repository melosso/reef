namespace Reef.Core.Workflows.Models;

public sealed record SyncPreview(int New, int Changed, int Unchanged, int NotMatched, int Deleted);
