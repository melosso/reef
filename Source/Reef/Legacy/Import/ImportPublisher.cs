using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Database;
using Reef.Core.Secrets;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Legacy.Conversion;
using Reef.Legacy.Import.Exceptions;
using Reef.Legacy.Import.Models;

namespace Reef.Legacy.Import;

// Converts a private copy and moves it to the target only after every check passed
internal sealed class ImportPublisher(string folder, ImportRequest request)
{
    private readonly DatabaseConfig _config = new()
    {
        ConnectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(folder, "work.db"), Pooling = false }.ToString()
    };

    public async Task<long> PublishAsync(string snapshot, CancellationToken ct)
    {
        var encryption = OpenKeys();
        await using (var source = new SqliteConnection(snapshot))
            await source.ExecuteAsync(new CommandDefinition("VACUUM INTO @path", new { path = Path.Combine(folder, "work.db") }, cancellationToken: ct));
        await using var db = new SqliteConnection(_config.ConnectionString);
        await DecryptSourcesAsync(db, encryption, ct);
        var synced = await db.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT (SELECT count(*) FROM DeltaSyncState) + (SELECT count(*) FROM ImportDeltaSyncState)", cancellationToken: ct));

        await new WorkflowsMigration(_config.ConnectionString).ApplyAsync();
        await new UlidMigration(_config.ConnectionString).ApplyAsync();
        var workflows = new WorkflowService(new WorkflowStore(_config), new WorkflowSecrets(encryption, new ConnectionSecrets(_config, encryption)), new WorkflowTools([]));
        var reader = new LegacyProfileReader(_config);
        var converted = await new ProfileCutover(reader, new WorkflowConversionService(reader, workflows, _config), _config).RunAsync(ct);
        foreach (var workflow in (await workflows.ListAsync(ct)).Where(w => w.Active))
            await workflows.SetActiveAsync(workflow.Id!.Value, false, ct);

        await VerifyAsync(db, converted, synced, ct);
        await MoveToTargetAsync(db, ct);
        return synced;
    }

    // Works on a copy because opening the keys can create or rewrite files
    private EncryptionService OpenKeys()
    {
        try
        {
            EncryptionService.OpenDecryptor(request.KeyDirectory);
        }
        catch (Exception)
        {
            throw new ImportCheckException("Migration needs the original .core directory and ENCRYPTION_KEY.");
        }
        var copy = Directory.CreateDirectory(Path.Combine(folder, ".core")).FullName;
        File.Copy(Path.Combine(request.KeyDirectory, EncryptionService.PrivateKeyFileName), Path.Combine(copy, EncryptionService.PrivateKeyFileName));
        return new EncryptionService(folder, exactRoot: true);
    }

    // The converter reads plain settings and the workflow store encrypts the secrets again
    private static async Task DecryptSourcesAsync(SqliteConnection db, EncryptionService encryption, CancellationToken ct)
    {
        var sources = await db.QueryAsync<(int Id, string Config)>(new CommandDefinition(
            "SELECT Id, SourceConfig FROM ImportProfiles WHERE instr(SourceConfig, @header) > 0", new { header = EncryptionService.EncryptedHeader }, cancellationToken: ct));
        foreach (var (id, value) in sources.ToList())
        {
            var config = encryption.IsEncrypted(value) ? encryption.Decrypt(value) : value;
            if (config.Contains(EncryptionService.EncryptedHeader, StringComparison.Ordinal))
                throw new ImportCheckException($"Import profile {id} has separately encrypted source settings that need manual review.");
            await db.ExecuteAsync(new CommandDefinition("UPDATE ImportProfiles SET SourceConfig = @config WHERE Id = @id", new { id, config }, cancellationToken: ct));
        }
    }

    private async Task VerifyAsync(SqliteConnection db, int converted, long synced, CancellationToken ct)
    {
        await DatabaseStartup.EnsureSupportedAsync(_config.ConnectionString);
        var workflows = await db.ExecuteScalarAsync<int>(new CommandDefinition("SELECT count(*) FROM Workflows", cancellationToken: ct));
        var scoped = await db.ExecuteScalarAsync<long>(new CommandDefinition("SELECT count(*) FROM DeltaSyncState WHERE Scope IS NOT NULL", cancellationToken: ct));
        if (workflows != converted || scoped != synced)
            throw new ImportCheckException("The converted workflows or Smart Sync history are incomplete.");
        if (await db.ExecuteScalarAsync<string>(new CommandDefinition("PRAGMA integrity_check(1)", cancellationToken: ct)) != "ok" ||
            await db.ExecuteScalarAsync<string>(new CommandDefinition("PRAGMA foreign_key_check", cancellationToken: ct)) is not null)
            throw new ImportCheckException("The converted database failed its integrity check.");
    }

    private async Task MoveToTargetAsync(SqliteConnection db, CancellationToken ct)
    {
        var partial = $"{request.Target}.{Guid.NewGuid():N}.partial";
        try
        {
            await db.ExecuteAsync(new CommandDefinition("VACUUM INTO @partial", new { partial }, cancellationToken: ct));
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(partial, File.GetUnixFileMode(request.Source));
            File.Move(partial, request.Target);
        }
        finally
        {
            File.Delete(partial);
        }
    }
}
