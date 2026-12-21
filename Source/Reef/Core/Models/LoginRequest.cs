namespace Reef.Core.Models;

public sealed class LoginRequest
{
    public required string Username { get; set; }
    public required string Password { get; set; }
    public string? Altcha { get; set; }
    public bool RememberMe { get; set; }
}
