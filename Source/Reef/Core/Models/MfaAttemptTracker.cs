namespace Reef.Core.Models;

internal sealed record MfaAttemptTracker(
    int Count,
    DateTime FirstAttempt,
    HashSet<string> AttemptedCodes);
