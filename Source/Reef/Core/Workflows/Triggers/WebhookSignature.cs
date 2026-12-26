using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine;

namespace Reef.Core.Workflows.Triggers;

public static class WebhookSignature
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    // Accepts hex and base64 with an optional sha256 prefix
    public static bool Matches(JsonObject config, string secret, IHeaderDictionary headers, ReadOnlySpan<byte> body, DateTimeOffset now)
    {
        var sent = headers[HeaderName(config)].ToString().Trim();
        if (sent.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase))
            sent = sent["sha256=".Length..];
        if (sent.Length == 0 || secret.Length == 0)
            return false;

        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(secret));
        if (NodeConfig.Text(config, WorkflowNodeCatalog.TimestampHeader).Trim() is { Length: > 0 } header)
        {
            var stamp = headers[header].ToString().Trim();
            if (!long.TryParse(stamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) || Math.Abs(now.ToUnixTimeSeconds() - (double)seconds) > Window.TotalSeconds)
                return false;
            hmac.AppendData(Encoding.UTF8.GetBytes($"{stamp}."));
        }
        hmac.AppendData(body);
        return Decode(sent) is { } expected && CryptographicOperations.FixedTimeEquals(hmac.GetHashAndReset(), expected);
    }

    public static string HeaderName(JsonObject config) => WebhookSettings.Or(config, WorkflowNodeCatalog.SignatureHeader, WorkflowNodeCatalog.DefaultSignatureHeader);

    private static byte[]? Decode(string text)
    {
        try
        {
            return text.Length == SHA256.HashSizeInBytes * 2 ? Convert.FromHexString(text) : Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
