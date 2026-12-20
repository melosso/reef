using System.Text.Json;
using Microsoft.Data.Sqlite;
using Reef.Core.Mcp.Models;

namespace Reef.Core.Mcp;

public sealed class McpSettingsStore(DatabaseConfig config)
{
    private readonly string _path = Path.GetFullPath(new SqliteConnectionStringBuilder(config.ConnectionString).DataSource) + ".mcp.json";
    private readonly SemaphoreSlim _writer = new(1, 1);

    public async Task<McpSettings> ReadAsync(CancellationToken ct)
    {
        try
        {
            await using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return await JsonSerializer.DeserializeAsync<McpSettings>(file, cancellationToken: ct)
                ?? throw new InvalidDataException("Invalid MCP settings");
        }
        catch (FileNotFoundException)
        {
            return new();
        }
    }

    public async Task<McpSettings?> SaveAsync(McpSettings settings, CancellationToken ct)
    {
        await _writer.WaitAsync(ct);
        var temporary = _path + "." + Guid.NewGuid().ToString("N");
        try
        {
            if ((await ReadAsync(ct)).Revision != settings.Revision)
                return null;
            var saved = settings with { Revision = checked(settings.Revision + 1) };
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(saved), ct);
            File.Move(temporary, _path, true);
            return saved;
        }
        finally
        {
            _writer.Release();
            File.Delete(temporary);
        }
    }
}
