using System.Collections.Concurrent;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Helpers;

// One email per order status change, routed to the confirmation or the tracking template
public static class OrderEmails
{
    public static async Task SeedAsync(IServiceProvider services, int connection, int userId, int mailId, int confirmationId, int trackingId, string orderSql, string inbox)
    {
        var workflow = new WorkflowDocument { Name = "WooCommerce order emails", Active = true };
        Step(workflow, "start", "schedule", "Every 15 minutes", 0, 200, new { Repeat = "Cron", Cron = "*/15 * * * *" });
        Step(workflow, "orders", "query", "Read orders", 240, 200, new { ConnectionId = connection, Query = orderSql }, "start");
        Step(workflow, "sync", "deltasync", "Only new status changes", 480, 200, new { IdColumn = "event_id" }, "orders");
        Step(workflow, "route", "switch", "Pick the email", 720, 200, new { Column = "email_kind", Cases = new[] { new { Value = "confirmation" }, new { Value = "tracking" } } }, "sync");
        Step(workflow, "confirm", "email", "Order confirmation", 960, 100, Mail(mailId, confirmationId), "route", "confirmation");
        Step(workflow, "track", "email", "Tracking update", 960, 300, Mail(mailId, trackingId), "route", "tracking");
        Step(workflow, "confirmNote", "fetch", "Note confirmation", 1200, 100, Note("Order confirmation sent by Reef"), "confirm");
        Step(workflow, "trackNote", "fetch", "Note tracking", 1200, 300, Note("Tracking update sent by Reef"), "track");
        var saved = await services.GetRequiredService<WorkflowService>().SaveAsync(null, workflow, userId);
        var engine = services.GetRequiredService<WorkflowEngine>();

        await using var sample = new SqliteConnection("Data Source=:memory:");
        var events = (await sample.QueryAsync<(string Subject, string Number, string Kind, string Tracking, long OrderId)>(
            $"SELECT subject, order_number, email_kind, tracking_number, order_id FROM ({orderSql.TrimEnd().TrimEnd(';')}) WHERE email_kind <> 'none'")).ToDictionary(e => e.Subject);
        var notes = new ConcurrentQueue<string>();
        var before = Directory.GetFiles(inbox);
        await using (await MockHost.StartAsync(notes.Enqueue))
        {
            using var http = new HttpClient();
            if (!(await http.GetByteArrayAsync(MockHost.Url + "/assets/logo.png")).SequenceEqual(MockHost.Logo))
                throw new InvalidDataException("The mock host does not serve the logo");
            var run = await engine.RunAsync(saved.Id!.Value, null);
            if (run.Status != WorkflowRunStatus.Success || run.Nodes.Any(n => n.Status == WorkflowRunStatus.Failed))
                throw new InvalidOperationException($"{workflow.Name} failed. {run.ErrorMessage}");
            var again = await engine.RunAsync(saved.Id!.Value, null);
            if (again.Nodes.Any(n => n.NodeId is "confirm" or "track" && n.Status != WorkflowRunStatus.Skipped))
                throw new InvalidOperationException($"{workflow.Name} sent the same status twice. {again.ErrorMessage}");
        }

        var sent = Directory.GetFiles(inbox).Except(before).ToArray();
        if (sent.Length != events.Count)
            throw new InvalidDataException($"{workflow.Name} sent {sent.Length} emails for {events.Count} status changes");
        foreach (var file in sent)
        {
            using var message = await MimeKit.MimeMessage.LoadAsync(file);
            if (!events.Remove(message.Subject ?? "", out var expected))
                throw new InvalidDataException($"Unexpected or repeated email {message.Subject}");
            var html = message.HtmlBody ?? "";
            if (!html.Contains(expected.Number) || !html.Contains(MockHost.Url + "/assets/logo.png") || html.Contains("{{") ||
                (expected.Kind == "tracking" && !html.Contains(expected.Tracking)))
                throw new InvalidDataException($"{file} misses its order, logo or tracking number");
        }
        if (notes.Count != sent.Length || notes.Distinct().Count() != notes.Count)
            throw new InvalidDataException($"{workflow.Name} posted {notes.Count} notes for {sent.Length} emails");
        Console.WriteLine($"{workflow.Name} sent {sent.Length} emails with notes and skipped them on the second run");
    }

    private static object Mail(int mailId, int templateId) => new
    {
        DestinationId = mailId, TemplateId = templateId, RecipientsFrom = "Fixed", Recipients = "inbox@example.com", SubjectColumn = "subject", SkipWhenEmpty = true
    };

    // Continues on error, a failed note must not send the mail again
    private static object Note(string text) => new
    {
        From = "Http", Method = "POST", RunPerRow = true, SkipWhenEmpty = true, OnError = "Continue",
        Settings = new
        {
            url = MockHost.Url + "/wp-json/wc/v3/orders/{{ json.order_id }}/notes",
            headerList = new[] { new { name = "Idempotency-Key", value = "note-{{ json.event_id }}" } }
        },
        Body = JsonSerializer.Serialize(new { note = text, customer_note = false })
    };

    private static void Step(WorkflowDocument workflow, string id, string type, string name, double x, double y, object config, string? from = null, string port = "main")
    {
        workflow.Nodes.Add(new WorkflowNode { Id = id, Type = type, Name = name, X = x, Y = y, Config = JsonSerializer.SerializeToNode(config)!.AsObject() });
        if (from != null)
            workflow.Edges.Add(new WorkflowEdge { From = from, FromPort = port, To = id });
    }
}
