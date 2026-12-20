using Reef.Core.Workflows.Models;

namespace Reef.Legacy.Models;

internal sealed record LegacyWorkflowDraft(WorkflowConversion Conversion, IReadOnlyDictionary<string, string> WebhookHashes);
