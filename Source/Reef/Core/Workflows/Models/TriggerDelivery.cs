namespace Reef.Core.Workflows.Models;

public class TriggerDelivery
{
    public int Id { get; set; }
    public int WorkflowId { get; set; }
    public string NodeId { get; set; } = "";
    public string? DeliveryKey { get; set; }
    // Deliveries with the same value run in order
    public string? OrderKey { get; set; }
    public string Payload { get; set; } = "";
    public string BodyHash { get; set; } = "";
    public long Size { get; set; }
    public string Status { get; set; } = TriggerDeliveryStatus.Pending;
    public int Attempts { get; set; }
    public int MaxAttempts { get; set; } = 1;
    public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;
    public string? ErrorMessage { get; set; }
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
}
