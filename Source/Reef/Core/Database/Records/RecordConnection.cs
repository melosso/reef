using System.Data.Common;
using System.Net;
using Reef.Core.Security;

namespace Reef.Core.Database.Records;

internal sealed class RecordConnection
{
    public required Uri Url { get; init; }
    public required string Table { get; init; }
    public required string Token { get; init; }

    public static bool Supports(string type) => type.Equals("Baseport", StringComparison.OrdinalIgnoreCase)
        || type.Equals("TrailBase", StringComparison.OrdinalIgnoreCase);

    public static RecordConnection Parse(string type, string connectionString)
    {
        DbConnectionStringBuilder settings;
        try
        {
            settings = new() { ConnectionString = connectionString };
        }
        catch (ArgumentException)
        {
            throw new ArgumentException("Enter a connection string with Url, Table and Token.");
        }

        string Get(string key) => settings.TryGetValue(key, out var value) ? value.ToString()!.Trim() : "";
        if (settings.Keys.Cast<string>().Except(["Url", "Table", "Token"], StringComparer.OrdinalIgnoreCase).Any())
            throw new ArgumentException("Supported settings are Url, Table and Token.");

        if (!Uri.TryCreate(Get("Url"), UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https")
            || url.UserInfo.Length + url.Query.Length + url.Fragment.Length != 0)
            throw new ArgumentException("Enter an HTTP or HTTPS server URL without credentials, query or fragment.");
        if (IPAddress.TryParse(url.DnsSafeHost, out var address) && LinkLocalGuard.IsLinkLocal(address))
            throw new ArgumentException("Link-local addresses are blocked.");

        var table = Get("Table");
        if (table.Length == 0 || table is "." or ".." || table.IndexOfAny(['/', '\\', '?', '#', '%']) >= 0 || table.Any(char.IsControl))
            throw new ArgumentException("Enter the table's API name.");
        var token = Get("Token");
        if (token.Length == 0 && type.Equals("Baseport", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Enter a Baseport API token.");
        if (token.Any(char.IsWhiteSpace) || token.Any(char.IsControl))
            throw new ArgumentException("Enter the token without the Bearer prefix.");
        if (token.Length > 0 && url.Scheme != "https" && !url.IsLoopback)
            throw new ArgumentException("Use HTTPS when sending a token outside localhost.");

        return new() { Url = new Uri(url.AbsoluteUri.TrimEnd('/') + "/"), Table = table, Token = token };
    }
}
