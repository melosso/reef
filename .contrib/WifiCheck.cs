using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Helpers;

// Sends a random cheerful message to a Home Assistant webhook once a day
public static class WifiCheck
{
    private static readonly string[] Messages =
    [
        "Wifi is still on!",
        "Good news: the wifi survived another day.",
        "The wifi is up. Carry on.",
        "Still connected. The router says hi.",
        "Wifi check passed. No need to restart anything."
    ];

    public static async Task SeedAsync(IServiceProvider services, int connection, int userId)
    {
        var workflows = services.GetRequiredService<WorkflowService>();
        var received = new System.Collections.Concurrent.ConcurrentQueue<string>();
        WorkflowDocument saved;
        await using (await MockHost.StartAsync(received.Enqueue))
        {
            saved = await workflows.SaveAsync(null, Workflow($"{MockHost.Url}/api/webhook/test"), userId);
            var run = await services.GetRequiredService<WorkflowEngine>().RunAsync(saved.Id!.Value, null);
            if (run.Status != WorkflowRunStatus.Success || run.ErrorMessage is not null)
                throw new InvalidOperationException($"Daily wifi message failed. {run.ErrorMessage}");
        }
        if (received.Count != 1 || !Messages.Contains(received.First()))
            throw new InvalidDataException($"Daily wifi message sent: {string.Join(", ", received)}");

        // The id is the only protection of the webhook, so it is random and never stored in the repository
        var url = Environment.GetEnvironmentVariable("HOME_ASSISTANT_WEBHOOK") is { Length: > 0 } own
            ? own : $"http://homeassistant.local:8123/api/webhook/{Guid.NewGuid():N}";
        var live = Workflow(url);
        live.Version = saved.Version;
        await workflows.SaveAsync(saved.Id!.Value, live, userId);
        Console.WriteLine($"Daily wifi message sent \"{received.First()}\". It now posts to {url}");

        WorkflowDocument Workflow(string webhook)
        {
            var workflow = new WorkflowDocument { Name = "Daily wifi message", Active = true };
            OrderEmails.Step(workflow, "start", "schedule", "Every day at 9", 0, 200, new { Repeat = "Cron", Cron = "0 9 * * *" });
            OrderEmails.Step(workflow, "pick", "query", "Pick a message", 240, 200, new
            {
                ConnectionId = connection,
                Query = $"WITH messages(message) AS (VALUES {string.Join(", ", Messages.Select(m => $"('{m}')"))}) SELECT message FROM messages ORDER BY random() LIMIT 1"
            }, "start");
            OrderEmails.Step(workflow, "push", "fetch", "Push to Home Assistant", 480, 200, new
            {
                From = "Http", Method = "POST", RunPerRow = true, Settings = new { url = webhook }, Body = """{"message":"{{ json.message }}"}"""
            }, "pick");
            return workflow;
        }
    }
}
