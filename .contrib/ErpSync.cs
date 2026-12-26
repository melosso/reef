using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Models;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Core.Workflows.Triggers;
using Reef.Helpers;
using System.Collections.Concurrent;
using System.Text;

// Web orders and stock receipts for the demo ERP, a CRM sync after despatch and a nightly check
public sealed class ErpSync(IServiceProvider services, string erpConnection, string exports, int userId, int erp, int mail)
{
    private const int AlertAfter = 3;
    private readonly WorkflowService _workflows = services.GetRequiredService<WorkflowService>();
    private readonly WorkflowEngine _engine = services.GetRequiredService<WorkflowEngine>();
    private readonly string _inbox = Path.Combine(exports, "mail");
    private int _template;

    public async Task SeedAsync()
    {
        _template = (await services.GetRequiredService<QueryTemplateService>().CreateAsync(new QueryTemplate
        {
            Name = "Orders to check", Type = QueryTemplateType.ScribanTemplate, OutputFormat = "HTML", Tags = "demo", Template = """
                <!doctype html>
                <html lang="en"><meta charset="utf-8"><title>Orders to check</title>
                <body style="font:16px/1.5 system-ui;color:#172132;max-width:620px;margin:48px auto">
                  <h1>Orders to check</h1>
                  <table cellpadding="6">
                    <tr><th align="left">Order</th><th align="left">Problem</th></tr>
                    {{ for row in rows }}<tr><td>{{ row.order_id | html.escape }}</td><td>{{ row.error | html.escape }}</td></tr>
                    {{ end }}
                  </table>
                </body></html>
                """
        })).Id;
        await IntakeAsync();
        await ReceiptsAsync();
        await CrmAsync();
        await NightlyAsync();
    }

    private async Task IntakeAsync()
    {
        const string save = """
            INSERT INTO orders (order_id, customer_id, delivery_date, status, line_count)
            VALUES ({{ json.order_id }}, {{ json.customer_id }}, {{ json.deliver_on }}, 'Held', {{ json.lines | array.size }})
            ON CONFLICT (order_id) DO NOTHING
            """;
        const string line = """
            INSERT INTO order_lines (order_id, line_no, item_id, quantity)
            SELECT {{ json.order_id }}, {{ json.line.no }}, {{ json.line.item }}, {{ json.line.qty }}
            WHERE EXISTS (SELECT 1 FROM orders WHERE order_id = {{ json.order_id }} AND status = 'Held')
            ON CONFLICT (order_id, line_no) DO NOTHING
            """;
        const string release = """
            UPDATE orders SET status = 'Ready' WHERE order_id = {{ json.order_id }} AND status = 'Held'
              AND line_count = (SELECT COUNT(*) FROM order_lines WHERE order_id = {{ json.order_id }})
            """;
        var workflow = new WorkflowDocument { Name = "ERP web order intake", Active = true };
        ErpDemo.Step(workflow, "order", "webhook", "Order received", 0, 200, new { KeepRequest = true, RequiredFields = "order_id, customer_id, deliver_on, lines", RedactFields = "email" });
        ErpDemo.Step(workflow, "save", "command", "Save order on hold", 300, 200, Sql(save, "ErrorOutput"), "order");
        ErpDemo.Step(workflow, "split", "splitout", "One row per line", 600, 200, new { Field = "lines", Include = "Selected", IncludeFields = "order_id", DestinationField = "line" }, "save");
        ErpDemo.Step(workflow, "lines", "command", "Save order lines", 900, 200, Sql(line, "ErrorOutput"), "split");
        ErpDemo.Step(workflow, "release", "command", "Release complete orders", 1200, 120, Sql(release), "lines");
        ErpDemo.Step(workflow, "alert", "email", "Report the problem", 1200, 360, Alert("A web order needs a check"), "lines", "error");
        workflow.Edges.Add(new WorkflowEdge { From = "save", FromPort = "error", To = "alert" });
        workflow.Notes.Add(new WorkflowNote { Id = "hold", X = 300, Y = 20, Text = "Incomplete orders stay on hold\nThe despatch workflow skips them until every line is saved." });

        var id = await SaveAsync(workflow);
        var token = WebhookService.GenerateWebhookToken();
        await _workflows.SetWebhookTokenHashAsync(id, "order", WebhookService.ComputeTokenHash(token), default);
        var day = DateTime.UtcNow.AddDays(6).ToString("yyyy-MM-dd");
        string Order(string order, string customer, int quantity) =>
            $$"""{"order_id":"{{order}}","customer_id":"{{customer}}","email":"buyer@example.com","deliver_on":"{{day}}","lines":[{"no":1,"item":"SRV-BLD-09","qty":1},{"no":2,"item":"RCK-MNT-01","qty":{{quantity}}}]}""";

        var before = Mails();
        await DeliverAsync(id, "order", Order("SO-2001", "C-100", 2), 2);
        await DeliverAsync(id, "order", Order("SO-2002", "C-200", 0), 1);
        await DeliverAsync(id, "order", Order("SO-2003", "C-999", 1), 1);
        ErpDemo.Expect(await CountAsync("orders WHERE (order_id = 'SO-2001' AND status = 'Ready') OR (order_id = 'SO-2002' AND status = 'Held')") == 2
            && await CountAsync("orders WHERE order_id = 'SO-2003'") == 0 && await CountAsync("order_lines WHERE order_id LIKE 'SO-200%'") == 3, workflow.Name, "Wrong orders in the ERP");
        ErpDemo.Expect(Mails().Except(before).Count() == 2, workflow.Name, "Expected an email for each wrong order");
        Console.WriteLine($"{workflow.Name} released SO-2001 once after two deliveries, kept SO-2002 on hold and refused SO-2003");
        Console.WriteLine($"{workflow.Name} webhook: curl -H 'Content-Type: application/json' -d '{Order("SO-2004", "C-300", 1)}' http://127.0.0.1:8085/webhooks/workflows/{token}");
    }

    private async Task ReceiptsAsync()
    {
        var broker = await services.GetRequiredService<ConnectionService>().CreateAsync(new Connection
        {
            Name = "Demo RabbitMQ", Type = "RabbitMQ", ConnectionString = "amqp://guest:guest@127.0.0.1:5672/", Hash = "", Tags = "demo"
        }, userId);
        // Off by default, the demo has no broker
        var workflow = new WorkflowDocument { Name = "ERP stock receipts" };
        ErpDemo.Step(workflow, "receipt", "queue", "Goods received", 0, 200, new
        {
            ConnectionId = broker, Queue = "stock-receipts", Tries = 5, RetrySeconds = 60, FailedQueue = "stock-receipts-failed", RequiredFields = "receipt_id, item_id, quantity"
        });
        ErpDemo.Step(workflow, "book", "command", "Book the stock once", 300, 200, Sql("""
            INSERT INTO stock_receipts (receipt_id, item_id, quantity) VALUES ({{ json.receipt_id }}, {{ json.item_id }}, {{ json.quantity }})
            ON CONFLICT (receipt_id) DO NOTHING
            """), "receipt");
        workflow.Notes.Add(new WorkflowNote { Id = "start", X = 0, Y = 20, Text = "Try it with RabbitMQ\nCreate the queues stock-receipts and stock-receipts-failed, then switch this on." });

        var id = await SaveAsync(workflow);
        var stock = await CountAsync("stock WHERE item_id = 'UPS-3KVA' AND on_hand = 2");
        for (var i = 0; i < 2; i++)
            await DeliverAsync(id, "receipt", """{"receipt_id":"GR-9001","item_id":"UPS-3KVA","quantity":10}""", 1);
        var unknown = await RunAsync(id, "receipt", """{"receipt_id":"GR-9002","item_id":"UNKNOWN","quantity":1}""");
        ErpDemo.Expect(unknown.Status == WorkflowRunStatus.Failed, workflow.Name, "An unknown item must fail the message");
        ErpDemo.Expect(stock == 1 && await CountAsync("stock WHERE item_id = 'UPS-3KVA' AND on_hand = 12") == 1, workflow.Name, "The receipt was not booked exactly once");
        Console.WriteLine($"{workflow.Name} booked GR-9001 once after two deliveries and failed an unknown item");
    }

    private async Task CrmAsync()
    {
        const string query = """
            SELECT o.order_id, o.customer_id, o.despatched_at, SUM(l.quantity * i.price) AS total
            FROM orders o JOIN order_lines l ON l.order_id = o.order_id JOIN items i ON i.item_id = l.item_id
            WHERE o.status = 'Despatched'
            GROUP BY o.order_id
            """;
        var workflow = new WorkflowDocument { Name = "ERP despatch to CRM", Active = true };
        ErpDemo.Step(workflow, "start", "schedule", "Every 5 minutes", 0, 200, new { Repeat = "Cron", Cron = "*/5 * * * *" });
        ErpDemo.Step(workflow, "orders", "query", "Despatched orders", 300, 200, new { ConnectionId = erp, Query = query }, "start");
        ErpDemo.Step(workflow, "sync", "deltasync", "Only new or changed orders", 600, 200, new { IdColumn = "order_id" }, "orders");
        // The error output keeps failed orders out of Smart Sync, so the next run sends them again
        ErpDemo.Step(workflow, "send", "fetch", "Update the CRM", 900, 200, new
        {
            From = "Http", Method = "PUT", RunPerRow = true, SkipWhenEmpty = true, OnError = "ErrorOutput",
            Settings = new { url = MockHost.Url + "/crm/orders/{{ json.order_id }}", headerList = new[] { new { name = "Idempotency-Key", value = "{{ json.order_id }}-{{ json.despatched_at }}" } } },
            Body = """{"customer":{{ json.customer_id | object.to_json }},"total":{{ json.total }},"status":"despatched"}"""
        }, "sync");
        // Stops the run on an error, the CRM ignores the repeated call
        ErpDemo.Step(workflow, "proof", "command", "Save the send date", 1200, 80, Sql("""
            INSERT INTO crm_sync (order_id, sent_at) VALUES ({{ json.id }}, datetime('now'))
            ON CONFLICT (order_id) DO UPDATE SET sent_at = excluded.sent_at, tries = 0, error = NULL
            """), "send");
        ErpDemo.Step(workflow, "failed", "command", "Count the failed run", 1200, 320, Sql("""
            INSERT INTO crm_sync (order_id, tries, error) VALUES ({{ json.order_id }}, 1, {{ json.error }})
            ON CONFLICT (order_id) DO UPDATE SET tries = tries + 1, error = excluded.error
            """), "send", "error");
        ErpDemo.Step(workflow, "stuck", "query", "Failed three runs in a row", 1500, 320, new
        {
            ConnectionId = erp, SkipWhenEmpty = true, Query = $"SELECT order_id, error FROM crm_sync WHERE tries = {AlertAfter}"
        }, "failed");
        ErpDemo.Step(workflow, "alert", "email", "Report stuck orders", 1800, 320, Alert("The CRM refuses orders"), "stuck");
        workflow.Notes.Add(new WorkflowNote { Id = "alert", X = 1500, Y = 480, Text = "One email per problem\nEvery run tries again. The third failed run sends the email." });

        var id = await SaveAsync(workflow);
        var received = new ConcurrentQueue<string>();
        var outage = true;
        var before = Mails();
        await using var crm = await MockHost.StartAsync(received.Enqueue, call => outage && call > 1);
        for (var i = 0; i <= AlertAfter; i++)
            await SucceedAsync(id, workflow.Name);
        var early = received.Count;
        outage = false;
        await SucceedAsync(id, workflow.Name);
        await SucceedAsync(id, workflow.Name);
        var orders = await CountAsync("orders WHERE status = 'Despatched'");
        ErpDemo.Expect(early == 1 && received.Count == orders && received.Distinct().Count() == orders, workflow.Name, $"The CRM received {string.Join(", ", received)}");
        ErpDemo.Expect(Mails().Except(before).Count() == 1 && await CountAsync("crm_sync WHERE sent_at IS NOT NULL AND tries = 0") == orders, workflow.Name, "Expected one email and a send date for every order");
        Console.WriteLine($"{workflow.Name} sent {early} order before an outage, one email during it and the other {orders - early} after it");
    }

    private async Task NightlyAsync()
    {
        const string query = """
            SELECT order_id, 'Order is on hold, a line is missing' AS error FROM orders WHERE status = 'Held'
            UNION ALL
            SELECT o.order_id, 'The CRM does not have this order' FROM orders o LEFT JOIN crm_sync c ON c.order_id = o.order_id
            WHERE o.status = 'Despatched' AND c.sent_at IS NULL AND o.despatched_at < datetime('now', '-1 hour')
            """;
        var workflow = new WorkflowDocument { Name = "ERP nightly check", Active = true };
        ErpDemo.Step(workflow, "night", "schedule", "Every day at 5", 0, 200, new { Repeat = "Cron", Cron = "0 5 * * *" });
        ErpDemo.Step(workflow, "open", "query", "Orders that got stuck", 300, 200, new { ConnectionId = erp, Query = query }, "night");
        ErpDemo.Step(workflow, "report", "email", "Send the list", 600, 200, Alert("Orders that got stuck"), "open");

        var id = await SaveAsync(workflow);
        var before = Mails();
        await SucceedAsync(id, workflow.Name);
        using var message = await MimeKit.MimeMessage.LoadAsync(Mails().Except(before).Single());
        ErpDemo.Expect(message.HtmlBody?.Contains("SO-2002") == true && !message.HtmlBody.Contains("SO-1001"), workflow.Name, "Expected SO-2002 in the email");
        Console.WriteLine($"{workflow.Name} reported SO-2002");
    }

    private object Sql(string command, string onError = "Fail") => new { Runs = "Query", ConnectionId = erp, Command = command, RunPerRow = true, SkipWhenEmpty = true, OnError = onError };

    private object Alert(string subject) => new
    {
        DestinationId = mail, TemplateId = _template, RecipientsFrom = "Fixed", Recipients = "inbox@example.com", Subject = subject, SkipWhenEmpty = true, OnError = "Continue"
    };

    private async Task<int> SaveAsync(WorkflowDocument workflow) => (await _workflows.SaveAsync(null, workflow, userId)).Id!.Value;

    private async Task SucceedAsync(int id, string name)
    {
        var run = await _engine.RunAsync(id, null);
        ErpDemo.Expect(run.Status == WorkflowRunStatus.Success, name, run.ErrorMessage);
    }

    // Saves the request first, so the demo can show it and run it again
    private async Task<WorkflowExecution> RunAsync(int id, string node, string body)
    {
        var request = new TriggerRequest("application/json", [], [], Encoding.UTF8.GetBytes(body));
        var (delivery, _) = await services.GetRequiredService<TriggerDeliveryStore>().AddAsync(
            new TriggerDelivery { WorkflowId = id, NodeId = node, Status = TriggerDeliveryStatus.Running, Attempts = 1 }, request, default);
        return await services.GetRequiredService<TriggerDeliveryRunner>().RunAsync(delivery, default);
    }

    private async Task DeliverAsync(int id, string node, string body, int times)
    {
        for (var i = 0; i < times; i++)
        {
            var run = await RunAsync(id, node, body);
            ErpDemo.Expect(run.Status == WorkflowRunStatus.Success, body, run.ErrorMessage);
        }
    }

    private string[] Mails() => Directory.GetFiles(_inbox);

    private async Task<int> CountAsync(string rows)
    {
        await using var db = new SqliteConnection(erpConnection);
        return await db.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {rows}");
    }
}
