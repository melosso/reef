using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;

namespace Reef.Tests.Api;

public sealed class RecordApiHandler : HttpMessageHandler
{
    public List<JsonObject> Created { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var url = request.RequestUri!;
        if (url.AbsolutePath == "/app/api/records/v1/public_orders" && request.Headers.Authorization is null)
        {
            var offset = QueryHelpers.ParseQuery(url.Query).GetValueOrDefault("offset").ToString();
            var records = offset switch { "" => new[] { Data(1) }, "1" => [Data(2)], _ => [] };
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { records }) };
        }
        var baseport = url.AbsolutePath == "/app/api/v1/orders/records";
        if (!baseport && url.AbsolutePath != "/app/api/records/v1/orders")
            return new(HttpStatusCode.NotFound);
        if (request.Headers.Authorization?.ToString() != "Bearer sample-token")
            return new(HttpStatusCode.Unauthorized) { Content = new StringContent("Private error detail") };

        if (request.Method == HttpMethod.Post)
        {
            Created.Add((await request.Content!.ReadFromJsonAsync<JsonObject>(ct))!);
            return baseport
                ? new(HttpStatusCode.Created) { Content = JsonContent.Create(Row(3)) }
                : new(HttpStatusCode.OK) { Content = JsonContent.Create(new { ids = new[] { "3" } }) };
        }

        var query = QueryHelpers.ParseQuery(url.Query);
        var page = query.GetValueOrDefault("cursor").ToString() switch { "" => 1, "next+page=" => 2, _ => 3 };
        if (page == 3) return new(HttpStatusCode.BadRequest);
        var cursor = page == 1 ? "next+page=" : null;
        return new(HttpStatusCode.OK)
        {
            Content = baseport
                ? JsonContent.Create(new { rows = new[] { Row(page) }, page, pageSize = 1, total = 2, totalPages = 2, hasMore = page == 1, nextCursor = cursor })
                : JsonContent.Create(new { records = new[] { Data(page) }, cursor })
        };
    }

    private static object Row(int id) => new { id = id.ToString(), createdAt = DateTime.UnixEpoch, updatedAt = DateTime.UnixEpoch, data = Data(id) };

    private static JsonObject Data(int id)
    {
        var row = new JsonObject { ["id"] = id, ["name"] = "O'Brien", ["price"] = id * 10 };
        if (id == 2) row["later"] = true;
        return row;
    }
}
