#!/usr/bin/env dotnet
#:project ../Source/Reef/Reef.csproj
#:property TargetFramework=net11.0
#:property PublishAot=false
#:include ErpDemo.cs
#:include ErpSync.cs
#:include Stress.cs
#:include OrderEmails.cs
#:include AccountEmails.cs
#:include LatencyCheck.cs
#:include WifiCheck.cs
#:include ContactCleanup.cs
#:include ContainerUpdates.cs

using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Database;
using Reef.Core.Data;
using Reef.Core.Models;
using Reef.Core.PublicIds;
using Reef.Core.Security;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Helpers;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

var rounds = args is ["--stress", var count] && int.TryParse(count, out var n) && n > 0 ? n : 0;
if (args is not ([] or ["--serve"]) && rounds == 0)
{
    Console.Error.WriteLine("Usage: dotnet run .contrib/SeedWorkflows.cs [-- --serve | --stress <rounds>]");
    return 1;
}

// Stress gets its own ports, so it runs next to a demo server
if (rounds > 0)
    Environment.SetEnvironmentVariable("REEF_MOCK_PORT", "8096");
var root = RootDirectory();
// Stress runs in a throwaway folder, so it never touches the demo data
var folder = Directory.CreateDirectory(rounds > 0 ? Path.Combine(Path.GetTempPath(), $"reef-stress-{Guid.NewGuid():N}") : Path.Combine(root, "data", "demo")).FullName;
var database = Path.Combine(folder, "Reef.db");
var staging = Path.Combine(folder, $"seed-{Guid.NewGuid():N}.db");
var exports = Path.Combine(folder, "exports");
var erp = Path.Combine(folder, "Erp.db");
var erpBackup = staging + ".erp";
var inbound = Directory.CreateDirectory(Path.Combine(folder, "inbound")).FullName;
const int demoId = DevelopmentDemo.ApplicationId;
const int ServerPort = 8085;

FileStream demoLock;
try
{
    demoLock = new FileStream(Path.Combine(folder, ".seed.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
}
catch (IOException)
{
    return Refuse("This script is already running.");
}
using var held = demoLock;

// A server started without this script does not hold the lock
var busy = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(e => e.Port).Intersect(rounds > 0 ? [MockHost.Port] : [ServerPort, MockHost.Port]).ToList();
if (busy.Count > 0)
    return Refuse($"Port {string.Join(" and ", busy)} is in use. Stop the demo server first.");
foreach (var path in new[] { database, erp }.Where(File.Exists))
{
    await using var old = new SqliteConnection(ConnectionString(path));
    await old.OpenAsync();
    if (await old.ExecuteScalarAsync<int>("PRAGMA application_id") != demoId)
        return Refuse($"{path} is not a demo database.");
}
// Opening it above already cleaned up after a killed server, so these files mean it is in use
if (new[] { database, erp }.Any(path => File.Exists(path + "-wal") || File.Exists(path + "-shm")))
    return Refuse("The demo database is open. Stop the demo server first.");

// Reef reads the same file, so the demo keys must use its encryption key
EnvFile.Load(root);

// Leftovers mean a seed was killed halfway, so the data is not trusted
var leftovers = Directory.GetFiles(folder, "seed-*");
var stressed = true;
if (args is [] || rounds > 0 || leftovers.Length > 0 || !File.Exists(database) || !File.Exists(erp))
    await SeedAsync();
else
    Console.WriteLine($"Keeping the data in {database}. Run without --serve to reset it.");

if (args is ["--serve"])
{
    Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Development");
    Environment.SetEnvironmentVariable("REEF_DEMO_DIRECTORY", folder);
    Environment.SetEnvironmentVariable("REEF_LISTEN_PORT", $"{ServerPort}");
    Environment.SetEnvironmentVariable("REEF_EXPORTS_PATH", exports);
    Environment.SetEnvironmentVariable("REEF_DATABASE_PATH", database);
    Environment.SetEnvironmentVariable("Serilog__WriteTo__0__Args__path", Path.Combine(folder, "log", "reef-.log"));
    await Reef.Program.Main([$"--urls=http://127.0.0.1:{ServerPort}", $"--ConnectionStrings:Reef={ConnectionString(database)}",
        $"--webroot={Path.Combine(root, "Source", "Reef", "wwwroot")}"]);
}
if (rounds > 0)
{
    held.Dispose();
    Directory.Delete(folder, recursive: true);
}
return stressed ? 0 : 1;

static int Refuse(string reason)
{
    Console.Error.WriteLine($"{reason} Nothing was changed.");
    return 1;
}

async Task SeedAsync()
{
    var done = false;
    await File.WriteAllBytesAsync(staging, []);
    foreach (var leftover in leftovers)
        File.Delete(leftover);
    try
    {
        // The connection holds the final path, so the old ERP moves aside until every check passes
        if (File.Exists(erp))
            File.Move(erp, erpBackup);
        await ErpDemo.CreateDatabaseAsync(ConnectionString(erp), demoId);

        var config = new ConfigurationManager { ["Reef:ExportsPath"] = exports };
        ExportRoot.Configure(config);
        var connectionString = ConnectionString(staging);
        var encryption = new EncryptionService(folder, exactRoot: true);
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton(new PublicIdMap(connectionString));
        Reef.Program.RegisterServices(services, config, encryption, connectionString);
        await using (var provider = services.BuildServiceProvider())
        await using (var scope = provider.CreateAsyncScope())
        {
            stressed = await SetupAsync(scope.ServiceProvider, connectionString, Path.Combine(root, "Templates"), exports, ConnectionString(erp), inbound, rounds);
        }
        await using (var db = new SqliteConnection(connectionString))
        {
            await db.OpenAsync();
            await db.ExecuteAsync($"PRAGMA application_id = {demoId}");
            await db.ExecuteAsync("PRAGMA journal_mode = DELETE");
        }
        File.Move(staging, database, overwrite: true);
        done = true;
        Console.WriteLine($"Seeded 22 workflows in {database}");
        Console.WriteLine($"XML exports and captured mail are in {exports}");
    }
    finally
    {
        if (!done)
        {
            File.Delete(erp);
            if (File.Exists(erpBackup))
                File.Move(erpBackup, erp);
        }
        File.Delete(erpBackup);
        File.Delete(staging);
        File.Delete(staging + ".bootstrap");
    }
}

static string RootDirectory([CallerFilePath] string source = "") =>
    Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, ".."));

static string ConnectionString(string path) => new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();

static async Task<int> CreateDatabaseAsync(IServiceProvider services, string cs)
{
    await services.GetRequiredService<DatabaseInitializer>().InitializeAsync();
    await new JobsMigration(cs).ApplyAsync();
    await new MfaMigration(cs).ApplyAsync();
    await new OidcMigration(cs).ApplyAsync();
    await new WorkflowsMigration(cs).ApplyAsync();
    await new UlidMigration(cs).ApplyAsync();
    await new ApiKeyPrefixMigration(cs).ApplyAsync();

    const string admin = "admin@reef.local";
    const string password = "reef-dev-password";
    var hasher = services.GetRequiredService<UserPasswordHasher>();
    await using var db = new SqliteConnection(cs);
    await db.OpenAsync();
    var userId = await db.QuerySingleAsync<int>("""
        UPDATE Users SET Username = @admin, Email = @admin, PasswordHash = @hash, PasswordChangeRequired = 0
        WHERE Role = 'Admin' RETURNING Id
        """, new { admin, hash = hasher.HashPassword(password) });
    var hash = await db.QuerySingleAsync<string>("SELECT PasswordHash FROM Users WHERE Username = @admin AND IsActive = 1 AND PasswordChangeRequired = 0", new { admin });
    if (!hasher.VerifyPassword(password, hash)) throw new InvalidOperationException("Demo sign-in failed.");

    return userId;
}

static async Task<bool> SetupAsync(IServiceProvider services, string cs, string directory, string exports, string erp, string inbound, int rounds)
{
    var userId = await CreateDatabaseAsync(services, cs);
    string Read(string file) => File.ReadAllText(Path.Combine(directory, file));

    string Sql(string file)
    {
        var match = Regex.Match(Read(file + ".md"), @"```sql\s+(.*?)```", RegexOptions.Singleline);
        if (!match.Success) throw new InvalidDataException($"Missing example SQL in {file}.md");
        var sql = Regex.Replace(match.Groups[1].Value, @"--[^\r\n]*|/\*.*?\*/", "", RegexOptions.Singleline);
        return sql.Trim().ReplaceLineEndings("\n")
            .Replace("FORMAT(GETDATE(), 'yyyy-MM-dd')", "date('now')")
            .Replace("FORMAT(DATEADD(day, 30, GETDATE()), 'yyyy-MM-dd')", "date('now', '+30 days')")
            .Replace("JSON_QUERY(", "json(");
    }

    const string invoice = "ERP_Example_-_Invoice_UBL_2.1_ScribanTemplate";
    const string ledger = "Accounting_Example_-_GL_Export_XML.ScribanTemplate";
    const string despatch = "ERP_Example_-_Despatch_Advice_UBL_2.1_ScribanTemplate";
    const string order = "WooCommerce_-_Email_Order_Confirmation.ScribanTemplate";
    const string alerts = "Email_-_System_Error_Notification.ScribanTemplate";
    var github = JsonNode.Parse(Read("Workflow_-_GitHub_Open_Issues_Digest.Workflow.json"))!;
    var invoiceSql = Sql(invoice);
    // Never valid, the demo shows where a run stops
    var despatchSql = Sql(despatch).Replace("FORMAT(GETDATE(), 'HH:mm:ss')", "time('now')").Replace("AS despatch_id,", "AS despatch_id, '' AS delivery_date,");
    const string despatchCheck = """
        CREATE TEMP TABLE DespatchAdvice (
          ID TEXT CONSTRAINT "ID is required" CHECK (ID <> ''),
          DeliveryDate TEXT CONSTRAINT "DeliveryDate is required" CHECK (DeliveryDate <> '')
        );
        INSERT INTO DespatchAdvice VALUES ({{ json.despatch_id }}, {{ json.delivery_date }});
        """;
    var ledgerSql = Sql(ledger).ReplaceLineEndings(" ").Replace("AS period_name", "AS export_period")
        .Replace("12 AS total_accounts", "2 AS total_accounts");
    var orderSql = File.ReadAllText(Path.Combine(RootDirectory(), ".contrib", "WooCommerceOrders.sql")).Replace("__ASSETS__", MockHost.Url + "/assets");
    await using var sample = new SqliteConnection("Data Source=:memory:");
    var orderRows = (await sample.QueryAsync<(long Id, string Number, string Subject)>($"SELECT order_id, order_number, subject FROM ({orderSql.TrimEnd().TrimEnd(';')})")).ToList();
    var orderIds = orderRows.Select(r => (int)r.Id).ToArray();
    var alertSql = Sql(alerts).Replace("CHECKSUM(NEWID())", "random()")
        .Replace("YEAR(GETDATE())", "strftime('%Y','now')").Replace("FORMAT(GETDATE(), 'yyyyMMdd')", "strftime('%Y%m%d','now')");
    alertSql = Regex.Replace(alertSql, @"FORMAT\(([^,]+), 'N0'\)", "printf('%,d', $1)");

    const string githubSql = """
        WITH issues(number, kind, title, author, age) AS (VALUES
          (41, 'issues', 'Missing order reference', 'alex', 8),
          (42, 'pull', 'Add invoice filters', 'octocat', 4),
          (12, 'issues', 'Retire legacy exporter', 'sam', 260)
        )
        SELECT 'https://api.github.com/repos/example/shop' AS repository_url, title,
          author AS "user.login", 'https://github.com/' || author AS "user.html_url",
          'https://github.com/example/shop/' || kind || '/' || number AS html_url,
          'open' AS state, datetime('now', '-' || age || ' days') AS created_at, datetime('now') AS updated_at
        FROM issues
        """;

    const string alertHtml = """
        <!doctype html>
        <html lang="en"><meta charset="utf-8"><title>{{ subject | html.escape }}</title>
        <body style="font:16px/1.5 system-ui;color:#172132;max-width:620px;margin:48px auto">
          <header>{{ company | html.escape }} · {{ environment | html.escape }}</header>
          <p style="color:{{ status_color }};background:{{ status_bg }};padding:8px">{{ severity_level | html.escape }}</p>
          <h1>{{ title | html.escape }}</h1><p>{{ body | html.escape }}</p>
          <table>{{ for detail in (parse_json details_json) }}
            <tr><th align="left">{{ detail.label | html.escape }}</th><td>{{ detail.value | html.escape }}</td></tr>
          {{ end }}</table>
          {{ if error_log }}<pre style="white-space:pre-wrap">{{ error_log | html.escape }}</pre>{{ end }}
          <p><a href="{{ action_url | html.escape }}">{{ action_text | html.escape }}</a></p>
          <footer>{{ note | html.escape }}</footer>
        </body></html>
        """;

    const string lostEventsHtml = """
        <!doctype html>
        <html lang="en"><meta charset="utf-8"><title>Account events were not saved</title>
        <body style="font:16px/1.5 system-ui;max-width:620px;margin:48px auto">
          <p>These emails were sent, but their events were not saved. Add the events to account_events by hand.</p>
          <table cellpadding="6">
            <tr><th align="left">event_id</th><th align="left">topic</th><th align="left">short_id</th><th align="left">Error</th></tr>
            {{ for row in rows }}<tr><td>{{ row.event_id | html.escape }}</td><td>{{ row.topic | html.escape }}</td><td>{{ row.short_id | html.escape }}</td><td>{{ row.error | html.escape }}</td></tr>
            {{ end }}
          </table>
        </body></html>
        """;

    var templates = new Dictionary<string, (string Format, string Body)>
    {
        ["UBL invoice"] = ("XML", Read(invoice + ".xml")),
        ["UBL despatch advice"] = ("XML", Read(despatch + ".xml")),
        ["General ledger"] = ("XML", Read(ledger + ".xml")),
        ["Order confirmation"] = ("HTML", Read(order + ".html")),
        ["Tracking update"] = ("HTML", Read("WooCommerce_-_Email_Tracking_Update.ScribanTemplate.html")),
        ["Confirm account"] = ("HTML", Read("Onboarding_-_Email_Confirm_Account.ScribanTemplate.html")),
        ["Account documents"] = ("HTML", Read("Onboarding_-_Email_Account_Documents.ScribanTemplate.html")),
        ["GitHub digest"] = ("HTML", Read("Email_-_GitHub_Open_Issues_Digest.ScribanTemplate.html")),
        ["Operations alert"] = ("HTML", alertHtml),
        ["Lost account events"] = ("HTML", lostEventsHtml)
    };

    var destinations = services.GetRequiredService<DestinationService>();
    var files = await destinations.CreateAsync(new Destination
    {
        Name = "Demo XML exports", Type = DestinationType.Local,
        ConfigurationJson = JsonSerializer.Serialize(new { BasePath = exports })
    });
    var mail = await destinations.CreateAsync(new Destination
    {
        Name = "Demo mail sink", Type = DestinationType.Email,
        ConfigurationJson = JsonSerializer.Serialize(new
        {
            EmailProvider = "Pickup", FromAddress = "reef@example.com", FromName = "Reef demo",
            ToAddresses = new[] { "inbox@example.com" }
        })
    });
    var settings = new NotificationSettings { DestinationId = mail.Id, DestinationName = mail.Name, RecipientEmails = "inbox@example.com" };
    if (!await services.GetRequiredService<AdminService>().UpdateNotificationSettingsAsync(settings))
        throw new InvalidOperationException("Could not configure the demo mail sink.");

    var connection = await services.GetRequiredService<ConnectionService>().CreateAsync(new Connection
    {
        Name = "Demo SQLite samples", Type = "Sqlite", ConnectionString = "Data Source=:memory:;Pooling=False", Hash = ""
    }, userId);
    var templateIds = new Dictionary<string, int>();
    var templateService = services.GetRequiredService<QueryTemplateService>();
    foreach (var (name, (format, body)) in templates)
    {
        var created = await templateService.CreateAsync(new QueryTemplate
        {
            Name = name, Type = QueryTemplateType.ScribanTemplate, OutputFormat = format, Template = body, Tags = "demo"
        });
        templateIds[name] = created.Id;
    }

    var workflows = services.GetRequiredService<WorkflowService>();
    var engine = services.GetRequiredService<WorkflowEngine>();
    var inbox = Directory.CreateDirectory(Path.Combine(exports, "mail")).FullName;
    // Every order email attaches the same example file
    const string orderPdf = "OrderConfirmation.pdf";
    var orderPdfBytes = File.ReadAllBytes(Path.Combine(RootDirectory(), ".contrib", orderPdf));
    File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(exports, "attachments")).FullName, orderPdf), orderPdfBytes);

    async Task WorkflowAsync(string name, string sql, string template, string expected, string? severity = null, string? syncColumn = null, string? noteUrl = null, string? check = null, string? attachment = null, (string Label, string Cron)? schedule = null)
    {
        var workflow = new WorkflowDocument { Name = name, Active = schedule != null };
        void Add(string id, string type, string label, object config)
        {
            if (workflow.Nodes.LastOrDefault() is { } previous)
                workflow.Edges.Add(new WorkflowEdge { From = previous.Id, FromPort = previous.Type == "if" ? "true" : "main", To = id });
            workflow.Nodes.Add(new WorkflowNode
            {
                Id = id, Type = type, Name = label, X = workflow.Nodes.Count * 240, Y = 200,
                Config = JsonSerializer.SerializeToNode(config)!.AsObject()
            });
        }

        if (schedule is { } due)
            Add("start", "schedule", due.Label, new { Repeat = "Cron", due.Cron });
        else
            Add("start", "manual", "Run example", new { });
        Add("source", "query", "Read sample rows", new { ConnectionId = connection, Query = sql });
        if (syncColumn != null)
            Add("sync", "deltasync", "Only new or changed orders", new { IdColumn = syncColumn });
        var digest = template == "GitHub digest";
        if (digest)
        {
            foreach (var step in github["nodes"]!.AsArray().OfType<JsonObject>())
            {
                var type = step["type"]!.GetValue<string>();
                if (type is "mapping" or "if")
                    Add(step["id"]!.ToString(), type, type == "mapping" ? "Map issue fields" : "Last six months", step["config"]!);
            }
        }
        if (severity != null)
            Add("filter", "if", "Select alert", new { Column = "severity_level", Operator = "equals", Value = severity });

        if (check != null)
            Add("check", "command", "Check required fields", new { Runs = "Query", ConnectionId = connection, Command = check, RunPerRow = true });

        var email = templates[template].Format == "HTML";
        if (email)
        {
            Add("mail", "email", "Capture email", new
            {
                DestinationId = mail.Id, TemplateId = templateIds[template], RecipientsFrom = "Fixed", Recipients = "inbox@example.com",
                Subject = digest ? "Weekly GitHub digest" : "", SubjectColumn = digest ? "" : "subject", SendAs = digest ? "All" : "Rows", RunPerRow = attachment != null,
                EmailAttachmentConfig = attachment is null ? null : new
                {
                    Enabled = true, Mode = "DirectPath", MissingFileStrategy = "Fail",
                    DirectPath = new { BaseDirectory = "attachments", FilenameTemplate = attachment }
                }
            });
            // Continues on error, a failed note must not send the mail again
            if (noteUrl != null)
                Add("note", "fetch", "Add order note", new
                {
                    From = "Http", Method = "POST", Settings = new { url = noteUrl, headerList = new[] { new { name = "Idempotency-Key", value = "note-{{ json.order_number }}" } } }, Body = """{"note":"Order confirmation sent by Reef","customer_note":false}""",
                    RunPerRow = true, SkipWhenEmpty = true, OnError = "Continue"
                });
        }
        else
        {
            Add("render", "template", template, new { TemplateId = templateIds[template] });
            Add("save", "destination", "Save XML", new { DestinationId = files.Id, Format = "Files", FileName = "{workflow}_{guid}.xml" });
        }
        var saved = await workflows.SaveAsync(null, workflow, userId);
        var output = email ? inbox : exports;
        var before = Directory.GetFiles(output);
        var run = await engine.RunAsync(saved.Id!.Value, null);
        if (check != null)
        {
            if (run.Status != WorkflowRunStatus.Failed || run.Nodes[^1].NodeId != "check" || run.ErrorMessage?.Contains(expected) != true)
                throw new InvalidOperationException($"{name} must fail on {expected}. {run.ErrorMessage}");
            Console.WriteLine($"{name} failed as intended. {run.ErrorMessage}");
            return;
        }
        if (run.Status != WorkflowRunStatus.Success || run.Nodes.Any(n => n.Status != WorkflowRunStatus.Success))
            throw new InvalidOperationException($"{name} failed. {run.ErrorMessage}");
        var results = Directory.GetFiles(output).Except(before).ToArray();
        if (email)
        {
            var orders = orderRows.ToDictionary(r => r.Subject, r => r.Number);
            if (results.Length != (noteUrl is null ? 1 : orders.Count))
                throw new InvalidDataException($"{name} produced {results.Length} emails. {(await services.GetRequiredService<WorkflowRunStore>().GetAsync(run.Id))!.Nodes.Single(n => n.NodeId == "mail").ErrorMessage}");
            foreach (var result in results)
            {
                using var message = await MimeKit.MimeMessage.LoadAsync(result);
                var token = expected;
                if (noteUrl is not null && !orders.Remove(message.Subject ?? "", out token))
                    throw new InvalidDataException($"Unexpected or duplicate order in {result}");
                if (string.IsNullOrWhiteSpace(message.Subject) || message.HtmlBody?.Contains(token) != true ||
                    message.HtmlBody.Contains("{{") || (digest && message.HtmlBody.Contains("Retire legacy exporter")))
                    throw new InvalidDataException($"Missing subject or {token} in {result}");
                var attached = message.Attachments.OfType<MimeKit.MimePart>().ToList();
                using var content = new MemoryStream();
                attached.FirstOrDefault()?.Content?.DecodeTo(content);
                if (attached.Count != (attachment is null ? 0 : 1) || (attachment != null && !content.ToArray().SequenceEqual(orderPdfBytes)))
                    throw new InvalidDataException($"Expected {attachment ?? "no attachment"} in {result}");
            }
        }
        else if (!XDocument.Load(results.Single()).ToString().Contains(expected))
            throw new InvalidDataException($"Missing {expected} in {results.Single()}");
        Console.WriteLine($"{name} saved {results.Length} files");
        if (syncColumn != null)
        {
            var again = await engine.RunAsync(saved.Id!.Value, null);
            if (again.Status != WorkflowRunStatus.Success || again.Nodes.Any(n => n.NodeId is "mail" or "note" && n.Status != WorkflowRunStatus.Skipped))
                throw new InvalidOperationException($"{name} sent the same order twice. {again.ErrorMessage}");
        }
    }

    // Runs the scheduler days ahead, so it goes before the other scheduled workflows
    var erpId = await new ErpDemo(services, erp, inbound, exports, userId).SeedAsync(files.Id, mail.Id, templateIds["UBL despatch advice"]);
    await WorkflowAsync("UBL 2.1 invoice", invoiceSql, "UBL invoice", "INV-2025-09-00123");
    await WorkflowAsync("UBL 2.1 despatch advice", despatchSql, "UBL despatch advice", "DeliveryDate is required", check: despatchCheck);
    await WorkflowAsync("General ledger XML", ledgerSql, "General ledger", "TXN001", schedule: ("First of the month at 6", "0 6 1 * *"));
    var paths = new System.Collections.Concurrent.ConcurrentQueue<string>();
    await using (await MockHost.StartAsync(paths.Enqueue))
    {
        await WorkflowAsync("WooCommerce order confirmation", orderSql, "Order confirmation", orderRows[0].Number, syncColumn: "order_number", attachment: orderPdf,
            noteUrl: MockHost.Url + "/wp-json/wc/v3/orders/{{ json.order_id }}/notes", schedule: ("Every hour", "0 * * * *"));
        if (!paths.SequenceEqual(orderIds.Select(id => $"/wp-json/wc/v3/orders/{id}/notes")))
            throw new InvalidOperationException($"Order notes went to {string.Join(", ", paths)}");
    }
    await OrderEmails.SeedAsync(services, connection, userId, mail.Id, templateIds["Order confirmation"], templateIds["Tracking update"], orderSql, inbox);
    await AccountEmails.SeedAsync(services, connection, erpId, userId, mail.Id, templateIds["Confirm account"], templateIds["Account documents"], templateIds["Lost account events"], Path.Combine(RootDirectory(), ".contrib"), exports);
    await WorkflowAsync(github["name"]!.GetValue<string>(), githubSql, "GitHub digest", "Missing order reference", schedule: ("Every Monday at 8", "0 8 * * 1"));
    await WorkflowAsync("Backup failure", alertSql, "Operations alert", "Backup Job Failed", "CRITICAL ERROR");
    await LatencyCheck.SeedAsync(services, connection, userId, mail.Id, templateIds["Operations alert"], inbox);
    await WifiCheck.SeedAsync(services, connection, userId);
    await ContainerUpdates.SeedAsync(services, userId);
    await ContactCleanup.SeedAsync(services, userId, Path.Combine(directory, "..", ".contrib", "Contacts.xlsx"));
    await WorkflowAsync("Import with skipped rows", alertSql, "Operations alert", "Import Job Finished", "JOB COMPLETE");
    return rounds == 0 || await Stress.RunAsync(services, connection, userId, orderSql, orderIds, rounds);
}
