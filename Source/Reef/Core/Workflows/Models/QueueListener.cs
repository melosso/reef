namespace Reef.Core.Workflows.Models;

public sealed record QueueListener(string Settings, CancellationTokenSource Stop)
{
    public QueueStatus Status { get; set; } = new(QueueStatus.Connecting);
    public Task Work { get; set; } = Task.CompletedTask;
}
