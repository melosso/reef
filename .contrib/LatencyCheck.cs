using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Helpers;

// Times five calls to the checkout API and mails an alert when the median is over the limit
public static class LatencyCheck
{
    private const int LimitMs = 250;
    private const int SlowMs = 400;

    public static async Task SeedAsync(IServiceProvider services, int connection, int userId, int mailId, int alertId, string inbox)
    {
        var workflows = services.GetRequiredService<WorkflowService>();
        var engine = services.GetRequiredService<WorkflowEngine>();
        await using var api = await MockHost.StartAsync();
        var saved = await workflows.SaveAsync(null, Workflow(SlowMs), userId);
        var id = saved.Id!.Value;

        var slow = await RunAsync();
        if (slow.Length != 1)
            throw new InvalidDataException($"Payment latency sent {slow.Length} alerts for a slow API");
        using var message = await MimeKit.MimeMessage.LoadAsync(slow[0]);
        var median = int.Parse(System.Text.RegularExpressions.Regex.Match(message.Subject ?? "", @"(\d+) ms").Groups[1].Value);
        if (median < SlowMs - 10 || message.HtmlBody?.Contains($"{median} ms") != true || message.HtmlBody.Contains("{{"))
            throw new InvalidDataException($"Payment latency reported {median} ms for an API that takes {SlowMs} ms");

        // The saved workflow calls the fast API, so the schedule stays quiet
        var fast = Workflow(0);
        fast.Version = saved.Version;
        await workflows.SaveAsync(id, fast, userId);
        if ((await RunAsync()).Length != 0)
            throw new InvalidDataException("Payment latency sent an alert for a fast API");
        Console.WriteLine($"Payment latency measured {median} ms and sent an alert, then stayed quiet for a fast API");

        async Task<string[]> RunAsync()
        {
            var before = Directory.GetFiles(inbox);
            var run = await engine.RunAsync(id, null);
            if (run.Status != WorkflowRunStatus.Success || run.ErrorMessage is not null)
                throw new InvalidOperationException($"Payment latency failed. {run.ErrorMessage}");
            return Directory.GetFiles(inbox).Except(before).ToArray();
        }

        WorkflowDocument Workflow(int delay)
        {
            var workflow = new WorkflowDocument { Name = "Payment latency", Active = true };
            OrderEmails.Step(workflow, "start", "schedule", "Every 5 minutes", 0, 200, new { Repeat = "Cron", Cron = "*/5 * * * *" });
            OrderEmails.Step(workflow, "samples", "query", "Five samples", 240, 200, new { ConnectionId = connection, Query = "WITH samples(sample) AS (VALUES (1), (2), (3), (4), (5)) SELECT sample FROM samples" }, "start");
            OrderEmails.Step(workflow, "call", "fetch", "Call the checkout API", 480, 200, new
            {
                From = "Http", Method = "GET", RunPerRow = true, FullResponse = true, Settings = new { url = $"{MockHost.Url}/api/v2/checkout?delayMs={delay}" }
            }, "samples");
            OrderEmails.Step(workflow, "summary", "query", "Median response time", 720, 200, new { ConnectionId = connection, Query = Summary }, "call");
            OrderEmails.Step(workflow, "slow", "if", "Over the limit", 960, 200, new { Column = "median_ms", Operator = "greaterThan", Value = $"{LimitMs}" }, "summary");
            OrderEmails.Step(workflow, "mail", "email", "Send alert", 1200, 200, new
            {
                DestinationId = mailId, TemplateId = alertId, RecipientsFrom = "Fixed", Recipients = "inbox@example.com", SubjectColumn = "subject", SkipWhenEmpty = true
            }, "slow", "true");
            return workflow;
        }
    }

    private static readonly string Summary = $$$"""
        WITH calls AS (
          SELECT value AS ms FROM json_each({{ node.call.items | array.map "durationMs" }})
        ),
        summary AS (
          SELECT count(*) AS calls, min(ms) AS fastest_ms, max(ms) AS slowest_ms,
            (SELECT ms FROM calls ORDER BY ms LIMIT 1 OFFSET (SELECT count(*) / 2 FROM calls)) AS median_ms
          FROM calls
        )
        SELECT median_ms, fastest_ms, slowest_ms,
          'Checkout API is slow: ' || median_ms || ' ms' AS subject,
          'Munt' AS company, 'Demo' AS environment, 'PERFORMANCE WARNING' AS severity_level, '#8a4b00' AS status_color, '#fef7e0' AS status_bg,
          'Checkout API is slow' AS title,
          'The median response time is ' || median_ms || ' ms. The limit is {{{LimitMs}}} ms.' AS body,
          json_array(
            json_object('label', 'Endpoint', 'value', 'GET /api/v2/checkout'),
            json_object('label', 'Fastest', 'value', fastest_ms || ' ms'),
            json_object('label', 'Slowest', 'value', slowest_ms || ' ms'),
            json_object('label', 'Calls', 'value', calls)
          ) AS details_json,
          NULL AS error_log, '{{{MockHost.Url}}}/api/v2/checkout' AS action_url, 'Open the endpoint' AS action_text,
          'Checked every 5 minutes.' AS note
        FROM summary
        """;
}
