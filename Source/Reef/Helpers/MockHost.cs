namespace Reef.Helpers;

// Local stand-in for the shop API, the CRM, the checkout API, the HubSpot contacts API, Home Assistant, Docker, GitHub releases and the Kafka REST Proxy the demo workflows call
public static class MockHost
{
    public static readonly int Port = int.TryParse(Environment.GetEnvironmentVariable("REEF_MOCK_PORT"), out var port) ? port : 8086;
    public static readonly string Url = $"http://127.0.0.1:{Port}";
    public const string HubSpotToken = "demo-hubspot-token";
    public const string HomeAssistantToken = "demo-home-assistant-token";
    public static readonly byte[] Logo = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAKAAAAAoCAIAAAD2TmbPAAAAbklEQVR42u3asQkAIAxE0QzhnNZO7AAB+4AzaBMe/AnutRdjTTUuTABYgAVYgAVYgAUY8G2ffJu5AQuwAAswYMCAAQMGDFiABViAAQMGDBgwYMACLMACLMCAAQMGDBiwX7QAC7AAAxZgARZg/a4ADgrYfBF3Cx0AAAAASUVORK5CYII=");

    public static async Task<WebApplication> StartAsync(Action<string>? received = null, Func<int, bool>? fails = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(System.Net.IPAddress.Loopback, Port));
        var app = builder.Build();
        var calls = 0;
        var keys = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        app.MapPost("/wp-json/wc/v3/orders/{id:int}/notes", ReceiveOnce);
        app.MapPut("/crm/orders/{id}", ReceiveOnce);
        IResult ReceiveOnce(HttpRequest request)
        {
            if (fails?.Invoke(Interlocked.Increment(ref calls)) == true)
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            // A repeated idempotency key answers as before without a second note
            if (request.Headers["Idempotency-Key"].ToString() is { Length: > 0 } key && !keys.TryAdd(key, true))
                return Results.Json(new { id = request.RouteValues["id"] });
            received?.Invoke(request.Path);
            return Results.Json(new { id = request.RouteValues["id"] });
        }
        app.MapPost("/v3/clusters/{cluster}/topics/{topic}/records", (string topic, System.Text.Json.Nodes.JsonObject message) =>
        {
            if (fails?.Invoke(Interlocked.Increment(ref calls)) == true)
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            received?.Invoke($"{topic} {message["key"]?["data"]} {message["value"]?["data"]?["eventId"]}");
            return Results.Json(new { error_code = 200, topic_name = topic });
        });
        app.MapGet("/api/v2/checkout", async (int? delayMs, CancellationToken ct) =>
        {
            await Task.Delay(Math.Clamp(delayMs ?? 0, 0, 5000), ct);
            return Results.Json(new { status = "ok" });
        });
        app.MapPost("/api/webhook/{id}", (System.Text.Json.Nodes.JsonObject body) => received?.Invoke($"{body["message"]}"));
        app.MapPost("/api/services/notify/{service}", (HttpRequest request, System.Text.Json.Nodes.JsonObject body) =>
        {
            if (request.Headers.Authorization != $"Bearer {HomeAssistantToken}")
                return Results.Unauthorized();
            if (fails?.Invoke(Interlocked.Increment(ref calls)) == true)
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            received?.Invoke($"{body["title"]}|{body["message"]}");
            return Results.Json(Array.Empty<object>());
        });
        MapContainers(app);
        MapHubSpot(app, received);
        app.MapGet("/assets/logo.png", () => Results.File(Logo, "image/png"));
        await app.StartAsync();
        return app;
    }

    private static void MapContainers(WebApplication app)
    {
        (string Name, string Image, string? Source)[] containers =
        [
            ("photos", "ghcr.io/example/photos:v1.9.2", null), ("photos-worker", "ghcr.io/example/photos:v1.9.2", null),
            ("dns", "example/dns:v0.107.0@sha256:0a1b", "https://github.com/example/dns"), ("git", "ghcr.io/example/git:1.21.0", null),
            ("proxy", "registry.example.com:5000/edge/proxy:2.4.1", "https://github.com/example/proxy.git"),
            ("media", "example/media:10.9.0", "https://github.com/example/media"), ("tool", "ghcr.io/example/tool:3.1.0", null),
            ("database", "postgres:latest", null)
        ];
        var releases = new Dictionary<string, (string Tag, string Notes)>
        {
            ["photos"] = ("v1.10.0", "Faster search. No breaking changes."), ["dns"] = ("v0.107.5", "Fixes"), ["git"] = ("v7.0.0", "New database schema"),
            ["proxy"] = ("v2.5.0", "Breaking change: the old config format is removed"), ["media"] = ("v10.9.0", "Fixes")
        };
        app.MapGet("/containers/json", () => containers.Select(c => new Dictionary<string, object>
        {
            ["Names"] = new[] { "/" + c.Name }, ["Image"] = c.Image, ["State"] = "running",
            ["Labels"] = c.Source is null ? new Dictionary<string, string>() : new() { ["org.opencontainers.image.source"] = c.Source }
        }));
        app.MapGet("/repos/{owner}/{name}/releases/latest", (string owner, string name) => releases.TryGetValue(name, out var release)
            ? Results.Json(new { html_url = $"https://github.com/{owner}/{name}/releases/tag/{release.Tag}", tag_name = release.Tag, body = release.Notes })
            : Results.Json(new { message = "Not Found" }, statusCode: StatusCodes.Status404NotFound));
    }

    // Deleted contacts return when the mock restarts
    private static void MapHubSpot(WebApplication app, Action<string>? received)
    {
        var contacts = new System.Collections.Concurrent.ConcurrentDictionary<string, string>
        {
            ["501"] = "ada@example.com", ["502"] = "grace@example.com", ["503"] = "linus@example.com"
        };
        var group = app.MapGroup("/crm/v3/objects/contacts");
        group.AddEndpointFilter(async (context, next) =>
            context.HttpContext.Request.Headers.Authorization == $"Bearer {HubSpotToken}"
                ? await next(context)
                : Results.Json(new { status = "error", category = "INVALID_AUTHENTICATION" }, statusCode: StatusCodes.Status401Unauthorized));
        group.MapGet("/", () => Found(contacts));
        group.MapPost("/search", (System.Text.Json.Nodes.JsonObject query) =>
        {
            var email = query["filterGroups"]?[0]?["filters"]?[0]?["value"]?.ToString();
            return Found(contacts.Where(c => c.Value.Equals(email, StringComparison.OrdinalIgnoreCase)));
        });
        group.MapDelete("/{id}", (string id) =>
        {
            if (contacts.TryRemove(id, out var email))
                received?.Invoke(email);
            return Results.NoContent();
        });
    }

    private static IResult Found(IEnumerable<KeyValuePair<string, string>> contacts)
    {
        var results = contacts.Select(c => new { id = c.Key, properties = new { email = c.Value } }).ToList();
        return Results.Json(new { total = results.Count, results });
    }
}
