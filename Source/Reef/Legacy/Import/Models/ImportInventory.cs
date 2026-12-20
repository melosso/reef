namespace Reef.Legacy.Import.Models;

internal sealed record ImportInventory(IReadOnlyDictionary<string, long> Rows, long AssignedIds, int Credentials, int Workflows);
