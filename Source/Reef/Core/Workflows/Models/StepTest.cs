namespace Reef.Core.Workflows.Models;

// Before holds the earlier steps that ran for this test
public record StepTest(NodeResult Result, IReadOnlyDictionary<string, NodeResult> Before);
