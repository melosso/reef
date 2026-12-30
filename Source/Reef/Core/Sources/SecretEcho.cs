using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Web;

namespace Reef.Core.Sources;

// Removes a saved secret from a response, because some APIs repeat the key they received
internal static class SecretEcho
{
    private const string Hidden = "[SECRET]";
    // shortcut: shorter secrets also match ordinary data and stay visible in an echo, raise this when secrets get a minimum length
    private const int ShortestSecret = 6;
    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task HideAsync(HttpResponseMessage response, string secret, CancellationToken ct)
    {
        var forms = Forms(secret);
        if (forms.Count == 0)
            return;
        response.ReasonPhrase = Hide(response.ReasonPhrase ?? "", forms);
        // Latin1 keeps every byte, so files stay intact
        var body = Encoding.Latin1.GetString(await response.Content.ReadAsByteArrayAsync(ct));
        var clean = Hide(body, [.. forms.Select(f => Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(f)))]);
        if (clean != body)
        {
            var content = new ByteArrayContent(Encoding.Latin1.GetBytes(clean));
            foreach (var (name, values) in response.Content.Headers.Where(h => h.Key != "Content-Length"))
                content.Headers.TryAddWithoutValidation(name, values);
            response.Content = content;
        }
        foreach (var headers in new System.Net.Http.Headers.HttpHeaders[] { response.Headers, response.Content.Headers })
            foreach (var (name, values) in headers.ToList())
            {
                var kept = values.Select(v => Hide(v, forms)).ToList();
                if (kept.SequenceEqual(values))
                    continue;
                headers.Remove(name);
                headers.TryAddWithoutValidation(name, kept);
            }
    }

    private static string Hide(string text, List<string> forms) => forms.Aggregate(text, (current, form) => current.Replace(form, Hidden, StringComparison.Ordinal));

    // The secret as an API can write it: as text, in JSON, in a URL, in HTML and in a Basic header
    private static List<string> Forms(string secret)
    {
        var plain = new List<string> { secret, Convert.ToBase64String(Encoding.UTF8.GetBytes(secret)) };
        var credentials = secret.Contains(':') ? secret : Decoded(secret);
        if (credentials?.IndexOf(':') is > 0 and var colon)
            plain.AddRange([credentials, credentials[(colon + 1)..]]);
        return [.. plain.Where(p => p.Length >= ShortestSecret).SelectMany(p => new[]
        {
            p, Json(p, JsonSerializerOptions.Default), Json(p, Relaxed), Json(p, Relaxed).Replace("/", "\\/"),
            Uri.EscapeDataString(p), WebUtility.UrlEncode(p), HttpUtility.UrlEncode(p), HttpUtility.UrlEncode(p).Replace("+", "%20"), WebUtility.HtmlEncode(p)
        }).Distinct().OrderByDescending(f => f.Length)];
    }

    private static string Json(string text, JsonSerializerOptions options) => JsonSerializer.Serialize(text, options)[1..^1];

    private static string? Decoded(string text)
    {
        var bytes = new byte[text.Length];
        return Convert.TryFromBase64String(text, bytes, out var length) ? Encoding.UTF8.GetString(bytes, 0, length) : null;
    }
}
