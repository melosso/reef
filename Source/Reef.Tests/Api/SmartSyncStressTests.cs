using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Reef.Core.Models;
using Reef.Core.Services;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class SmartSyncStressTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly string _database = $"Data Source={Path.Combine(factory.DataFolder, $"sync-{Guid.NewGuid():N}.db")};Pooling=False";
    private readonly string _scope = $"stress:{Guid.NewGuid():N}";
    private readonly DeltaSyncConfig _settings = new() { Enabled = true, ReefIdColumn = "id" };

    private string ReefDatabase => $"Data Source={Path.Combine(factory.DataFolder, "Reef.db")}";

    private DeltaSyncService Service => new(new DatabaseConfig { ConnectionString = ReefDatabase }, new DeltaSyncIdentityService());

    private async Task ExecuteAsync(string sql, string? database = null)
    {
        await using var db = new SqliteConnection(database ?? _database);
        await db.ExecuteAsync(sql);
    }

    private async Task<string> ConnectAsync(HttpClient client) =>
        await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections", new { name = $"Sync {Guid.NewGuid():N}", type = "Sqlite", connectionString = _database, isActive = true, hash = "" }, _ct));

    private static JsonObject Rows(string connection) => Node("rows", "query", new JsonObject { ["ConnectionId"] = connection, ["Query"] = "SELECT * FROM source" });

    private static int Count(JsonObject run, string node) => NodeRun(run, node)!["rowCount"]?.GetValue<int>() ?? 0;

    private static Dictionary<string, object> Row(object id, object value) => new() { ["id"] = id, ["value"] = value };

    private async Task<DeltaSyncResult> SyncAsync(IEnumerable<Dictionary<string, object>> rows, DeltaSyncConfig? settings = null)
    {
        await factory.CreateAdminClientAsync();
        var result = await Service.ProcessDeltaAsync(0, rows.Select(r => new Dictionary<string, object>(r)).ToList(), settings ?? _settings, _scope);
        await Service.CommitDeltaSyncAsync(0, 0, result, _scope);
        return result;
    }

    [Theory(DisplayName = "Smart Sync retries a failed row without its ID column")]
    [InlineData("excluded")]
    [InlineData("renamed")]
    [InlineData("renamed and sorted")]
    public async Task FailedRowWithoutItsIdComesBack(string shape)
    {
        await ExecuteAsync("CREATE TABLE source (id INTEGER, qty INTEGER); INSERT INTO source VALUES (1, 5), (2, 0), (3, 7); CREATE TABLE stock (code INTEGER, qty INTEGER CHECK (qty > 0));");
        var client = await factory.CreateAdminClientAsync();
        var connection = await ConnectAsync(client);
        var steps = new List<JsonObject> { Rows(connection), Node("sync", "deltasync", new JsonObject { ["IdColumn"] = "id", ["ExcludeIdColumn"] = shape == "excluded" }) };
        if (shape != "excluded")
            steps.Add(Node("map", "mapping", new JsonObject { ["Columns"] = new JsonArray(
                new JsonObject { ["sourceColumn"] = "id", ["targetColumn"] = "code" }, new JsonObject { ["sourceColumn"] = "qty", ["targetColumn"] = "qty" }) }));
        if (shape.EndsWith("sorted"))
            steps.Add(Node("order", "sort", new JsonObject { ["Columns"] = new JsonArray(new JsonObject { ["column"] = "qty" }) }));
        steps.Add(Node("save", "write", new JsonObject { ["To"] = "Database", ["ConnectionId"] = connection, ["Table"] = "stock", ["Load"] = "Append" }));
        var id = await CreateChainAsync(client, [.. steps]);

        var first = await RunAsync(client, id);
        var second = await RunAsync(client, id);

        NodeRun(first, "save")!["status"]!.GetValue<string>().Should().Be("Warning", first.ToJsonString());
        Count(second, "sync").Should().Be(1, second["nodes"]!.ToJsonString());
    }

    [Fact(DisplayName = "Parallel runs save each ID once")]
    public async Task ParallelRuns()
    {
        await ExecuteAsync("CREATE TABLE source (id INTEGER, qty INTEGER); WITH n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 2000) INSERT INTO source SELECT i, i FROM n;");
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateChainAsync(client, Rows(await ConnectAsync(client)), Node("sync", "deltasync", new JsonObject { ["IdColumn"] = "id" }));

        var runs = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => RunAsync(client, id)));

        runs.Should().OnlyContain(r => r["status"]!.GetValue<string>() == "Success");
        await using var db = new SqliteConnection(ReefDatabase);
        (await db.QuerySingleAsync<(long, long)>("SELECT COUNT(*), COUNT(DISTINCT ReefId) FROM DeltaSyncState WHERE Scope LIKE 'workflow:' || (SELECT Id FROM Workflows WHERE Ulid = @id) || ':%'", new { id })).Should().Be((2000, 2000));
        Count(await RunAsync(client, id), "sync").Should().Be(0);
    }

    [Fact(DisplayName = "A new server language keeps rows unchanged")]
    public async Task ServerLanguage()
    {
        var before = CultureInfo.CurrentCulture;
        List<Dictionary<string, object>> rows = [new() { ["id"] = 1.5m, ["Zone"] = "a", ["area"] = 2.25d, ["ångström"] = 3, ["_x"] = new DateTime(2026, 1, 2), ["B-c"] = -4L, ["Bb"] = new DateOnly(2026, 3, 4), ["span"] = TimeSpan.FromHours(1) }];
        try
        {
            CultureInfo.CurrentCulture = new("en-US");
            await SyncAsync(rows);
            foreach (var name in new[] { "nl-NL", "sv-SE", "tr-TR", "ar-SA", "" })
            {
                CultureInfo.CurrentCulture = new(name);
                var result = await SyncAsync(rows);
                (result.NewRows.Count, result.ChangedRows.Count, result.DeletedReefIds.Count).Should().Be((0, 0, 0), $"the culture is '{name}'");
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory(DisplayName = "An upgrade keeps rows unchanged")]
    [InlineData("nl-NL")]
    [InlineData("sv-SE")]
    [InlineData("en-US")]
    public async Task OlderState(string language)
    {
        await factory.CreateAdminClientAsync();
        var before = CultureInfo.CurrentCulture;
        List<Dictionary<string, object>> rows = [.. new[] { 1.5m, -2m, 3m }.Select(id => new Dictionary<string, object> { ["id"] = id, ["Zone"] = "z", ["area"] = -4L, ["_x"] = new DateOnly(2026, 3, 4), ["B"] = DBNull.Value })];
        var culture = new CultureInfo(language);
        var saved = new DeltaSyncResult { NewHashState = new DeltaSyncIdentityService().ResolveRows([.. rows.Select(r => new Dictionary<string, object>(r))], ["id"], _settings, culture).ToDictionary(r => r.Id!, r => r.Hash) };
        await Service.CommitDeltaSyncAsync(0, 0, saved, _scope);
        try
        {
            CultureInfo.CurrentCulture = culture;
            rows[2]["area"] = 9L;

            var upgraded = await SyncAsync(rows);
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var moved = await SyncAsync(rows);

            (upgraded.NewRows.Count, upgraded.ChangedRows.Count, upgraded.DeletedReefIds.Count).Should().Be((0, 1, 0));
            (moved.NewRows.Count, moved.ChangedRows.Count, moved.DeletedReefIds.Count).Should().Be((0, 0, 0));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory(DisplayName = "Smart Sync detects a changed value")]
    [InlineData(null, "NULL")]
    [InlineData(null, "")]
    [InlineData("a", "A")]
    [InlineData("a", "a ")]
    [InlineData(1L, 2L)]
    [InlineData(0.1, 0.2)]
    [InlineData(true, false)]
    public async Task ChangedValue(object? from, object? to)
    {
        await SyncAsync([Row(1, from ?? DBNull.Value)]);

        (await SyncAsync([Row(1, to ?? DBNull.Value)])).ChangedRows.Should().ContainSingle();
        (await SyncAsync([Row(1, to ?? DBNull.Value)])).UnchangedRows.Should().ContainSingle();
    }

    [Fact(DisplayName = "A failed save keeps the previous state")]
    public async Task CommitIsAtomic()
    {
        await SyncAsync([Row(1, "a"), Row(2, "b"), Row(3, "c")]);
        var before = await Service.GetPreviousHashStateAsync(0, _scope);
        var trigger = $"stop_{Guid.NewGuid():N}";
        await ExecuteAsync($"CREATE TRIGGER {trigger} BEFORE UPDATE OF IsDeleted ON DeltaSyncState WHEN NEW.IsDeleted = 1 AND NEW.Scope = '{_scope}' BEGIN SELECT RAISE(ABORT, 'disk full'); END", ReefDatabase);
        try
        {
            await FluentActions.Awaiting(() => SyncAsync([Row(1, "changed"), Row(4, "new")], new() { Enabled = true, ReefIdColumn = "id", IncludeDeleted = true })).Should().ThrowAsync<SqliteException>();
        }
        finally
        {
            await ExecuteAsync($"DROP TRIGGER {trigger}", ReefDatabase);
        }

        (await Service.GetPreviousHashStateAsync(0, _scope)).Should().BeEquivalentTo(before);
    }

    [Theory(DisplayName = "Smart Sync tracks 150 rounds of random changes")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RandomRounds(bool passDeleted)
    {
        var settings = new DeltaSyncConfig { Enabled = true, ReefIdColumn = "id", IncludeDeleted = passDeleted };
        var random = new Random(20261229);
        var model = new Dictionary<string, string>();
        var source = new Dictionary<string, string>();
        string[] odd = ["", " ", "é", "e\u0301", "ß", "SS", "0", "00", "-1", "😀", "a'b", "a\"b", "a;b=c", "null", "NULL", "\u200B", "İ", "i"];
        for (var round = 0; round < 150; round++)
        {
            for (var i = random.Next(0, 40); i > 0; i--)
            {
                var key = random.Next(4) == 0 ? odd[random.Next(odd.Length)].Trim() : random.Next(120).ToString(CultureInfo.InvariantCulture);
                if (random.Next(3) == 0) source.Remove(key);
                else source[key] = $"{random.Next(5)}";
            }
            if (round % 37 == 36) source.Clear();

            var result = await SyncAsync(source.OrderBy(_ => random.Next()).Select(r => Row(r.Key, r.Value)), settings);
            var missing = model.Keys.Except(source.Keys).ToList();
            var deletes = passDeleted && source.Count > 0;

            result.NewRows.Select(r => (string)r["id"]).Should().BeEquivalentTo(source.Keys.Except(model.Keys), $"round {round}");
            result.ChangedRows.Select(r => (string)r["id"]).Should().BeEquivalentTo(source.Where(r => model.TryGetValue(r.Key, out var old) && old != r.Value).Select(r => r.Key), $"round {round}");
            result.DeletedReefIds.Should().BeEquivalentTo(deletes ? missing : [], $"round {round}");
            result.NotMatchedReefIds.Should().BeEquivalentTo(deletes ? [] : missing, $"round {round}");
            if (deletes) model.Clear();
            foreach (var (key, value) in source) model[key] = value;
        }
    }

    [Fact(DisplayName = "Smart Sync handles 100,000 rows within a minute")]
    public async Task ManyRows()
    {
        const int total = 100_000;
        List<Dictionary<string, object>> rows = [.. Enumerable.Range(0, total).Select(i => Row(i, $"value {i}"))];
        var times = new List<string>();
        var settings = new DeltaSyncConfig { Enabled = true, ReefIdColumn = "id", IncludeDeleted = true };
        async Task<DeltaSyncResult> Timed(string name, IEnumerable<Dictionary<string, object>> input)
        {
            var watch = Stopwatch.StartNew();
            var result = await SyncAsync(input, settings);
            times.Add($"{name} {watch.Elapsed.TotalSeconds:F1} s");
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(60), string.Join(", ", times));
            return result;
        }

        (await Timed("first", rows)).NewRows.Should().HaveCount(total);
        (await Timed("same", rows)).UnchangedRows.Should().HaveCount(total);
        for (var i = 0; i < total; i += 100) rows[i] = Row(i, "changed");
        (await Timed("1% changed", rows)).ChangedRows.Should().HaveCount(total / 100);
        (await Timed("20,000 deleted", rows.Skip(20_000))).DeletedReefIds.Should().HaveCount(20_000);
        (await Timed("back", rows)).NewRows.Should().HaveCount(20_000);
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(", ", times));
    }
}
