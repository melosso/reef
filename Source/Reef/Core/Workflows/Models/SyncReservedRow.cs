namespace Reef.Core.Workflows.Models;

// No hash means a deleted row, no previous hash means a new row
public record SyncReservedRow(string? Hash, string? PreviousHash);
