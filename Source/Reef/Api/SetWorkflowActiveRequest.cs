namespace Reef.Api;

public class SetWorkflowActiveRequest
{
    public int? Version { get; set; }
    public required bool Active { get; set; }
}
