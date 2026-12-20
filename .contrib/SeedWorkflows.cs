#:project ../Source/Reef/Reef.csproj
#:property TargetFramework=net11.0
#:property PublishAot=false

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
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

if (args is not ([] or ["--serve"]))
{
    Console.Error.WriteLine("Usage: dotnet run .contrib/SeedWorkflows.cs [-- --serve]");
    return 1;
}

var root = RootDirectory();
var folder = Directory.CreateDirectory(Path.Combine(root, "data", "demo")).FullName;
var database = Path.Combine(folder, "Reef.db");
var staging = Path.Combine(folder, $"seed-{Guid.NewGuid():N}.db");
var exports = Path.Combine(folder, "exports");
const int demoId = DevelopmentDemo.ApplicationId;
using var demoLock = new FileStream(Path.Combine(folder, ".seed.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

try
{
    if (File.Exists(database))
    {
        await using var old = new SqliteConnection(ConnectionString(database));
        await old.OpenAsync();
        if (await old.ExecuteScalarAsync<int>("PRAGMA application_id") != demoId)
            throw new InvalidOperationException($"Refusing to replace an unrelated database at {database}.");
    }

    if (File.Exists(database + "-wal") || File.Exists(database + "-shm"))
        throw new InvalidOperationException("Stop the demo server before rebuilding the database.");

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
        await SetupAsync(scope.ServiceProvider, connectionString, Path.Combine(root, "Templates"), exports);
    }
    await using (var db = new SqliteConnection(connectionString))
    {
        await db.OpenAsync();
        await db.ExecuteAsync($"PRAGMA application_id = {demoId}");
        await db.ExecuteAsync("PRAGMA journal_mode = DELETE");
    }
    File.Move(staging, database, overwrite: true);
    Console.WriteLine($"Verified seven workflows in {database}");
    Console.WriteLine($"XML exports and captured mail are in {exports}");
}
finally
{
    File.Delete(staging);
}

if (args is ["--serve"])
{
    Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Development");
    Environment.SetEnvironmentVariable("REEF_DEMO_DIRECTORY", folder);
    Environment.SetEnvironmentVariable("REEF_LISTEN_PORT", "8085");
    Environment.SetEnvironmentVariable("REEF_EXPORTS_PATH", exports);
    Environment.SetEnvironmentVariable("REEF_DATABASE_PATH", database);
    Environment.SetEnvironmentVariable("Serilog__WriteTo__0__Args__path", Path.Combine(folder, "log", "reef-.log"));
    await Reef.Program.Main(["--urls=http://127.0.0.1:8085", $"--ConnectionStrings:Reef={ConnectionString(database)}",
        $"--webroot={Path.Combine(root, "Source", "Reef", "wwwroot")}"]);
}
return 0;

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

static async Task SetupAsync(IServiceProvider services, string cs, string directory, string exports)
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
    const string order = "WooCommerce_-_Email_Order_Confirmation.ScribanTemplate";
    const string alerts = "Email_-_System_Error_Notification.ScribanTemplate";
    var github = JsonNode.Parse(Read("Workflow_-_GitHub_Open_Issues_Digest.Workflow.json"))!;
    var invoiceSql = Sql(invoice);
    var ledgerSql = Sql(ledger).ReplaceLineEndings(" ").Replace("AS period_name", "AS export_period")
        .Replace("12 AS total_accounts", "2 AS total_accounts");
    // Fixed dates, so Smart Sync sees the same order on every run
    var orderSql = Sql(order).Replace("FORMAT(GETDATE(), 'MMMM dd, yyyy')", "'September 14, 2025'").Replace("YEAR(GETDATE())", "2025")
        .Replace("'https://example.com/logo.png'", "NULL").Replace("'WOO-2025-00089' AS order_number,", "89 AS order_id, 'WOO-2025-00089' AS order_number,");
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

    var templates = new Dictionary<string, (string Format, string Body)>
    {
        ["UBL invoice"] = ("XML", Read(invoice + ".xml")),
        ["General ledger"] = ("XML", Read(ledger + ".xml")),
        ["Order confirmation"] = ("HTML", Read(order + ".html")),
        ["GitHub digest"] = ("HTML", Read("Email_-_GitHub_Open_Issues_Digest.ScribanTemplate.html")),
        ["Operations alert"] = ("HTML", alertHtml)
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

    async Task WorkflowAsync(string name, string sql, string template, string expected, string? severity = null, string? syncColumn = null, string? noteUrl = null)
    {
        var workflow = new WorkflowDocument { Name = name };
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

        var email = templates[template].Format == "HTML";
        if (email)
        {
            Add("mail", "email", "Capture email", new
            {
                DestinationId = mail.Id, TemplateId = templateIds[template], RecipientsFrom = "Fixed", Recipients = "inbox@example.com",
                Subject = digest ? "Weekly GitHub digest" : "", SubjectColumn = digest ? "" : "subject", GroupByColumn = digest ? "state" : ""
            });
            // Continues on error, a failed note must not send the mail again
            if (noteUrl != null)
                Add("note", "fetch", "Add order note", new
                {
                    From = "Http", Method = "POST", Settings = new { url = noteUrl }, Body = """{"note":"Order confirmation sent by Reef","customer_note":false}""",
                    RunPerRow = true, SkipWhenEmpty = true, ContinueOnError = true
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
        if (run.Status != WorkflowRunStatus.Success || run.Nodes.Any(n => n.Status != WorkflowRunStatus.Success))
            throw new InvalidOperationException($"{name} failed. {run.ErrorMessage}");
        var result = Directory.GetFiles(output).Except(before).Single();
        if (email)
        {
            using var message = await MimeKit.MimeMessage.LoadAsync(result);
            if (string.IsNullOrWhiteSpace(message.Subject) || message.HtmlBody?.Contains(expected) != true ||
                message.HtmlBody.Contains("{{") || (digest && message.HtmlBody.Contains("Retire legacy exporter")))
                throw new InvalidDataException($"Missing subject or {expected} in {result}");
        }
        else if (!XDocument.Load(result).ToString().Contains(expected))
            throw new InvalidDataException($"Missing {expected} in {result}");
        Console.WriteLine($"{name} saved {Path.GetFileName(result)}");
        if (run.Nodes.SingleOrDefault(n => n.NodeId == "note") is { } note)
            Console.WriteLine(note.ErrorMessage is { } problem ? $"Order note was not delivered. {problem}" : $"Order note posted to {new Uri(noteUrl!).Host}");
        if (syncColumn != null)
        {
            var again = await engine.RunAsync(saved.Id!.Value, null);
            if (again.Status != WorkflowRunStatus.Success || again.Nodes.Single(n => n.NodeId == "mail").Status != WorkflowRunStatus.Skipped)
                throw new InvalidOperationException($"{name} sent the same order twice. {again.ErrorMessage}");
        }
    }

    await WorkflowAsync("UBL 2.1 invoice", invoiceSql, "UBL invoice", "INV-2025-09-00123");
    await WorkflowAsync("General ledger XML", ledgerSql, "General ledger", "TXN001");
    await WorkflowAsync("WooCommerce order confirmation", orderSql, "Order confirmation", "WOO-2025-00089", syncColumn: "order_number",
        noteUrl: "https://httpbin.org/anything/wp-json/wc/v3/orders/{{ json.order_id }}/notes");
    await WorkflowAsync(github["name"]!.GetValue<string>(), githubSql, "GitHub digest", "Missing order reference");
    await WorkflowAsync("Backup failure", alertSql, "Operations alert", "Backup Job Failed", "CRITICAL ERROR");
    await WorkflowAsync("Payment latency", alertSql, "Operations alert", "Latency Threshold Breached", "PERFORMANCE WARNING");
    await WorkflowAsync("Import with skipped rows", alertSql, "Operations alert", "Import Job Finished", "JOB COMPLETE");
}
