using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;
using Reef.Core.Workflows.Models;
using Reef.Helpers;

namespace Reef.Core.Workflows.Triggers;

// Stores files sent to a webhook, as a form or as the whole body
public sealed class WebhookUploads
{
    public const long MaxBytes = 25 * 1024 * 1024;

    // Senders label JSON as text, form or octet-stream too, so those stay JSON
    private static readonly string[] JsonLabels = ["text/plain", "application/x-www-form-urlencoded", "application/octet-stream"];

    public bool Accepts(HttpRequest request) =>
        MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
        && type.MediaType.Value is { } name
        && !name.Contains("json", StringComparison.OrdinalIgnoreCase)
        && !JsonLabels.Contains(name, StringComparer.OrdinalIgnoreCase);

    public static string CreateFolder() =>
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), TempPaths.WorkflowRoot, $"upload-{Guid.NewGuid():N}")).FullName;

    public static void LimitBody(HttpRequest request)
    {
        if (request.ContentLength > MaxBytes)
            throw new BadHttpRequestException($"The request is larger than {MaxBytes / 1024 / 1024} MB", StatusCodes.Status413PayloadTooLarge);
        // Covers senders that leave the length out
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = MaxBytes;
    }

    public async Task<List<WorkflowFile>> SaveAsync(HttpRequest request, string folder, CancellationToken ct)
    {
        var files = new List<WorkflowFile>();
        if (!request.HasFormContentType)
        {
            var disposition = ContentDispositionHeaderValue.TryParse(request.Headers.ContentDisposition.ToString(), out var header) ? header : null;
            var sent = disposition?.FileNameStar.Value ?? HeaderUtilities.RemoveQuotes(disposition?.FileName ?? default).Value;
            var saved = await StoreAsync(request.Body, sent, request.ContentType, folder, 0, ct);
            return saved.Size == 0 ? [] : [saved];
        }
        foreach (var file in (await request.ReadFormAsync(ct)).Files)
        {
            await using var content = file.OpenReadStream();
            files.Add(await StoreAsync(content, file.FileName, file.ContentType, folder, files.Count, ct));
        }
        return files;
    }

    // The sent name never becomes a path
    private static async Task<WorkflowFile> StoreAsync(Stream content, string? sentName, string? contentType, string folder, int index, CancellationToken ct)
    {
        var name = string.Join("_", (sentName ?? "").Split('/', '\\')[^1].Split(Path.GetInvalidFileNameChars()));
        if (name.Trim('.', ' ').Length == 0)
            name = $"upload{index + 1}";
        var path = Path.Combine(folder, $"{index}.upload");
        await using (var target = File.Create(path))
            await content.CopyToAsync(target, ct);
        return new WorkflowFile(path, name, contentType ?? "application/octet-stream", new FileInfo(path).Length);
    }
}
