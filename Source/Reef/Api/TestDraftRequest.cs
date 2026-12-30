using System.Text.Json;
using Reef.Core.Workflows.Models;

namespace Reef.Api;

// Results holds the known output rows per step and port, Changed the steps edited since their result
public sealed record TestDraftRequest(WorkflowDocument? Workflow, JsonElement? Rows, Dictionary<string, Dictionary<string, JsonElement>>? Results = null, string[]? Changed = null);
