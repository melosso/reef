namespace Reef.Core.Workflows.Models;

public sealed record TriggerRequest(string? ContentType, Dictionary<string, string> Headers, Dictionary<string, string> Query, byte[] Body)
{
    public HttpRequest ToHttpRequest()
    {
        var request = new DefaultHttpContext().Request;
        foreach (var (name, value) in Headers)
            request.Headers[name] = value;
        request.QueryString = QueryString.Create(Query.Select(q => KeyValuePair.Create(q.Key, (string?)q.Value)));
        request.ContentType = ContentType;
        request.ContentLength = Body.Length;
        request.Body = new MemoryStream(Body, writable: false);
        return request;
    }
}
