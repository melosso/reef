using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Secrets;
using Reef.Core.Secrets.Models;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Helpers;
using System.Collections.Concurrent;

// Compares running containers with their latest GitHub release and reports each update once through Home Assistant
public static class ContainerUpdates
{
    // The source label names the GitHub repository, images on ghcr.io often use the same path
    private const string Images = """
        const rows = [];
        for (const { json, pairedItem } of items) {
          const image = json.Image.split('@')[0];
          const colon = image.lastIndexOf(':');
          const current = colon > image.lastIndexOf('/') ? image.slice(colon + 1) : 'latest';
          const source = json.Labels?.['org.opencontainers.image.source'] ?? '';
          const repository = source.match(/github\.com\/([^/]+\/[^/#?]+)/)?.[1] ?? image.match(/^ghcr\.io\/([^/]+\/[^/:]+)/)?.[1];
          if (!repository || !/^v?\d+\.\d+/.test(current)) continue;
          rows.push({ json: { container: json.Names[0].slice(1), repository: repository.replace(/\.git$/, ''), current }, pairedItem });
        }
        return rows;
        """;

    private const string Releases = """
        const found = new Map();
        for (const { json } of items) {
          if (/rate limit/i.test(json.message ?? '')) throw new Error('GitHub API rate limit exceeded');
          const repository = json.html_url?.match(/\/([^/]+\/[^/]+)\/releases\//)?.[1];
          if (!repository) continue;
          found.set(repository.toLowerCase(), {
            repository, latest: json.tag_name, url: json.html_url,
            breaking: /(?<!no )breaking change/i.test(json.body ?? ''),
          });
        }
        return [...found.values()];
        """;

    private const string Compare = """
        const parts = version => version.match(/(\d+)\.(\d+)(?:\.(\d+))?/)?.slice(1).map(part => Number(part ?? 0));
        const rows = [];
        for (const { json, pairedItem } of items) {
          const current = parts(json.current), latest = parts(json.latest);
          const changed = latest?.findIndex((part, i) => part !== current[i]) ?? -1;
          if (changed < 0 || latest[changed] < current[changed]) continue;
          const level = ['major', 'minor', 'patch'][changed];
          rows.push({
            json: {
              container: json.container, current: json.current, latest: json.latest, level, url: json.url,
              priority: level === 'major' || json.breaking ? 'high' : 'normal',
              summary: `${json.current} to ${json.latest} (${level}${json.breaking ? ', breaking changes' : ''})`,
            },
            pairedItem,
          });
        }
        return rows;
        """;

    private const string Digest = """
        return {
          title: `${items.length} container ${items.length === 1 ? 'update' : 'updates'} available`,
          message: items.map(({ json }) => `${json.container}: ${json.summary}`).sort().join('\n'),
        };
        """;

    private const string HighBody = """
        {"title":{{ "Check before updating " + json.container | object.to_json }},"message":{{ json.summary | object.to_json }},"data":{"tag":{{ "reef-" + json.container | object.to_json }},"url":{{ json.url | object.to_json }},"clickAction":{{ json.url | object.to_json }}}}
        """;

    private const string DigestBody = """
        {"title":{{ json.title | object.to_json }},"message":{{ json.message | object.to_json }},"data":{"tag":"reef-container-updates"}}
        """;

    private static readonly string[] Expected =
    [
        "3 container updates available|dns: v0.107.0 to v0.107.5 (patch)\nphotos-worker: v1.9.2 to v1.10.0 (minor)\nphotos: v1.9.2 to v1.10.0 (minor)",
        "Check before updating git|1.21.0 to v7.0.0 (major)",
        "Check before updating proxy|2.4.1 to v2.5.0 (minor, breaking changes)"
    ];

    public static async Task SeedAsync(IServiceProvider services, int userId)
    {
        var secret = await services.GetRequiredService<SecretService>().CreateAsync(new Secret
        {
            Name = "Home Assistant (demo)", Type = SecretTypes.Bearer, Value = MockHost.HomeAssistantToken, Host = MockHost.Url
        });
        var workflow = Workflow(secret);
        var id = (await services.GetRequiredService<WorkflowService>().SaveAsync(null, workflow, userId)).Id!.Value;
        var engine = services.GetRequiredService<WorkflowEngine>();

        var received = new ConcurrentQueue<string>();
        var outage = true;
        await using (await MockHost.StartAsync(received.Enqueue, _ => outage))
        {
            var failed = await engine.RunAsync(id, null);
            if (failed.Status != WorkflowRunStatus.Failed || !received.IsEmpty)
                throw new InvalidOperationException($"{workflow.Name} must fail while Home Assistant is down. {failed.Status}");
            outage = false;
            // The second run reports what the outage held back, the third run has nothing new
            for (var i = 0; i < 2; i++)
            {
                var run = await engine.RunAsync(id, null);
                if (run.Status != WorkflowRunStatus.Success || run.ErrorMessage is not null)
                    throw new InvalidOperationException($"{workflow.Name} failed. {run.ErrorMessage}");
            }
        }
        if (!received.Order(StringComparer.Ordinal).SequenceEqual(Expected))
            throw new InvalidDataException($"{workflow.Name} sent: {string.Join(" / ", received)}");
        Console.WriteLine($"{workflow.Name} sent {received.Count} Home Assistant notifications after an outage and none on the next run");
    }

    private static WorkflowDocument Workflow(int secret)
    {
        object Notify() => new { url = $"{MockHost.Url}/api/services/notify/notify", authType = "Secret" };
        var workflow = new WorkflowDocument { Name = "Container updates", Active = true };
        OrderEmails.Step(workflow, "start", "schedule", "Every day at 8", 0, 200, new { Repeat = "Cron", Cron = "0 8 * * *" });
        OrderEmails.Step(workflow, "containers", "fetch", "Running containers", 280, 200, new { From = "Http", Method = "GET", Settings = new { url = $"{MockHost.Url}/containers/json" } }, "start");
        OrderEmails.Step(workflow, "images", "code", "Read image versions", 560, 200, new { Code = Images }, "containers");
        OrderEmails.Step(workflow, "github", "fetch", "Latest release", 840, 320, new
        {
            From = "Http", Method = "GET", RunPerRow = true, SkipWhenEmpty = true, NeverError = true,
            Settings = new { url = MockHost.Url + "/repos/{{ json.repository }}/releases/latest", headerList = new[] { new { name = "User-Agent", value = "Reef" } } }
        }, "images");
        OrderEmails.Step(workflow, "releases", "code", "Read releases", 1120, 320, new { Code = Releases }, "github");
        OrderEmails.Step(workflow, "join", "merge", "Join on repository", 1400, 200, new { Mode = "join", JoinColumn = "repository" });
        workflow.Edges.Add(new WorkflowEdge { From = "images", FromPort = "main", To = "join", ToPort = "input1" });
        workflow.Edges.Add(new WorkflowEdge { From = "releases", FromPort = "main", To = "join", ToPort = "input2" });
        OrderEmails.Step(workflow, "compare", "code", "Compare versions", 1680, 200, new { Code = Compare }, "join");
        OrderEmails.Step(workflow, "new", "deltasync", "Only new updates", 1960, 200, new { IdColumn = "container, latest" }, "compare");
        OrderEmails.Step(workflow, "priority", "if", "Major or breaking", 2240, 200, new { Column = "priority", Operator = "equals", Value = "high" }, "new");
        OrderEmails.Step(workflow, "high", "fetch", "Notify per update", 2520, 80, new
        {
            From = "Http", Method = "POST", SecretId = secret, RunPerRow = true, SkipWhenEmpty = true, Body = HighBody, Settings = Notify()
        }, "priority", "true");
        OrderEmails.Step(workflow, "digest", "code", "Write digest", 2520, 320, new { Code = Digest, SkipWhenEmpty = true }, "priority", "false");
        OrderEmails.Step(workflow, "low", "fetch", "Notify digest", 2800, 320, new
        {
            From = "Http", Method = "POST", SecretId = secret, SkipWhenEmpty = true, Body = DigestBody, Settings = Notify()
        }, "digest");
        workflow.Notes.Add(new WorkflowNote { Id = "note-docker", X = 280, Y = 0, Text = "Change the Docker URL\nUse a read-only socket proxy, like http://docker-proxy:2375/containers/json." });
        workflow.Notes.Add(new WorkflowNote { Id = "note-github", X = 840, Y = 500, Text = "Change the GitHub URL\nUse https://api.github.com. Without a token, GitHub allows 60 requests per hour." });
        workflow.Notes.Add(new WorkflowNote { Id = "note-notify", X = 2520, Y = -120, Text = "Change the Home Assistant URL\nSet your own address in both notify steps. Create a secret with a long-lived access token." });
        return workflow;
    }
}
