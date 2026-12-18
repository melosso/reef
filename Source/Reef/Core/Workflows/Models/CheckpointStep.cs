namespace Reef.Core.Workflows.Models;

public record CheckpointStep(string NodeId, Dictionary<string, WorkflowItems> Inputs);
