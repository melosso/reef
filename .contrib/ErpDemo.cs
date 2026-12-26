using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Models;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Core.Workflows.Triggers;
using System.Text.Json;
using System.Xml.Linq;

// A small ERP with an order import, a scheduled despatch, a purchase approval and an invoice import
public sealed class ErpDemo(IServiceProvider services, string erpConnection, string inbound, string exports, int userId)
{
    private readonly WorkflowService _workflows = services.GetRequiredService<WorkflowService>();
    private readonly WorkflowRunStore _runs = services.GetRequiredService<WorkflowRunStore>();
    private int _erp;

    public static async Task CreateDatabaseAsync(string connectionString, int applicationId)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.ExecuteAsync($"""
            PRAGMA application_id = {applicationId};
            CREATE TABLE customers (
              customer_id TEXT PRIMARY KEY, name TEXT NOT NULL, endpoint_id TEXT NOT NULL, street TEXT NOT NULL,
              city TEXT NOT NULL, postal TEXT NOT NULL, country_code TEXT NOT NULL
            );
            CREATE TABLE items (
              item_id TEXT PRIMARY KEY, name TEXT NOT NULL, unit_code TEXT NOT NULL, weight_kg REAL NOT NULL, price REAL NOT NULL
            );
            CREATE TABLE stock (
              item_id TEXT PRIMARY KEY REFERENCES items, on_hand INTEGER NOT NULL CHECK (on_hand >= 0)
            );
            CREATE TABLE orders (
              order_id TEXT PRIMARY KEY, customer_id TEXT NOT NULL REFERENCES customers,
              delivery_date TEXT NOT NULL, status TEXT NOT NULL DEFAULT 'Ready', despatched_at TEXT, line_count INTEGER
            );
            CREATE TABLE order_lines (
              order_id TEXT NOT NULL REFERENCES orders, line_no INTEGER NOT NULL, item_id TEXT NOT NULL REFERENCES items,
              quantity INTEGER NOT NULL CONSTRAINT "quantity must be above zero" CHECK (quantity > 0),
              PRIMARY KEY (order_id, line_no)
            );
            CREATE TABLE purchase_orders (
              purchase_order_id TEXT PRIMARY KEY, supplier TEXT NOT NULL, supplier_email TEXT NOT NULL, item_id TEXT NOT NULL REFERENCES items,
              quantity INTEGER NOT NULL CHECK (quantity > 0), total REAL NOT NULL, status TEXT NOT NULL DEFAULT 'Draft'
            );
            CREATE TABLE invoices (
              order_id INTEGER PRIMARY KEY, customer_id INTEGER NOT NULL, quantity INTEGER NOT NULL,
              total REAL NOT NULL, amount_due REAL NOT NULL
            );
            CREATE TABLE account_events (
              event_id TEXT PRIMARY KEY, topic TEXT NOT NULL, short_id TEXT NOT NULL
            );
            CREATE TABLE stock_receipts (
              receipt_id TEXT PRIMARY KEY, item_id TEXT NOT NULL REFERENCES items, quantity INTEGER NOT NULL CHECK (quantity > 0)
            );
            CREATE TRIGGER book_receipt AFTER INSERT ON stock_receipts BEGIN
              UPDATE stock SET on_hand = on_hand + NEW.quantity WHERE item_id = NEW.item_id;
            END;
            CREATE TABLE crm_sync (
              order_id TEXT PRIMARY KEY, sent_at TEXT, tries INTEGER NOT NULL DEFAULT 0, error TEXT
            );
            INSERT INTO customers VALUES
              ('C-100', 'Global Innovations B.V.', 'NL987654321', 'Port Road 1', 'Rotterdam', '3011 AA', 'NL'),
              ('C-200', 'Müller & Söhne GmbH', 'DE123456789', 'Hafenstraße 12', 'Hamburg', '20457', 'DE'),
              ('C-300', 'Atelier Lumière SARL', 'FR40303265045', '8 Rue du Port', 'Nantes', '44000', 'FR');
            INSERT INTO items VALUES
              ('SRV-BLD-09', 'High-Performance Server Blade', 'C62', 12.5, 1680),
              ('RCK-MNT-01', 'Rack Mount Kit', 'EA', 3.2, 125),
              ('UPS-3KVA', 'UPS 3 kVA', 'C62', 38, 1150);
            INSERT INTO stock VALUES ('SRV-BLD-09', 40), ('RCK-MNT-01', 60), ('UPS-3KVA', 2);
            INSERT INTO orders (order_id, customer_id, delivery_date) VALUES
              ('SO-1001', 'C-100', date('now', '+3 days')),
              ('SO-1002', 'C-200', date('now', '+4 days')),
              ('SO-1003', 'C-300', date('now', '+5 days'));
            INSERT INTO order_lines VALUES
              ('SO-1001', 1, 'SRV-BLD-09', 2), ('SO-1001', 2, 'RCK-MNT-01', 2),
              ('SO-1002', 1, 'RCK-MNT-01', 10),
              ('SO-1003', 1, 'UPS-3KVA', 5);
            INSERT INTO purchase_orders (purchase_order_id, supplier, supplier_email, item_id, quantity, total) VALUES
              ('PO-501', 'RackParts Europe', 'orders@rackparts.example.com', 'RCK-MNT-01', 10, 1250),
              ('PO-502', 'PowerSafe Systems', 'sales@powersafe.example.com', 'UPS-3KVA', 8, 9200);
            """);
    }

    public async Task<int> SeedAsync(int files, int mail, int despatchTemplate)
    {
        _erp = await services.GetRequiredService<ConnectionService>().CreateAsync(new Connection
        {
            Name = "Demo ERP", Type = "Sqlite", ConnectionString = erpConnection, Hash = "", Tags = "demo"
        }, userId);
        await ImportAsync();
        await DespatchAsync(files, despatchTemplate);
        await PurchaseAsync(mail);
        await InvoiceAsync();
        await new ErpSync(services, erpConnection, exports, userId, _erp, mail).SeedAsync();
        return _erp;
    }

    private async Task ImportAsync()
    {
        var file = Path.Combine(inbound, "orders.csv");
        string Day(int days) => DateTime.UtcNow.AddDays(days).ToString("yyyy-MM-dd");
        await File.WriteAllTextAsync(file, $"""
            order,customer,line,item,qty,deliver_on
            SO-1004,C-100,1,SRV-BLD-09,4,{Day(7)}
            SO-1004,C-100,2,RCK-MNT-01,0,{Day(7)}
            SO-1005,C-200,1,SRV-BLD-09,1,{Day(8)}
            """);

        object Column(string source, string target, string type = "string") => new { sourceColumn = source, targetColumn = target, dataType = type };
        var workflow = new WorkflowDocument { Name = "ERP order import", Active = true };
        Step(workflow, "received", "webhook", "Order file received", 0, 160, new { });
        Step(workflow, "start", "manual", "Import by hand", 0, 320, new { });
        workflow.Edges.Add(new WorkflowEdge { From = "start", FromPort = "main", To = "read" });
        Step(workflow, "read", "fetch", "Read order file", 300, 160, new { From = "Local", Path = file }, "received");
        Step(workflow, "parse", "parse", "Read CSV rows", 600, 160, new { Format = "CSV" }, "read");
        Step(workflow, "header", "mapping", "Map orders", 900, 40, new
        {
            Columns = new[] { Column("order", "order_id"), Column("customer", "customer_id"), Column("deliver_on", "delivery_date") }
        }, "parse");
        Step(workflow, "orders", "write", "Save orders", 1200, 40, new { To = "Database", ConnectionId = _erp, Table = "orders", Load = "Upsert", KeyColumns = "order_id" }, "header");
        Step(workflow, "detail", "mapping", "Map order lines", 900, 280, new
        {
            Columns = new[] { Column("order", "order_id"), Column("line", "line_no", "int"), Column("item", "item_id"), Column("qty", "quantity", "int") }
        }, "parse");
        Step(workflow, "lines", "write", "Save order lines", 1200, 280, new { To = "Database", ConnectionId = _erp, Table = "order_lines", Load = "Upsert", KeyColumns = "order_id,line_no" }, "detail");

        var id = (await _workflows.SaveAsync(null, workflow, userId)).Id!.Value;
        var token = WebhookService.GenerateWebhookToken();
        await _workflows.SetWebhookTokenHashAsync(id, "received", WebhookService.ComputeTokenHash(token), default);
        await services.GetRequiredService<WorkflowEngine>().RunAsync(id, "received");

        var run = await LastRunAsync(id);
        var warning = run.Nodes.SingleOrDefault(n => n.NodeId == "lines")?.ErrorMessage;
        Expect(run.Status == WorkflowRunStatus.Success && warning?.Contains("1 rows were not written") == true && warning.Contains("quantity must be above zero"), workflow.Name, warning ?? run.ErrorMessage);
        Expect(await CountAsync("orders WHERE order_id IN ('SO-1004', 'SO-1005')") == 2 && await CountAsync("order_lines WHERE order_id IN ('SO-1004', 'SO-1005')") == 2, workflow.Name, "Wrong rows in the ERP");
        Console.WriteLine($"{workflow.Name} saved 2 orders. {warning}");
        Console.WriteLine($"{workflow.Name} webhook: curl -X POST http://127.0.0.1:8085/webhooks/workflows/{token}");
    }

    private async Task DespatchAsync(int files, int template)
    {
        // One order per customer in each run, orders without enough stock stay open
        const string query = """
            WITH due AS (
              SELECT o.customer_id, MIN(o.order_id) AS order_id
              FROM orders o
              WHERE o.status = 'Ready'
                AND EXISTS (SELECT 1 FROM order_lines l WHERE l.order_id = o.order_id)
                AND NOT EXISTS (SELECT 1 FROM order_lines l JOIN stock s ON s.item_id = l.item_id WHERE l.order_id = o.order_id AND s.on_hand < l.quantity)
              GROUP BY o.customer_id
            )
            SELECT c.customer_id, o.order_id, 'DES-' || o.order_id AS despatch_id, o.order_id AS order_reference_id,
              date('now') AS issue_date, time('now') AS issue_time, '2.1' AS ubl_version,
              'urn:fdc:peppol.eu:poacc:trns:despatch_advice:3' AS customization_id, 'Deliver on ' || o.delivery_date AS note,
              json_object('endpoint_id', 'DE123456789', 'name', 'ACME Consulting GmbH', 'street', 'Hauptstraße 42', 'city', 'Berlin', 'postal', '10115', 'country_code', 'DE') AS supplier_party_json,
              json_object('endpoint_id', c.endpoint_id, 'name', c.name, 'street', c.street, 'city', c.city, 'postal', c.postal, 'country_code', c.country_code) AS delivery_party_json,
              json_object('gross_weight_measure', printf('%.1f', SUM(l.quantity * i.weight_kg)), 'weight_unit', 'KGM', 'carrier_name', 'FastLogistics EU', 'tracking_id', 'TRK-' || o.order_id) AS shipment_json,
              json_group_array(json_object('id', l.line_no, 'item_name', i.name, 'delivered_qty', l.quantity, 'unit_code', i.unit_code, 'order_line_id', l.line_no, 'sellers_item_id', i.item_id)) AS despatch_lines_json
            FROM due d
            JOIN orders o ON o.order_id = d.order_id
            JOIN customers c ON c.customer_id = o.customer_id
            JOIN order_lines l ON l.order_id = o.order_id
            JOIN items i ON i.item_id = l.item_id
            GROUP BY o.order_id
            """;
        const string book = """
            UPDATE stock SET on_hand = on_hand - (SELECT SUM(quantity) FROM order_lines WHERE order_id = {{ json.order_id }} AND item_id = stock.item_id)
            WHERE item_id IN (SELECT l.item_id FROM order_lines l JOIN orders o ON o.order_id = l.order_id WHERE o.order_id = {{ json.order_id }} AND o.status = 'Ready');
            UPDATE orders SET status = 'Despatched', despatched_at = datetime('now') WHERE order_id = {{ json.order_id }} AND status = 'Ready';
            """;
        var workflow = new WorkflowDocument { Name = "ERP order to despatch", Active = true };
        Step(workflow, "morning", "schedule", "Every workday at 6", 0, 160, new { Repeat = "Cron", Cron = "0 6 * * 1-5" });
        Step(workflow, "due", "query", "Orders in stock", 300, 160, new { ConnectionId = _erp, Query = query }, "morning");
        Step(workflow, "customer", "split", "One file per customer", 600, 160, new { Column = "customer_id", FileName = "despatch_{splitkey}_{guid}.{format}" }, "due");
        Step(workflow, "advice", "template", "UBL despatch advice", 900, 160, new { TemplateId = template }, "customer");
        Step(workflow, "save", "destination", "Save XML", 1200, 160, new { DestinationId = files, Format = "Files", RemoveOnFailure = true }, "advice");
        Step(workflow, "book", "command", "Book stock and close order", 1500, 160, new { Runs = "Query", ConnectionId = _erp, Command = book, RunPerRow = true, SkipWhenEmpty = true }, "save");

        var id = (await _workflows.SaveAsync(null, workflow, userId)).Id!.Value;
        var before = Directory.GetFiles(exports);
        // Four days ahead always passes a workday
        await services.GetRequiredService<WorkflowScheduler>().RunDueAsync(DateTime.UtcNow.AddDays(4), default);
        var run = await LastRunAsync(id);
        Expect(run.Status == WorkflowRunStatus.Success, workflow.Name, run.ErrorMessage);
        var advices = Directory.GetFiles(exports).Except(before).ToList();
        Expect(advices.Count == 2 && string.Concat(advices.Select(f => XDocument.Load(f).ToString())) is var xml && xml.Contains("DES-SO-1001") && xml.Contains("DES-SO-1002"), workflow.Name, $"{advices.Count} files were written");
        Expect(await CountAsync("orders WHERE status = 'Despatched' AND order_id IN ('SO-1001', 'SO-1002')") == 2
            && await CountAsync("orders WHERE status = 'Ready'") == 3
            && await CountAsync("stock WHERE (item_id = 'SRV-BLD-09' AND on_hand = 38) OR (item_id = 'RCK-MNT-01' AND on_hand = 48)") == 2, workflow.Name, "Orders or stock were not updated");
        Console.WriteLine($"{workflow.Name} saved 2 despatch advices and updated the orders and stock");
    }

    private async Task PurchaseAsync(int mail)
    {
        var template = await services.GetRequiredService<QueryTemplateService>().CreateAsync(new QueryTemplate
        {
            Name = "Purchase order", Type = QueryTemplateType.ScribanTemplate, OutputFormat = "HTML", Tags = "demo", Template = """
                <!doctype html>
                <html lang="en"><meta charset="utf-8"><title>{{ subject | html.escape }}</title>
                <body style="font:16px/1.5 system-ui;color:#172132;max-width:620px;margin:48px auto">
                  <h1>{{ purchase_order_id | html.escape }}</h1>
                  <p>Dear {{ supplier | html.escape }}, please deliver the items below.</p>
                  <table>
                    <tr><th align="left">Item</th><td>{{ item | html.escape }}</td></tr>
                    <tr><th align="left">Quantity</th><td>{{ quantity }}</td></tr>
                    <tr><th align="left">Total</th><td>EUR {{ total }}</td></tr>
                  </table>
                </body></html>
                """
        });
        const string query = """
            SELECT p.purchase_order_id, p.supplier, p.supplier_email, i.name AS item, p.quantity, p.total,
              CASE WHEN p.total >= 5000 THEN 'manager' ELSE 'auto' END AS approval, 'Purchase order ' || p.purchase_order_id AS subject
            FROM purchase_orders p JOIN items i ON i.item_id = p.item_id
            WHERE p.status = 'Draft'
            """;
        object Status(string status) => new
        {
            Runs = "Query", ConnectionId = _erp, RunPerRow = true, SkipWhenEmpty = true, Command = $"UPDATE purchase_orders SET status = '{status}' WHERE purchase_order_id = {{{{ json.purchase_order_id }}}}"
        };
        var workflow = new WorkflowDocument { Name = "ERP purchase approval" };
        Step(workflow, "start", "manual", "Check purchases", 0, 200, new { });
        Step(workflow, "drafts", "query", "Draft purchase orders", 300, 200, new { ConnectionId = _erp, Query = query }, "start");
        Step(workflow, "amount", "switch", "Amount", 600, 200, new { Column = "approval", Cases = new[] { new { Value = "auto" }, new { Value = "manager" } } }, "drafts");
        // Small orders come first, the run pauses on the approval
        Step(workflow, "approve", "command", "Set to approved", 1500, 60, Status("Approved"), "amount", "auto");
        Step(workflow, "submit", "command", "Set to submitted", 900, 320, Status("Submitted"), "amount", "manager");
        Step(workflow, "approval", "approval", "Manager approval", 1200, 320, new
        {
            Title = "Approve purchase orders of EUR 5,000 or more", Message = "Check the supplier, quantity and total. Approved orders are emailed to the supplier.", ApproverRoles = new[] { "Admin" }
        }, "submit");
        workflow.Edges.Add(new WorkflowEdge { From = "approval", FromPort = "approved", To = "approve" });
        Step(workflow, "reject", "command", "Set to rejected", 1500, 400, Status("Rejected"), "approval", "rejected");
        Step(workflow, "send", "email", "Email the supplier", 1800, 60, new
        {
            DestinationId = mail, TemplateId = template.Id, RecipientsFrom = "Column", RecipientsColumn = "supplier_email", SubjectColumn = "subject"
        }, "approve");

        var id = (await _workflows.SaveAsync(null, workflow, userId)).Id!.Value;
        var inbox = Path.Combine(exports, "mail");
        var before = Directory.GetFiles(inbox);
        await services.GetRequiredService<WorkflowEngine>().RunAsync(id, null);
        var run = await LastRunAsync(id);
        Expect(run.Status == WorkflowRunStatus.Waiting && await services.GetRequiredService<WorkflowHoldStore>().CountAsync(default) == 1, workflow.Name, run.ErrorMessage ?? $"Run is {run.Status}");
        using var message = await MimeKit.MimeMessage.LoadAsync(Directory.GetFiles(inbox).Except(before).Single());
        Expect(message.Subject == "Purchase order PO-501" && message.HtmlBody?.Contains("Rack Mount Kit") == true, workflow.Name, $"Wrong mail {message.Subject}");
        Expect(await CountAsync("purchase_orders WHERE (purchase_order_id = 'PO-501' AND status = 'Approved') OR (purchase_order_id = 'PO-502' AND status = 'Submitted')") == 2, workflow.Name, "Wrong purchase order status");
        Console.WriteLine($"{workflow.Name} emailed PO-501, PO-502 waits in the Inbox");
    }

    private async Task InvoiceAsync()
    {
        object Column(string source, string target, string type) => new { sourceColumn = source, targetColumn = target, dataType = type };
        var workflow = new WorkflowDocument { Name = "ERP invoice import", Active = true };
        Step(workflow, "daily", "schedule", "Every day at 7", 0, 160, new { Repeat = "Cron", Cron = "0 7 * * *" });
        Step(workflow, "read", "fetch", "Get all orders", 300, 160, new
        {
            From = "Http", Method = "GET", RecordsPath = "carts",
            Settings = new { url = "https://dummyjson.com/carts?limit=0&select=userId,total,discountedTotal,totalQuantity" }
        }, "daily");
        Step(workflow, "sync", "deltasync", "Only new or changed orders", 600, 160, new { IdColumn = "id" }, "read");
        Step(workflow, "map", "mapping", "Map invoices", 900, 160, new
        {
            Columns = new[]
            {
                Column("id", "order_id", "int"), Column("userId", "customer_id", "int"), Column("totalQuantity", "quantity", "int"),
                Column("total", "total", "decimal"), Column("discountedTotal", "amount_due", "decimal")
            }
        }, "sync");
        // Stops on a failed row, otherwise Smart Sync remembers the order and never offers it again
        Step(workflow, "save", "write", "Save invoices", 1200, 160, new { To = "Database", ConnectionId = _erp, Table = "invoices", Load = "Upsert", KeyColumns = "order_id", OnError = "Fail" }, "map");

        var id = (await _workflows.SaveAsync(null, workflow, userId)).Id!.Value;
        var engine = services.GetRequiredService<WorkflowEngine>();
        var first = await engine.RunAsync(id, null);
        if (Offline(first))
            return;
        var orders = first.Nodes.Single(n => n.NodeId == "read").RowCount;
        Expect(first.Status == WorkflowRunStatus.Success && orders > 0 && await CountAsync("invoices") == orders, workflow.Name, first.ErrorMessage ?? "Not every order has an invoice");
        var again = await engine.RunAsync(id, null);
        if (Offline(again))
            return;
        Expect(again.Status == WorkflowRunStatus.Success && again.Nodes.Single(n => n.NodeId == "save").Status == WorkflowRunStatus.Skipped, workflow.Name, again.ErrorMessage ?? "Orders were imported twice");
        Console.WriteLine($"{workflow.Name} saved {orders} invoices and skipped them on the second run");

        // The orders come from a public mock API, the seed must also work without internet
        bool Offline(WorkflowExecution run)
        {
            if (run.Nodes.SingleOrDefault(n => n.NodeId == "read")?.Status != WorkflowRunStatus.Failed)
                return false;
            Console.WriteLine($"{workflow.Name} was not verified, the mock API did not answer. {run.ErrorMessage}");
            return true;
        }
    }

    public static void Step(WorkflowDocument workflow, string id, string type, string name, double x, double y, object config, string? from = null, string port = "main")
    {
        workflow.Nodes.Add(new WorkflowNode { Id = id, Type = type, Name = name, X = x, Y = y, Config = JsonSerializer.SerializeToNode(config)!.AsObject() });
        if (from != null)
            workflow.Edges.Add(new WorkflowEdge { From = from, FromPort = port, To = id });
    }

    private async Task<WorkflowExecution> LastRunAsync(int workflowId)
    {
        var last = (await _runs.ListAsync(workflowId, 1)).SingleOrDefault() ?? throw new InvalidOperationException($"Workflow {workflowId} did not run.");
        return (await _runs.GetAsync(last.Id))!;
    }

    private async Task<int> CountAsync(string rows)
    {
        await using var db = new SqliteConnection(erpConnection);
        return await db.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {rows}");
    }

    public static void Expect(bool ok, string name, string? problem)
    {
        if (!ok)
            throw new InvalidOperationException($"{name} is wrong. {problem}");
    }
}
