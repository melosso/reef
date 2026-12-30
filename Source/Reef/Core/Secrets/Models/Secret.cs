namespace Reef.Core.Secrets.Models;

public class Secret
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = SecretTypes.Bearer;
    // Encrypted at rest, empty in every API response
    public string Value { get; set; } = "";
    // Request only, stored inside Value
    public string? Passphrase { get; set; }
    public string Host { get; set; } = "";
    public bool ForModels => Agents.ModelProviders.Find(Host).Known;
    public string? KeyName { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
