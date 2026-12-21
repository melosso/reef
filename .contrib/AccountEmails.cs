using System.Collections.Concurrent;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Helpers;

// New users get a confirmation request, confirmed users get their terms, a second workflow publishes each email to its Kafka topic
public static class AccountEmails
{
    private const string Terms = "AccountTerms.pdf";

    public static async Task SeedAsync(IServiceProvider services, int connection, int erp, int userId, int mailId, int confirmId, int documentsId, int alertId, string folder, string exports)
    {
        var sql = await File.ReadAllTextAsync(Path.Combine(folder, "AccountUsers.sql"));
        var terms = await File.ReadAllBytesAsync(Path.Combine(folder, Terms));
        await File.WriteAllBytesAsync(Path.Combine(Directory.CreateDirectory(Path.Combine(exports, "attachments")).FullName, Terms), terms);

        var workflow = new WorkflowDocument { Name = "Munt account onboarding", Active = true };
        OrderEmails.Step(workflow, "start", "schedule", "Every 15 minutes", 0, 200, new { Repeat = "Cron", Cron = "*/15 * * * *" });
        OrderEmails.Step(workflow, "users", "query", "Read users", 240, 200, new { ConnectionId = connection, Query = sql }, "start");
        OrderEmails.Step(workflow, "sync", "deltasync", "Only new status changes", 480, 200, new { IdColumn = "event_id" }, "users");
        OrderEmails.Step(workflow, "route", "switch", "Pick the email", 720, 200, new { Column = "email_kind", Cases = new[] { new { Value = "confirm" }, new { Value = "documents" } } }, "sync");
        OrderEmails.Step(workflow, "confirm", "email", "Confirm account", 960, 100, Mail(mailId, confirmId), "route", "confirm");
        OrderEmails.Step(workflow, "documents", "email", "Important documents", 960, 300, Mail(mailId, documentsId, new
        {
            Enabled = true, Mode = "DirectPath", MissingFileStrategy = "Fail", DirectPath = new { BaseDirectory = "attachments", FilenameTemplate = Terms }
        }), "route", "documents");
        // Continues after three tries, any other setting would send the mail again
        OrderEmails.Step(workflow, "save", "command", "Save the event", 1200, 200, new
        {
            Runs = "Query", ConnectionId = erp, RunPerRow = true, SkipWhenEmpty = true, RetryOnFail = true, MaxTries = 3, RetryWaitMs = 1000, OnError = "Continue",
            Command = "INSERT INTO account_events (event_id, topic, short_id) VALUES ({{ json.event_id }}, {{ json.topic }}, {{ json.short_id }}) ON CONFLICT (event_id) DO NOTHING"
        }, "confirm");
        workflow.Edges.Add(new WorkflowEdge { From = "documents", FromPort = "main", To = "save" });
        OrderEmails.Step(workflow, "lost", "if", "Event not saved", 1440, 200, new { Column = "error", Operator = "isNotEmpty" }, "save");
        OrderEmails.Step(workflow, "alert", "email", "Report lost events", 1680, 200, new
        {
            DestinationId = mailId, TemplateId = alertId, RecipientsFrom = "Fixed", Recipients = "inbox@example.com", Subject = "Account events were not saved", SkipWhenEmpty = true, OnError = "Continue"
        }, "lost", "true");
        var saved = await services.GetRequiredService<WorkflowService>().SaveAsync(null, workflow, userId);
        var engine = services.GetRequiredService<WorkflowEngine>();

        await using var sample = new SqliteConnection("Data Source=:memory:");
        var users = (await sample.QueryAsync<(string Email, string Subject, string Name, string Url, string Kind, string Event)>(
            $"SELECT email, subject, first_name, confirm_url, email_kind, topic || ' ' || short_id || ' ' || event_id FROM ({sql})")).ToDictionary(u => u.Email);
        var count = users.Count;
        var expected = users.Values.Select(u => u.Event).Order().ToArray();
        var events = new ConcurrentQueue<string>();
        var inbox = Path.Combine(exports, "mail");
        var before = Directory.GetFiles(inbox);
        var run = await engine.RunAsync(saved.Id!.Value, null);
        if (run.Status != WorkflowRunStatus.Success || run.ErrorMessage is not null)
            throw new InvalidOperationException($"{workflow.Name} failed. {run.ErrorMessage}");
        var sent = Directory.GetFiles(inbox).Except(before).ToArray();
        foreach (var file in sent)
        {
            using var message = await MimeKit.MimeMessage.LoadAsync(file);
            if (!users.Remove(message.To.Mailboxes.Single().Address, out var user))
                throw new InvalidDataException($"Unexpected or repeated recipient in {file}");
            var html = System.Net.WebUtility.HtmlDecode(message.HtmlBody ?? "");
            if (message.Subject != user.Subject || !html.Contains($"Hi {user.Name},") || !html.Contains("<svg") || html.Contains("{{") || html.Contains(user.Url) != (user.Kind == "confirm"))
                throw new InvalidDataException($"{file} misses its subject, name, logo or link");
            using var content = new MemoryStream();
            message.Attachments.OfType<MimeKit.MimePart>().SingleOrDefault()?.Content?.DecodeTo(content);
            if (!content.ToArray().SequenceEqual(user.Kind == "documents" ? terms : []))
                throw new InvalidDataException($"{file} has the wrong attachment");
        }
        if (users.Count > 0)
            throw new InvalidDataException($"{workflow.Name} sent {sent.Length} emails for {count} users");
        var again = await engine.RunAsync(saved.Id!.Value, null);
        if (again.Status != WorkflowRunStatus.Success || Directory.GetFiles(inbox).Length != before.Length + sent.Length)
            throw new InvalidOperationException($"{workflow.Name} sent the same email twice. {again.ErrorMessage}");
        Console.WriteLine($"{workflow.Name} sent {sent.Length} emails and none on the second run");

        var publisher = new WorkflowDocument { Name = "Munt account events", Active = true };
        OrderEmails.Step(publisher, "start", "schedule", "Every minute", 0, 200, new { Repeat = "Cron", Cron = "* * * * *" });
        OrderEmails.Step(publisher, "events", "query", "Read saved events", 240, 200, new { ConnectionId = erp, Query = "SELECT event_id, topic, short_id FROM account_events ORDER BY rowid" }, "start");
        OrderEmails.Step(publisher, "sync", "deltasync", "Only unpublished events", 480, 200, new { IdColumn = "event_id" }, "events");
        // The error output keeps failed events out of Smart Sync, so the next run publishes them again
        OrderEmails.Step(publisher, "publish", "fetch", "Publish to Kafka", 720, 200, new
        {
            From = "Http", Method = "POST", RunPerRow = true, SkipWhenEmpty = true, OnError = "ErrorOutput",
            Settings = new { url = MockHost.Url + "/v3/clusters/demo/topics/{{ json.topic }}/records" },
            Body = """{"key":{"type":"JSON","data":"{{ json.short_id }}"},"value":{"type":"JSON","data":{"eventId":"{{ json.event_id }}","userId":"{{ json.short_id }}"}}}"""
        }, "sync");
        var publisherId = (await services.GetRequiredService<WorkflowService>().SaveAsync(null, publisher, userId)).Id!.Value;
        var outage = true;
        await using var kafka = await MockHost.StartAsync(events.Enqueue, call => outage && call > 10);
        await engine.RunAsync(publisherId, null);
        var early = events.Count;
        outage = false;
        await engine.RunAsync(publisherId, null);
        await engine.RunAsync(publisherId, null);
        if (early != 10 || !events.Order().SequenceEqual(expected))
            throw new InvalidDataException($"{publisher.Name} published {early} events in the outage and {events.Count} in total for {count} emails");
        Console.WriteLine($"{publisher.Name} published {early} events before an outage and the other {count - early} once after it");
    }

    // One run per row, so each email resolves its own attachment
    private static object Mail(int mailId, int templateId, object? attachments = null) => new
    {
        DestinationId = mailId, TemplateId = templateId, RecipientsFrom = "Column", RecipientsColumn = "email", SubjectColumn = "subject", RunPerRow = true, EmailAttachmentConfig = attachments
    };
}
