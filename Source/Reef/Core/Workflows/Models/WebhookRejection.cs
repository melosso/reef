namespace Reef.Core.Workflows.Models;

public sealed record WebhookRejection(DateTime At, int Status, string Reason);
