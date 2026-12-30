using System.Text.RegularExpressions;
using ModelContextProtocol;
using Reef.Core.Agents;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Mcp;

public static partial class McpStepTestGuard
{
    public static void Check(WorkflowDocument workflow, string stepId)
    {
        if (Problem(workflow, stepId) is { } problem)
            throw new McpException(problem);
    }

    public static string? Problem(WorkflowDocument workflow, string stepId)
    {
        var step = workflow.Nodes.FirstOrDefault(n => n.Id == stepId);
        foreach (var tool in step?.Type == WorkflowNodeCatalog.Agent ? AgentTools.Of(workflow, stepId) : [])
        {
            if (Problem(workflow, tool.Id) is { } problem)
                return problem;
        }
        if (step?.Type == "fetch" && NodeConfig.Text(step.Config ?? new(), "Method").Trim().ToUpperInvariant() is not ("" or "GET" or "HEAD"))
            return "Step tests over MCP accept only GET and HEAD requests. Use run_workflow for this step";
        // Native templates rerun the query of an earlier step
        var queries = step?.Type == "template" ? workflow.Nodes.Where(n => n.Type == "query") : workflow.Nodes.Where(n => n == step && n.Type == "query");
        if (queries.Any(n => !IsRead(NodeConfig.Text(n.Config ?? new(), "Query"))))
            return "Step tests over MCP accept only a single SELECT statement without words that change data, such as UPDATE or EXEC. Use run_workflow for this step";
        return null;
    }

    // shortcut: functions that write are not detected, use a read-only database login where that matters
    public static bool IsRead(string sql) => Select().IsMatch(sql) && !Change().IsMatch(sql);

    [GeneratedRegex(@"\A\s*(SELECT|WITH)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Select();

    // SQL Server reads 1DELETE and 1.eDELETE as a number followed by a statement
    [GeneratedRegex(@";\s*\S|((?<![a-z_@#$])|(?<=[0-9.]e))(INSERT|UPDATE|DELETE|MERGE|INTO|EXEC|EXECUTE|CALL|TRUNCATE|DROP|ALTER|CREATE|GRANT|REVOKE|DENY|BACKUP|RESTORE|SHUTDOWN|KILL|DBCC)(?![a-z0-9_])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Change();
}
