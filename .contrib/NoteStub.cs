using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

// Stands in for the web shop for the seed and the served demo, so neither needs the internet
public sealed class NoteStub : IAsyncDisposable
{
    public const int Port = 8086;
    public static readonly string Url = $"http://127.0.0.1:{Port}";

    private readonly WebApplication _app;

    private NoteStub(WebApplication app) => _app = app;

    public ConcurrentQueue<string> Paths { get; } = new();

    public static async Task<NoteStub> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.Urls.Add(Url);
        var stub = new NoteStub(app);
        app.MapPost("/{**path}", (HttpRequest request) =>
        {
            stub.Paths.Enqueue(request.Path);
            return Results.Json(new { id = 1 });
        });
        await app.StartAsync();
        return stub;
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
