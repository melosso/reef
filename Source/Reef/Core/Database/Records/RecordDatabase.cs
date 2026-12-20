using Baseport.Client;
using Microsoft.Data.Sqlite;
using Reef.Core.Models;
using Reef.Core.Services;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Reef.Core.Database.Records;

public sealed class RecordDatabase(IHttpClientFactory clients, EncryptionService encryption)
{
    internal Task<SqliteConnection> SnapshotAsync(string type, string value, int timeout, CancellationToken ct) =>
        RunAsync(type, value, timeout, ct, (settings, http, token) =>
            RecordSnapshot.CreateAsync(ReadAsync(type, settings, http, false, token), settings.Table, token));

    internal Task<JsonObject?> ProbeAsync(string type, string value, CancellationToken ct, string? table = null) =>
        RunAsync<JsonObject?>(type, value, 15, ct, async (settings, http, token) =>
        {
            if (table is not null) RequireTable(settings, table);
            await foreach (var row in ReadAsync(type, settings, http, true, token)) return row;
            return null;
        });

    private static void RequireTable(RecordConnection settings, string table)
    {
        if (table != settings.Table)
            throw new InvalidOperationException("The target table must match the API name in the connection.");
    }

    internal Task<ImportBatchResult> InsertAsync(Connection connection, ImportWriteContext context,
        IReadOnlyList<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        if (!connection.IsActive)
            throw new InvalidOperationException("The target connection is inactive.");
        if (context.LoadStrategy is not ("Append" or "Insert"))
            throw new InvalidOperationException($"{connection.Type} supports Insert new only and Always insert.");

        return RunAsync(connection.Type, connection.ConnectionString, context.CommandTimeoutSeconds, ct,
            async (settings, http, token) =>
            {
                RequireTable(settings, context.TargetTable);

                var result = new ImportBatchResult();
                var baseport = IsBaseport(connection.Type) ? BaseportApi(settings, http) : null;
                var trail = baseport is null ? TrailApi(settings, http, token) : null;
                foreach (var row in rows)
                {
                    token.ThrowIfCancellationRequested();
                    if (baseport is not null) await baseport.CreateAsync(row, token);
                    else await trail!.Create(row);
                    result.RowsInserted++;
                }
                return result;
            });
    }

    private async Task<T> RunAsync<T>(string type, string value, int timeout, CancellationToken ct,
        Func<RecordConnection, HttpClient, CancellationToken, Task<T>> run)
    {
        var settings = RecordConnection.Parse(type, encryption.DecryptField(value) ?? "");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(timeout));
        using var http = clients.CreateClient(nameof(RecordDatabase));
        http.BaseAddress = settings.Url;
        try
        {
            return await run(settings, http, limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"{type} request timed out.");
        }
        catch (Exception ex) when (ex is BaseportException or TrailBase.FetchException or HttpRequestException)
        {
            var status = ex switch
            {
                BaseportException b => b.StatusCode,
                TrailBase.FetchException t => t.Status,
                _ => ((HttpRequestException)ex).StatusCode
            };
            throw new InvalidOperationException(status is null
                ? $"Could not reach {type}. Check the server URL."
                : $"{type} returned HTTP {(int)status}. Check the table name and access permissions.");
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException($"{type} returned an invalid record response.");
        }
    }

    private static bool IsBaseport(string type) => type.Equals("Baseport", StringComparison.OrdinalIgnoreCase);

    private static IRecordApi BaseportApi(RecordConnection settings, HttpClient http)
    {
        var client = new BaseportClient(settings.Url.AbsoluteUri, http);
        client.UseApiToken(settings.Token);
        return client.Records(Uri.EscapeDataString(settings.Table));
    }

    private static TrailBase.RecordApi TrailApi(RecordConnection settings, HttpClient http, CancellationToken ct)
    {
        if (settings.Token.Length > 0)
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.Token);
        var client = new TrailBase.Client(settings.Url.AbsoluteUri, transport: new TrailBaseTransport(http, ct));
        return client.Records(Uri.EscapeDataString(settings.Table));
    }

    private static async IAsyncEnumerable<JsonObject> ReadAsync(string type, RecordConnection settings,
        HttpClient http, bool probe, [EnumeratorCancellation] CancellationToken ct)
    {
        if (IsBaseport(type))
        {
            var api = BaseportApi(settings, http);
            string? next = null;
            do
            {
                var page = await api.ListFromCursorAsync(next, pageSize: probe ? 1 : 200, cancellationToken: ct);
                foreach (var record in page.Rows)
                {
                    var row = record.Data.Deserialize<JsonObject>() ?? throw new InvalidDataException("Missing Baseport record data.");
                    if (!row.TryAdd("_id", record.Id) || !row.TryAdd("_created_at", record.CreatedAt.ToString("O"))
                        || !row.TryAdd("_updated_at", record.UpdatedAt.ToString("O")))
                        throw new InvalidDataException("A Baseport field conflicts with a system column.");
                    yield return row;
                }
                if (page.HasMore && (string.IsNullOrEmpty(page.NextCursor) || page.NextCursor == next))
                    throw new InvalidDataException("Baseport did not supply a new cursor for the next page.");
                next = page.NextCursor;
            } while (next is not null && !probe);
            yield break;
        }

        var trail = TrailApi(settings, http, ct);
        string? cursor = null;
        int? offset = null;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var page = await trail.List(new TrailBase.Pagination(probe ? 1 : 50, cursor, offset));
            if (page.records.Count == 0) yield break;
            foreach (var row in page.records) yield return row;
            if (probe) yield break;
            if (page.cursor is null && cursor is not null) yield break;
            if (page.cursor is not null && page.cursor == cursor)
                throw new InvalidDataException("TrailBase returned a repeated cursor.");
            cursor = page.cursor;
            if (cursor is null)
                offset = checked((offset ?? 0) + page.records.Count);
        }
    }
}
