using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Secrets;
using Reef.Core.Secrets.Models;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Helpers;
using System.Collections.Concurrent;

// Deletes the HubSpot contacts listed in an uploaded Excel file, one at a time, against the mock HubSpot API
public static class ContactCleanup
{
    private const string Search = """
        {"limit":1,"properties":["email"],"filterGroups":[{"filters":[{"propertyName":"email","operator":"EQ","value":{{ json.email | object.to_json }}}]}]}
        """;

    public static async Task SeedAsync(IServiceProvider services, int userId, string file)
    {
        var secret = await services.GetRequiredService<SecretService>().CreateAsync(new Secret
        {
            Name = "HubSpot (demo)", Type = SecretTypes.Bearer, Value = MockHost.HubSpotToken, Host = MockHost.Url
        });
        var workflows = services.GetRequiredService<WorkflowService>();
        var workflow = Workflow(secret);
        var id = (await workflows.SaveAsync(null, workflow, userId)).Id!.Value;
        var token = WebhookService.GenerateWebhookToken();
        await workflows.SetWebhookTokenHashAsync(id, "upload", WebhookService.ComputeTokenHash(token), default);

        var deleted = new ConcurrentQueue<string>();
        await using (await MockHost.StartAsync(deleted.Enqueue))
        {
            var upload = new WorkflowFile(file, Path.GetFileName(file), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", new FileInfo(file).Length);
            var run = await services.GetRequiredService<WorkflowEngine>().RunAsync(id, "upload", new WorkflowItems { Files = [upload] });
            if (run.Status != WorkflowRunStatus.Success || run.ErrorMessage is not null)
                throw new InvalidOperationException($"{workflow.Name} failed. {run.ErrorMessage}");
        }
        if (!deleted.SequenceEqual(["ada@example.com", "grace@example.com"]))
            throw new InvalidDataException($"{workflow.Name} deleted {string.Join(", ", deleted)}");
        Console.WriteLine($"{workflow.Name} deleted {string.Join(" and ", deleted)}, and skipped an unknown contact and an empty row");
        Console.WriteLine($"{workflow.Name} webhook: curl -F \"data=@.contrib/{Path.GetFileName(file)}\" http://127.0.0.1:8085/webhooks/workflows/{token}");
    }

    private static WorkflowDocument Workflow(int secret)
    {
        const string contacts = "/crm/v3/objects/contacts";
        object Settings(string path) => new { url = MockHost.Url + contacts + path, authType = "Secret" };
        var workflow = new WorkflowDocument { Name = "HubSpot contact cleanup", Active = true };
        OrderEmails.Step(workflow, "upload", "webhook", "Excel upload", 0, 200, new { });
        OrderEmails.Step(workflow, "extract", "parse", "Extract file data", 300, 200, new { Format = "XLSX" }, "upload");
        OrderEmails.Step(workflow, "map", "mapping", "Parse data", 600, 200, new
        {
            Columns = new[] { new { sourceColumn = "emails", targetColumn = "email", dataType = "string" } }
        }, "extract");
        OrderEmails.Step(workflow, "filled", "if", "Has an email", 900, 200, new { Column = "email", Operator = "isNotEmpty" }, "map");
        OrderEmails.Step(workflow, "each", "loop", "Loop over contacts", 1200, 200, new { BatchSize = 1 }, "filled", "true");
        // A failed search goes back to the loop, so it never reaches the delete
        OrderEmails.Step(workflow, "search", "fetch", "Search contact", 1500, 120, new
        {
            From = "Http", Method = "POST", SecretId = secret, RecordsPath = "results", OnError = StepErrors.ErrorOutput, Body = Search, Settings = Settings("/search")
        }, "each", "loop");
        OrderEmails.Step(workflow, "exists", "if", "If contact exists", 1800, 120, new { Column = "id", Operator = "isNotEmpty" }, "search");
        OrderEmails.Step(workflow, "delete", "fetch", "Delete contact", 2100, 40, new
        {
            From = "Http", Method = "DELETE", SecretId = secret, SkipWhenEmpty = true, Settings = Settings("/{{ json.id }}")
        }, "exists", "true");
        foreach (var (from, port) in new[] { ("delete", "main"), ("exists", "false"), ("search", "error") })
            workflow.Edges.Add(new WorkflowEdge { From = from, FromPort = port, To = "each" });
        workflow.Notes.Add(new WorkflowNote { Id = "start", X = 0, Y = 20, Text = "Start the workflow\nPost an Excel file to the webhook URL. Try .contrib/Contacts.xlsx." });
        workflow.Notes.Add(new WorkflowNote { Id = "column", X = 600, Y = 20, Text = "Change the column name\nThe sheet names its column emails. Map another name here." });
        return workflow;
    }
}
