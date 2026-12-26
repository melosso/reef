using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Triggers;

public static class TriggerRequestViewer
{
    private const int MaxText = 64 * 1024;
    private static readonly UTF8Encoding Strict = new(false, throwOnInvalidBytes: true);
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static TriggerRequestView View(TriggerDelivery delivery, TriggerRequest request, HiddenFields hidden, bool hasHidden)
    {
        var (format, text) = Read(request, hidden);
        var cut = text?.Length > MaxText;
        return new(delivery.ReceivedAt, request.ContentType, delivery.Size, request.Headers, request.Query, format, cut ? text![..MaxText] : text, cut, hasHidden, delivery.Attempts);
    }

    private static (string Format, string? Text) Read(TriggerRequest request, HiddenFields hidden)
    {
        if (request.Body.Length == 0)
            return ("Empty", null);
        string text;
        try
        {
            text = Strict.GetString(request.Body);
        }
        catch (DecoderFallbackException)
        {
            return ("Binary", null);
        }
        if (text.Contains('\0'))
            return ("Binary", null);
        try
        {
            using var json = JsonDocument.Parse(text);
            return ("Json", JsonSerializer.Serialize(hidden.Any ? hidden.Apply(JsonItems.Value(json.RootElement), "") : json.RootElement, Indented));
        }
        catch (JsonException)
        {
        }
        if (!hidden.Any)
            return ("Text", text);
        // Fields inside other formats cannot be masked one by one
        return request.ContentType?.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) == true
            ? ("Json", JsonSerializer.Serialize(hidden.Apply(WebhookForms.Rows(QueryHelpers.ParseQuery(text)).Items.FirstOrDefault() ?? []), Indented))
            : ("Hidden", null);
    }
}
