using System.Data.Common;
using System.Net;
using Microsoft.Data.SqlClient;
using MySqlConnector;
using Npgsql;

namespace Reef.Core.Secrets;

// Reads which servers receive the password of a connection string
internal static class ConnectionHosts
{
    // One or more hosts separated by commas, each with an optional port
    public static string? Normalize(string? text)
    {
        var hosts = (text ?? "").Split(',', StringSplitOptions.TrimEntries).Select(Host).ToList();
        return hosts.Contains(null) ? null : string.Join(", ", hosts.Distinct());
    }

    public static bool Allows(string allowed, IEnumerable<string> servers)
    {
        var hosts = allowed.Split(", ").ToHashSet();
        return servers.Select(Host).All(s => s is not null && (hosts.Contains(s) || hosts.Contains(new Uri($"tcp://{s}").Host)));
    }

    public static List<string> Of(string type, string settings) => type.ToUpperInvariant() switch
    {
        "SQLSERVER" or "MSSQL" => SqlServer(new SqlConnectionStringBuilder(settings)),
        "MYSQL" or "MARIADB" => MySql(new MySqlConnectionStringBuilder(settings)),
        "POSTGRESQL" or "POSTGRES" => Postgres(new NpgsqlConnectionStringBuilder(settings)),
        "KAFKA" => [.. Value(settings, "Servers").Split(',', StringSplitOptions.TrimEntries).Select(s => s[(s.IndexOf("://", StringComparison.Ordinal) is >= 0 and var i ? i + 3 : 0)..])],
        "BASEPORT" or "TRAILBASE" or "RABBITMQ" => [Address(type.Equals("RabbitMQ", StringComparison.OrdinalIgnoreCase) ? settings : Value(settings, "Url"))],
        _ => throw new ArgumentException("This connection type does not support secrets")
    };

    public static string Address(string url) => Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ? WithPort(uri.Host, uri.Port > 0 ? uri.Port : uri.Scheme == "amqps" ? 5671 : 5672) : "";

    private static List<string> SqlServer(SqlConnectionStringBuilder settings) =>
        [.. new[] { settings.DataSource, settings.FailoverPartner }.Where((s, i) => i == 0 || s.Length > 0).Select(SqlServer)];

    // Named instances have a port that only the server knows
    private static string SqlServer(string source)
    {
        source = source.Trim();
        if (source.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
            source = source[4..];
        var parts = source.Split(',', StringSplitOptions.TrimEntries);
        var name = parts[0].Split('\\');
        return parts.Length switch
        {
            1 => name.Length == 1 ? WithPort(name[0], 1433) : Bracketed(name[0]),
            2 when int.TryParse(parts[1], out var port) => WithPort(name[0], port),
            _ => ""
        };
    }

    private static List<string> MySql(MySqlConnectionStringBuilder settings) =>
        settings.ConnectionProtocol is MySqlConnectionProtocol.Sockets
            ? [.. settings.Server.Split(',', StringSplitOptions.TrimEntries).Select(s => WithPort(s, (int)settings.Port))]
            : [""];

    private static List<string> Postgres(NpgsqlConnectionStringBuilder settings) =>
        [.. (settings.Host ?? "").Split(',', StringSplitOptions.TrimEntries).Select(s => s.Count(c => c == ':') == 1 || s.Contains("]:") ? s : WithPort(s, settings.Port))];

    private static string Value(string settings, string key) =>
        new DbConnectionStringBuilder { ConnectionString = settings }.TryGetValue(key, out var value) ? value.ToString()! : "";

    private static string WithPort(string host, int port) => $"{Bracketed(host)}:{port}";

    private static string Bracketed(string host) =>
        !host.StartsWith('[') && IPAddress.TryParse(host, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{host}]" : host;

    private static string? Host(string text) =>
        text.Length > 0 && text.IndexOfAny(['/', '\\', '?', '#', '@', ' ']) < 0 && Uri.TryCreate($"tcp://{Bracketed(text)}", UriKind.Absolute, out var uri)
            && Uri.CheckHostName(uri.Host) != UriHostNameType.Unknown
            ? uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}"
            : null;
}
