using System.Text.Json.Serialization;
using Reef.Core.Secrets.Models;

namespace Reef.Core.Sources;

public sealed record HttpSourceConfig
{
    public string? Url { get; init; }
    public string Method { get; set; } = "GET";
    public string? AuthType { get; init; }
    public string? AuthToken { get; init; }
    public string? ApiKeyHeader { get; init; }
    public string? ApiKeyParam { get; init; }
    public Dictionary<string, string>? Headers { get; init; }
    public List<HttpParameter>? HeaderList { get; init; }
    public List<HttpParameter>? Query { get; init; }
    public string? Body { get; set; }
    public string? ContentType { get; init; }
    public int? TimeoutSeconds { get; init; }

    // Set from a saved secret only, settings in JSON cannot loosen it
    [JsonIgnore]
    public string? AllowedHost { get; init; }

    public HttpSourceConfig WithSecret(HttpSecret secret) =>
        this with { AuthType = secret.Type, AuthToken = secret.Value, ApiKeyHeader = secret.KeyName, ApiKeyParam = secret.KeyName, AllowedHost = secret.Host };

    // Credentials stay with the host they were entered for
    public HttpSourceConfig WithoutCredentials() => this with { AuthType = null, AuthToken = null, Headers = null, HeaderList = null };
}
