namespace Reef.Api;

public class ResendOtpRequest
{
    public required string MfaSessionId { get; set; }
}
