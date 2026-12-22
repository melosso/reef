using System.Text.Json;
using Reef.Core.Workflows.Models;

namespace Reef.Api;

public sealed record TestDraftRequest(WorkflowDocument? Workflow, JsonElement? Rows);
