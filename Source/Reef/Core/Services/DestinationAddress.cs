using System.Text.Json;
using Reef.Core.Destinations;
using Reef.Core.Models;

namespace Reef.Core.Services;

/// <summary>
/// Tells whether two configurations send their credentials to the same place
/// </summary>
public static class DestinationAddress
{
    public static bool Same(DestinationType type, string configurationJson, string storedJson) =>
        type == DestinationType.Email
            ? SameMail(Parse<EmailDestinationConfiguration>(configurationJson), Parse<EmailDestinationConfiguration>(storedJson))
            : string.Equals(Of(type, Parse<DestinationConfiguration>(configurationJson)), Of(type, Parse<DestinationConfiguration>(storedJson)), StringComparison.OrdinalIgnoreCase);

    private static bool SameMail(EmailDestinationConfiguration config, EmailDestinationConfiguration stored) =>
        string.Equals(OfMail(config.EmailProvider, config), OfMail(config.EmailProvider, stored), StringComparison.OrdinalIgnoreCase);

    private static string OfMail(string? provider, EmailDestinationConfiguration config) => provider?.ToLowerInvariant() switch
    {
        "resend" => ResendEmailProvider.Endpoint(config),
        "sendgrid" or "pickup" => "",
        _ => $"{(string.IsNullOrEmpty(config.SmtpHost) ? config.SmtpServer : config.SmtpHost)}:{config.SmtpPort}|{config.OauthTokenEndpoint}"
    };

    private static string Of(DestinationType type, DestinationConfiguration config) => type switch
    {
        DestinationType.Http or DestinationType.WebDav => Uri.TryCreate(config.Url, UriKind.Absolute, out var url) ? url.GetLeftPart(UriPartial.Authority) : config.Url ?? "",
        DestinationType.Ftp => $"{config.Host}:{config.Port ?? 21}",
        DestinationType.Sftp => $"{config.Host}:{config.Port ?? 22}",
        DestinationType.S3 => config.ServiceUrl ?? "",
        DestinationType.NetworkShare => $"{config.BasePath?.TrimEnd('\\', '/')}|{config.UncPath?.TrimEnd('\\', '/')}",
        _ => ""
    };

    private static T Parse<T>(string json) => JsonSerializer.Deserialize<T>(json) ?? throw new InvalidOperationException("Invalid configuration JSON");
}
