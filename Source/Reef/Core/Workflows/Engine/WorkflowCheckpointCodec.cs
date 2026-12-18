using System.Text.Json;
using Reef.Core.Services;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

public class WorkflowCheckpointCodec(EncryptionService encryption)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new CheckpointValueConverter() } };

    public string Pack(WorkflowRunState state, PendingNode paused, string workFolder) => encryption.Encrypt(JsonSerializer.Serialize(new WorkflowCheckpoint
    {
        Workflow = state.Workflow,
        TriggerNodeId = state.TriggerNodeId,
        Paused = Step(paused),
        Pending = [.. state.Pending.Select(Step)],
        Waiting = [.. state.Waiting.Select(Step)],
        Latest = state.Latest,
        Passes = state.Passes,
        States = state.States,
        Files = Directory.EnumerateFiles(workFolder, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(workFolder, f), File.ReadAllBytes)
    }, Json));

    public WorkflowCheckpoint Read(string payload) =>
        JsonSerializer.Deserialize<WorkflowCheckpoint>(encryption.Decrypt(payload), Json) ?? throw new InvalidDataException("The checkpoint is empty");

    public static void WriteFiles(WorkflowCheckpoint saved, string workFolder)
    {
        foreach (var (name, bytes) in saved.Files)
        {
            var path = Path.GetFullPath(Path.Combine(workFolder, name));
            if (!path.StartsWith(Path.GetFullPath(workFolder) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidDataException($"Checkpoint file {name} points outside the run folder");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
    }

    private static CheckpointStep Step(PendingNode node) => new(node.Node.Id, node.Inputs);
}
