namespace Reef.Core.Models;

internal sealed record MfaPendingSession(
    string Username,
    DateTime Expires,
    string Method,
    string? EmailOtp,
    string ClientFingerprint,
    bool RememberMe);
