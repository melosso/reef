using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Reef.Legacy.Conversion;
using Reef.Legacy.Models;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class UnsupportedCommandCutoverTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private SqliteConnection ReefDb() => new($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False");

    [Fact(DisplayName = "A profile with an unsupported command becomes a workflow that is off with that step disabled")]
    public async Task UnsupportedCommandIsDisabled()
    {
        var shopDb = Path.Combine(factory.DataFolder, $"probe-{Guid.NewGuid():N}.db");
        await using (var shop = new SqliteConnection($"Data Source={shopDb};Pooling=False"))
            await shop.ExecuteAsync("CREATE TABLE Orders (OrderId INTEGER PRIMARY KEY, Customer TEXT)");

        var client = await factory.CreateAdminClientAsync();
        var connection = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections",
            new { name = $"Probe {Guid.NewGuid():N}", type = "Sqlite", connectionString = $"Data Source={shopDb}", isActive = true, hash = "" }, _ct));
        await using var db = ReefDb();
        var connectionId = await db.ExecuteScalarAsync<long>("SELECT Id FROM Connections WHERE Ulid = @connection", new { connection });
        var destinationId = await db.ExecuteScalarAsync<long>("SELECT Id FROM Destinations WHERE Type = 1 ORDER BY Id LIMIT 1");
        await db.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS Profiles (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, ConnectionId INTEGER, Query TEXT, IsEnabled INTEGER NOT NULL DEFAULT 1,
                OutputDestinationId INTEGER, OutputFormat TEXT, SplitEnabled INTEGER NOT NULL DEFAULT 0, SplitKeyColumn TEXT, SplitFilenameTemplate TEXT,
                DeltaSyncEnabled INTEGER NOT NULL DEFAULT 0, DeltaSyncReefIdColumn TEXT, EmailApprovalRoles TEXT,
                PreProcessType TEXT, PreProcessConfig TEXT, PostProcessType TEXT, PostProcessConfig TEXT);
            """);
        foreach (var column in new[] { "PreProcessType", "PreProcessConfig" })
        {
            try { await db.ExecuteAsync($"ALTER TABLE Profiles ADD COLUMN {column} TEXT"); }
            catch (SqliteException) { }
        }
        var profileId = await db.ExecuteScalarAsync<long>("""
            INSERT INTO Profiles (Name, ConnectionId, Query, OutputDestinationId, OutputFormat, PreProcessType, PreProcessConfig)
            VALUES ('Probe script', @connectionId, 'SELECT 1', @destinationId, 'CSV', 'Script', '{"Type":"Script","Interpreter":"pwsh","ScriptPathOrInline":"Write-Output 1","ScriptIsInline":true}')
            RETURNING Id
            """, new { connectionId, destinationId });

        var service = new WorkflowConversionService(new LegacyProfileReader(factory.Services.GetRequiredService<DatabaseConfig>()), factory.Services.GetRequiredService<Core.Workflows.WorkflowService>(), factory.Services.GetRequiredService<DatabaseConfig>());
        var conversion = await service.ConvertExportAsync((int)profileId, null, _ct);
        conversion.Workflow.Active.Should().BeFalse();
        var step = conversion.Workflow.Nodes.Single(n => n.Id == "pre");
        step.Disabled.Should().BeTrue();
        step.Config!.ToJsonString().Should().Contain("Write-Output 1");
        conversion.Notes.Should().Contain(n => n.Contains("Step pre is disabled"));
        await db.ExecuteAsync("DELETE FROM Profiles WHERE Id = @profileId", new { profileId });
    }
}
