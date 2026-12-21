namespace Reef.Api;

public class MfaVerifyRequest
{
    public required string MfaSessionId { get; set; }
    public required string Code { get; set; }
}
