using System.Security.Cryptography;
using System.Text;
using Reef.Core.Models;

namespace Reef.Core.Notifications;

/// <summary>Earlier default templates, so startup can replace untouched copies and keep edited ones</summary>
public static class PreviousNotificationTemplates
{
    // when a default in DefaultNotificationTemplates changes, add the hash of the replaced body here
    private static readonly Dictionary<string, PreviousNotificationDefaults> Defaults = new()
    {
        ["ProfileSuccess"] = new(
            ["705557c697e8da05bf7fa4b05777a3b1d3ffbb1383d66dcc43f4ecb2492c8551", "a3013b2798ed7aa1736bb44ccd8a7175e12fef514f7536cc102e6a5451aee2be", "997d4773e5ad00be0d02c544b49ff0ab5a22c2f6ea450a5f8cced1847822fdff"],
            ["[Reef] Profile '{ProfileName}' executed successfully", "[Reef] Profile '{{ ProfileName }}' executed successfully", "[Reef] {{ ProfileName }} ran successfully"],
            ["View Execution"]),
        ["ProfileFailure"] = new(
            ["3b743d4f1adda1a572933bdc5c9f65e6e51af5ad29f5a861296b653479df96ad", "709ea550e6279c8365fcf82bf9d6ce9e45fdaa08a44733685ad0304ea2e05abf", "e9927260937789c4688ef303979b72b9721d9c5ca4c6f3d723da498ef1f7e001", "96fc8864de198e3bd9a8b45daad18d3aca821ed1ec5ee6ee0e8aa0112ec3c584"],
            ["[Reef] Profile '{ProfileName}' execution failed", "[Reef] Profile '{{ ProfileName }}' execution failed", "[Reef] {{ ProfileName }} failed"],
            ["View Execution"]),
        ["JobSuccess"] = new(
            ["30e4f945317a8f1c07c4bf2fbc948f44cf47d4a73d1649072ccd35ac3535c1bb", "e5dde10b3a5413e0284853b35642f2f5bada9f6676a4808584729aa762252885"],
            ["[Reef] Job '{JobName}' completed successfully", "[Reef] Job '{{ JobName }}' completed successfully"],
            ["View Job"]),
        ["JobFailure"] = new(
            ["47b153e220115b9d8cc127f2b7d39bbd439ced3c107346e197216d2fcbd51e90", "51d665396bb8e99f54d96c7115ecafbe1ca1110f74245fd3e3ebd1abf0b0932a"],
            ["[Reef] Job '{JobName}' failed", "[Reef] Job '{{ JobName }}' failed"],
            ["View Job"]),
        ["NewUser"] = new(
            ["114153b2b1bd4c5f1f876cbf8193d9ea90888a6011025db7585735da5c22cd66", "5f39aa037cd5138094e8338d25067d80f9957f789551a33ad8be1a842f79d9c9"],
            ["[Reef] New user created: {Username}", "[Reef] New user created: {{ Username }}"],
            ["View Users"]),
        ["NewApiKey"] = new(
            ["25d92a8a6c2a7db043e9f9957f1ad7e569ce4a7be41db100b826e847164ff259", "7cbfff4e0ec6dbdeeb0437828b0e0dec5d6ecf48b8311ab406d4905f9a972249"],
            ["[Reef] New API key created: {KeyName}", "[Reef] New API key created: {{ KeyName }}"],
            ["Manage API Keys"]),
        ["NewWebhook"] = new(
            ["ae7a41a1bb353e22b354820c55ac9310913796969d55664bfdde60ce6a89bb28", "e2b93346902b92ef32fbb33d6559079712f8b8ba799776a4591b412adec175bc"],
            ["[Reef] New webhook created: {WebhookName}", "[Reef] New webhook created: {{ WebhookName }}"],
            ["Manage Webhooks"]),
        ["NewEmailApproval"] = new(
            ["71107c421597ea3327c0987da298fd89041d17a1026163f833d92a7cf1425a3d", "7861a9c68d16ba44d1c496efa84b7c60e195879bc6da8daad4dc432d48e876fc", "e7970a9dce48fad6d5360df743de188816435ddf67f7239c36376d38526ff547"],
            ["[Reef] {PendingCount} email{Plural} pending approval", "[Reef] {{ PendingCount }} email{{ Plural }} pending approval"],
            ["Review Approvals"]),
        ["DatabaseSizeThreshold"] = new(
            ["bd4ee39b89825187420ba3ac8682f67d945f2a7b27a964b64b9d1d885d2642ab", "c5512f284886e3d3c04132300515bd41c2736b9aac965cfa202662a83ba50083"],
            ["[Reef] Database size critical", "[Reef] Database size critical: {CurrentMb}MB (threshold: {ThresholdMb}MB)"],
            ["View System Status"]),
    };

    public static bool IsPreviousBody(string templateType, string htmlBody) =>
        Defaults.TryGetValue(templateType, out var previous) && previous.BodyHashes.Contains(Hash(htmlBody));

    public static bool IsPreviousSubject(string templateType, string subject) =>
        Defaults.TryGetValue(templateType, out var previous) && previous.Subjects.Contains(subject);

    public static bool IsPreviousCta(string templateType, string? ctaButtonText) =>
        ctaButtonText is null || Defaults.TryGetValue(templateType, out var previous) && previous.CtaButtonTexts.Contains(ctaButtonText);

    public static string Hash(string htmlBody) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(htmlBody.Replace("\r\n", "\n").Trim())));
}
