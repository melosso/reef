using System.Text.Json.Nodes;
using Reef.Core.Nodes;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

// Workflows saved before the pagination fields carry a Paginate flag and free JSON
public static class FetchPagination
{
    private const string Key = "Pagination";
    private const string Legacy = "Paginate";
    private static readonly string[] Names = ["Type", "PageParam", "LimitParam", "Limit", "MaxPages", "NextLinkPath", "StopOnEmptyPage"];

    public static void Upgrade(IEnumerable<WorkflowNode> nodes)
    {
        foreach (var config in nodes.Where(n => n.Type == "fetch").Select(n => n.Config).OfType<JsonObject>().Where(c => c.ContainsKey(Legacy) || c[Key] is JsonValue))
        {
            var enabled = !config.ContainsKey(Legacy) || NodeConfig.Flag(config, Legacy);
            var old = ConfigPath.ParseObject(config[Key]);
            config.Remove(Legacy);
            config.Remove(Key);
            if (!enabled || old is null)
                continue;
            var paging = new JsonObject();
            foreach (var (name, value) in old)
                paging[Names.FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name] = value?.DeepClone();
            var type = ConfigPath.ToText(paging["Type"]);
            if (type is "" or "None")
                continue;
            // The old cursor type followed the next link
            if (type == "Cursor")
                paging["Type"] = "Link";
            if (type == "Page")
                paging["StartPage"] ??= 0;
            config[Key] = paging;
        }
    }
}
