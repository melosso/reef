using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class TriggerNodeExecutor : INodeExecutor
{
    public IReadOnlyCollection<string> Types { get; } = ["manual", "schedule", "webhook", "queue"];

    public Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        if (context.Input.Files.Count == 0)
            return Task.FromResult(NodeResult.Main(context.Input));
        // Uploads move into the run folder, so an approval keeps them
        var folder = Directory.CreateDirectory(Path.Combine(context.WorkFolder, context.Node.Id)).FullName;
        var files = context.Input.Files.Select((file, i) =>
        {
            var path = Path.Combine(folder, $"{i}{Path.GetExtension(file.Path)}");
            File.Copy(file.Path, path);
            return file with { Path = path };
        }).ToList();
        return Task.FromResult(NodeResult.Main(context.Input.WithFiles(files)));
    }
}
