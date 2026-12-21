namespace Reef.Helpers;

// Local stand-in for the shop API the demo workflows call
public static class MockHost
{
    public static readonly int Port = int.TryParse(Environment.GetEnvironmentVariable("REEF_MOCK_PORT"), out var port) ? port : 8086;
    public static readonly string Url = $"http://127.0.0.1:{Port}";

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
        await app.StartAsync();
        return app;
    }
}
