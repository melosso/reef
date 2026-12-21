namespace Reef.Helpers;

// Local stand-in for the shop API the demo workflows call
public static class MockHost
{
    public static readonly int Port = int.TryParse(Environment.GetEnvironmentVariable("REEF_MOCK_PORT"), out var port) ? port : 8086;
    public static readonly string Url = $"http://127.0.0.1:{Port}";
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
        app.MapPost("/wp-json/wc/v3/orders/{id:int}/notes", (HttpRequest request) =>
        {
            if (fails?.Invoke(Interlocked.Increment(ref calls)) == true)
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            // A repeated idempotency key answers as before without a second note
            if (request.Headers["Idempotency-Key"].ToString() is { Length: > 0 } key && !keys.TryAdd(key, true))
                return Results.Json(new { id = 1 });
            received?.Invoke(request.Path);
            return Results.Json(new { id = 1 });
        });
        app.MapGet("/assets/logo.png", () => Results.File(Logo, "image/png"));
        await app.StartAsync();
        return app;
    }
}
