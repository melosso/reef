namespace Reef.Tests.Database;

public static class LegacyDatabase
{
    public static async Task<string> SchemaAsync(LegacyLayout layout, CancellationToken ct)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Database", "Fixtures", "v0.5.2.sql");
        var schema = (await File.ReadAllTextAsync(path, ct)).ReplaceLineEndings("\n");
        return layout switch
        {
            LegacyLayout.BeforeUlids => schema.Replace(",\n    Ulid TEXT NULL", "").Replace(",\n    KeyPrefix TEXT NULL", ""),
            LegacyLayout.UpgradedApprovals => schema
                .Replace("    RejectedByUserId INTEGER NULL,\n    RejectedAt TEXT NULL,\n    RejectionReason TEXT NULL,\n", "")
                .Replace(",\n    FOREIGN KEY (RejectedByUserId) REFERENCES Users(Id) ON DELETE SET NULL,\n    FOREIGN KEY (SkippedByUserId) REFERENCES Users(Id) ON DELETE SET NULL", "")
                .Replace("""
                    FOREIGN KEY (ProfileId) REFERENCES Profiles(Id) ON DELETE CASCADE,
                    FOREIGN KEY (ImportProfileId) REFERENCES ImportProfiles(Id) ON DELETE CASCADE,
                    FOREIGN KEY (DestinationId)
                """.ReplaceLineEndings("\n"), """
                    FOREIGN KEY (ProfileId) REFERENCES Profiles(Id) ON DELETE CASCADE,
                    FOREIGN KEY (DestinationId)
                """.ReplaceLineEndings("\n")),
            _ => schema
        };
    }
}
