namespace Reef.Helpers;

// Local stand-in for the shop API, the CRM, the checkout API, the HubSpot contacts API, Home Assistant and the Kafka REST Proxy the demo workflows call
public static class MockHost
{
    public static readonly int Port = int.TryParse(Environment.GetEnvironmentVariable("REEF_MOCK_PORT"), out var port) ? port : 8086;
    public static readonly string Url = $"http://127.0.0.1:{Port}";
    public const string HubSpotToken = "demo-hubspot-token";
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
        MapHubSpot(app, received);
        app.MapGet("/assets/logo.png", () => Results.File(Logo, "image/png"));
        await app.StartAsync();
        return app;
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
