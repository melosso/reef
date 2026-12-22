namespace Reef.Legacy.Import.Models;

internal sealed record ImportRequest(string Source, string Target, string KeyDirectory, bool DryRun);
