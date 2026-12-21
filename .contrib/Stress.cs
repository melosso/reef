using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Helpers;

// Runs the order note workflow with an outage from one call onward, then a clean run, and counts notes per order
public static class Stress
{
    public static async Task<bool> RunAsync(IServiceProvider services, int connection, int userId, string orderSql, int[] orderIds, int rounds)
    {
        var workflows = services.GetRequiredService<WorkflowService>();
        var engine = services.GetRequiredService<WorkflowEngine>();
        var digest = new Dictionary<string, object>();
        foreach (var policy in new[] { StepErrors.Stop, StepErrors.ErrorOutput, StepErrors.Continue })
        {
            int duplicates = 0, missing = 0;
            for (var round = 1; round <= rounds; round++)
            {
                var failAt = 1 + round * 7 % orderIds.Length;
                var workflow = Workflow($"Stress {policy} {round}", connection, orderSql, policy);
                var saved = await workflows.SaveAsync(null, workflow, userId);
                var paths = new ConcurrentQueue<string>();
                var outage = true;
                await using (await MockHost.StartAsync(paths.Enqueue, call => outage && call >= failAt))
                {
                    await engine.RunAsync(saved.Id!.Value, null);
                    outage = false;
                    await engine.RunAsync(saved.Id!.Value, null);
                }
                var notes = paths.GroupBy(p => p).ToDictionary(g => g.Key, g => g.Count());
                duplicates += notes.Values.Sum(n => n - 1);
                missing += orderIds.Count(id => !notes.ContainsKey($"/wp-json/wc/v3/orders/{id}/notes"));
            }
            digest[policy] = new { duplicates, missing };
        }
        // Continue accepts lost notes by design, so only the other settings must be exact
        var clean = digest.Where(d => d.Key != StepErrors.Continue).All(d => d.Value.ToString() == new { duplicates = 0, missing = 0 }.ToString());
        Console.WriteLine(JsonSerializer.Serialize(new { rounds, clean, digest }));
        return clean;
    }

    private static WorkflowDocument Workflow(string name, int connection, string sql, string policy)
    {
        var workflow = new WorkflowDocument { Name = name };
        Add(workflow, "start", "manual", new { });
        Add(workflow, "source", "query", new { ConnectionId = connection, Query = sql });
        Add(workflow, "sync", "deltasync", new { IdColumn = "order_number" });
        Add(workflow, "note", "fetch", new
        {
            From = "Http", Method = "POST", Settings = new { url = MockHost.Url + "/wp-json/wc/v3/orders/{{ json.order_id }}/notes", headerList = new[] { new { name = "Idempotency-Key", value = "note-{{ json.order_number }}" } } },
            Body = """{"note":"stress"}""", RunPerRow = true, SkipWhenEmpty = true, OnError = policy
        });
        return workflow;
    }

    private static void Add(WorkflowDocument workflow, string id, string type, object config)
    {
        if (workflow.Nodes.LastOrDefault() is { } previous)
            workflow.Edges.Add(new WorkflowEdge { From = previous.Id, FromPort = "main", To = id });
        workflow.Nodes.Add(new WorkflowNode { Id = id, Type = type, Name = id, X = workflow.Nodes.Count * 240, Y = 200, Config = JsonSerializer.SerializeToNode(config)!.AsObject() });
    }
}
