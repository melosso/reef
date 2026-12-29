using System.Text.Json;
using Reef.Core.Services;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

public class WorkflowCheckpointCodec(EncryptionService encryption)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new CheckpointValueConverter() } };

    public string Pack(WorkflowRunState state, PendingNode paused, string workFolder)
    {
        var checkpoint = new WorkflowCheckpoint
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
        };
        checkpoint.Rows = state.Origins.Save(Lists(checkpoint).SelectMany(l => l), state.Failures, [.. state.Reserved, .. state.Reservations]);
        return encryption.Encrypt(JsonSerializer.Serialize(checkpoint, Json));
    }

    public static (RowOrigins Origins, List<FailedRow> Failures) Rows(WorkflowCheckpoint saved) =>
        saved.Rows is { } rows ? RowOrigins.Restore(rows, Lists(saved)) : (new RowOrigins(WorkflowExpressions.ReadsItem(saved.Workflow)), []);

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

    // Packing and reading must visit the lists in the same order
    private static IEnumerable<List<Dictionary<string, object?>>> Lists(WorkflowCheckpoint checkpoint) =>
        new[] { checkpoint.Paused }.Concat(checkpoint.Pending).Concat(checkpoint.Waiting).SelectMany(s => s.Inputs.Values)
            .Concat(checkpoint.Latest.Values.SelectMany(o => o.Values)).Select(i => i.Items)
            .Concat(checkpoint.States.Values.SelectMany(s => s.Values).OfType<List<Dictionary<string, object?>>>());

    private static CheckpointStep Step(PendingNode node) => new(node.Node.Id, node.Inputs);
}
