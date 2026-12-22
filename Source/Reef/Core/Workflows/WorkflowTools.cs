using Reef.Core.Nodes.Models;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows;

public sealed class WorkflowTools(IEnumerable<WorkflowTool> tools)
{
    public async Task<WorkflowCatalog> CatalogAsync(CancellationToken ct)
    {
        WorkflowCatalog? catalog = null;
        foreach (var tool in tools)
        {
            if (await tool.AvailableAsync(ct))
                continue;
            catalog ??= WorkflowNodeCatalog.Create();
            var options = catalog.Find(tool.NodeType)!.Fields.Single(f => f.Key == tool.Field).Options!;
            var index = options.FindIndex(o => o.Value == tool.Value);
            options[index] = options[index] with { DisabledReason = tool.Reason };
        }
        return catalog ?? WorkflowNodeCatalog.Catalog;
    }

    public async Task<List<NodeError>> CheckAsync(WorkflowDocument document, CancellationToken ct)
    {
        var errors = new List<NodeError>();
        foreach (var tool in tools)
        {
            foreach (var node in document.Nodes.Where(tool.UsedBy))
            {
                if (await tool.AvailableAsync(ct))
                    break;
                errors.Add(new(tool.Reason, node.Id, tool.Field));
            }
        }
        return errors;
    }
}
