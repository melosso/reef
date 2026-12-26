namespace Reef.Core.Workflows.Models;

public sealed record QueueStatus(string State, string? Error = null, int Waiting = 0, int Failed = 0)
{
    public const string Off = "Off";
    public const string Connecting = "Connecting";
    public const string Listening = "Listening";
    public const string Retrying = "Retrying";
}
