namespace Reef.Core.Workflows.Models;

public static class TriggerDeliveryStatus
{
    public const string Pending = "Pending";
    public const string Running = "Running";
    public const string Done = "Done";
    public const string Failed = "Failed";
    // Failed, and a later run took over
    public const string Retried = "Retried";
}
