using Reef.Core.Models;

namespace Reef.Core.Workflows.Models;

// The settings that decide the key and hash of a row
public record SyncStateSettings
{
    public string? Columns { get; init; }
    public bool MatchEntireRow { get; init; }
    public string? HashAlgorithm { get; init; }
    public int DecimalPlaces { get; init; }
    public string? IdNormalization { get; init; }
    public bool RemoveNonPrintable { get; init; }

    public static SyncStateSettings From(DeltaSyncConfig config) => new()
    {
        Columns = string.Join(", ", config.KeyColumns),
        MatchEntireRow = config.MatchEntireRow,
        HashAlgorithm = config.HashAlgorithm,
        DecimalPlaces = config.NumericPrecision,
        IdNormalization = config.ReefIdNormalization,
        RemoveNonPrintable = config.RemoveNonPrintable
    };

    public string? Difference(SyncStateSettings step) =>
        MatchEntireRow != step.MatchEntireRow || Columns != step.Columns ? "key columns"
        : HashAlgorithm != step.HashAlgorithm ? "hash algorithms"
        : DecimalPlaces != step.DecimalPlaces ? "decimal places"
        : IdNormalization != step.IdNormalization ? "ID settings"
        : RemoveNonPrintable != step.RemoveNonPrintable ? "settings for invisible characters"
        : null;
}
