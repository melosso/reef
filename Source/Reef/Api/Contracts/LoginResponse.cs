namespace Reef.Api;

public class LoginResponse
{
    public required string Token { get; set; }
    public required string Username { get; set; }
    public required string Role { get; set; }
    public string? DisplayName { get; set; }
    public DateTime ExpiresAt { get; set; }
}
