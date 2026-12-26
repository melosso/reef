using System.Text.Json.Serialization;

namespace Reef.Core.Workflows.Models;

// The saved request of one run
public class TriggerDelivery
{
    // The run
    [JsonIgnore]
    public int Id { get; set; }
    // The first run of this request
    public int DeliveryId { get; set; }
    [JsonIgnore]
    public int WorkflowId { get; set; }
    [JsonIgnore]
    public string NodeId { get; set; } = "";
    public string? DeliveryKey { get; set; }
    // Deliveries with the same value run in order
    public string? OrderKey { get; set; }
    [JsonIgnore]
    public string Payload { get; set; } = "";
    public string BodyHash { get; set; } = "";
    public long Size { get; set; }
    public string Status { get; set; } = TriggerDeliveryStatus.Pending;
    public int Attempts { get; set; }
    public int MaxAttempts { get; set; } = 1;
    public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
}
