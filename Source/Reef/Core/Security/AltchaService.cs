using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Reef.Core.Models;

namespace Reef.Core.Security;

/// <summary>Issues and checks ALTCHA proof of work challenges in the altcha-lib v1 format, each solution passes once</summary>
public sealed class AltchaService(IConfiguration configuration, IHostEnvironment environment)
{
    private const string Algorithm = "SHA-256";
    private const int MaxNumber = 1_000_000;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly byte[] _key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(configuration["Reef:Jwt:SecretKey"] ?? ""), "altcha"u8);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _used = new();

    public AltchaChallenge CreateChallenge()
    {
        var expires = DateTimeOffset.UtcNow.Add(Lifetime).ToUnixTimeSeconds();
        var salt = $"{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12))}?expires={expires}&";
        var challenge = Hash(salt + RandomNumberGenerator.GetInt32(MaxNumber + 1));
        return new AltchaChallenge(Algorithm, challenge, MaxNumber, salt, Sign(challenge));
    }

    // Development skips the check so local tools and agents can sign in, the widget still renders
    public bool Verify(string? payload) => environment.IsDevelopment() || Check(payload);

    // Browsers run the widget only in a secure context, so plain http from another host signs in without it
    public static bool Applies(HttpRequest request)
    {
        var host = request.Host.Host.Trim('[', ']');
        return request.IsHttps || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
    }

    private bool Check(string? payload)
    {
        try
        {
            using var document = JsonDocument.Parse(Convert.FromBase64String(payload ?? ""));
            var root = document.RootElement;
            if (root.GetProperty("algorithm").GetString() != Algorithm || !root.GetProperty("number").TryGetInt64(out var number))
                return false;

            var salt = root.GetProperty("salt").GetString() ?? "";
            var query = HttpUtility.ParseQueryString(salt.Split('?', 2) is [_, var rest] ? rest : "");
            if (!long.TryParse(query["expires"], out var seconds) || DateTimeOffset.FromUnixTimeSeconds(seconds) is var expires && expires < DateTimeOffset.UtcNow)
                return false;

            var challenge = Hash(salt + number);
            var signature = root.GetProperty("signature").GetString() ?? "";
            if (!Same(challenge, root.GetProperty("challenge").GetString()) || !Same(Sign(challenge), signature))
                return false;

            foreach (var (key, until) in _used)
                if (until < DateTimeOffset.UtcNow) _used.TryRemove(key, out _);
            return _used.TryAdd(signature, expires);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private string Sign(string challenge) => Convert.ToHexStringLower(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(challenge)));

    private static bool Same(string a, string? b) =>
        b is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
