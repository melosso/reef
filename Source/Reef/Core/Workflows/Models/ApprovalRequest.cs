namespace Reef.Core.Workflows.Models;

public record ApprovalRequest
{
    public string Title { get; init; } = "";
    public string? Message { get; init; }
    public string ApproveLabel { get; init; } = "Approve";
    public string RejectLabel { get; init; } = "Reject";
    public bool AllowReject { get; init; } = true;
    public bool HideRows { get; init; }
    public List<string> ApproverRoles { get; init; } = [];
}
