using System.Text;
using System.Text.RegularExpressions;
using Renci.SshNet;

namespace Reef.Core.Ssh;

public static partial class SshKeys
{
    public static PrivateKeyFile Read(string key, string? passphrase) => new(new MemoryStream(Encoding.UTF8.GetBytes(key)), string.IsNullOrEmpty(passphrase) ? null : passphrase);

    // A key pasted from a single-line field has spaces or \n in place of line breaks
    public static string Normalize(string key)
    {
        key = key.Trim();
        if (key.Contains('\n') || SingleLine().Match(key) is not { Success: true } match)
            return $"{key.ReplaceLineEndings("\n")}\n";
        var (label, body) = (match.Groups[1].Value, match.Groups[2].Value.Replace("\\n", " "));
        var headers = Header().Matches(body).Select(h => $"{h.Groups[1].Value}: {h.Groups[2].Value}\n").ToList();
        body = Header().Replace(body, "").Replace(" ", "");
        var lines = string.Join('\n', body.Chunk(64).Select(line => new string(line)));
        return $"-----BEGIN {label}-----\n{string.Concat(headers)}{(headers.Count > 0 ? "\n" : "")}{lines}\n-----END {label}-----\n";
    }

    [GeneratedRegex(@"\A-----BEGIN ([A-Z0-9 ]*PRIVATE KEY)-----(.+)-----END \1-----\z")]
    private static partial Regex SingleLine();

    [GeneratedRegex(@"(Proc-Type|DEK-Info):\s*(\S+)")]
    private static partial Regex Header();
}
