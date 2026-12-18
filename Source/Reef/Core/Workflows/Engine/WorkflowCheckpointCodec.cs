using System.Text.Json;
using Reef.Core.Services;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

public class WorkflowCheckpointCodec(EncryptionService encryption)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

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

    public WorkflowCheckpoint Read(string payload)
    {
        var saved = JsonSerializer.Deserialize<WorkflowCheckpoint>(encryption.Decrypt(payload), Json) ?? throw new InvalidDataException("The checkpoint is empty");
        return new WorkflowCheckpoint
        {
            Workflow = saved.Workflow,
            TriggerNodeId = saved.TriggerNodeId,
            Paused = Restore(saved.Paused),
            Pending = [.. saved.Pending.Select(Restore)],
            Waiting = [.. saved.Waiting.Select(Restore)],
            Latest = saved.Latest.ToDictionary(n => n.Key, n => Restore(n.Value)),
            Passes = saved.Passes,
            States = saved.States.ToDictionary(s => s.Key, s => s.Value.ToDictionary(v => v.Key, v => Rows(v.Value))),
            Files = saved.Files
        };
    }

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

    private static CheckpointStep Restore(CheckpointStep step) => step with { Inputs = Restore(step.Inputs) };

    private static Dictionary<string, WorkflowItems> Restore(Dictionary<string, WorkflowItems> ports) =>
        ports.ToDictionary(p => p.Key, p => new WorkflowItems
        {
            Columns = p.Value.Columns,
            Items = [.. p.Value.Items.Select(row => row.ToDictionary(c => c.Key, c => c.Value is JsonElement e ? JsonItems.Value(e) : c.Value))],
            Files = p.Value.Files,
            Split = p.Value.Split
        });

    // shortcut: state values come back as row lists, the only kind a step keeps today, extend when a step keeps other values
    private static object Rows(object value) => value is JsonElement { ValueKind: JsonValueKind.Array } e
        ? e.EnumerateArray().Select(r => (Dictionary<string, object?>)JsonItems.Value(r)!).ToList()
        : value;
}
