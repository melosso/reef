using System.Text;
using MimeKit;
using Reef.Helpers;
using Reef.Core.Ssh;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;
using Renci.SshNet;

namespace Reef.Core.Workflows.Engine.Executors;

public class SshNodeExecutor(SshConnections connections) : INodeExecutor
{
    public const string Command = "Command";
    public const string Upload = "Upload";
    public const string Download = "Download";
    public const int DefaultTimeout = 30;
    private const int MaxOutput = 10 * 1024 * 1024;

    public IReadOnlyCollection<string> Types { get; } = ["ssh"];

    public async Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var timeout = int.TryParse(NodeConfig.Text(context.Config, "TimeoutSeconds"), out var seconds) && seconds > 0 ? seconds : DefaultTimeout;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(timeout));
        try
        {
            return NodeResult.Main(NodeConfig.Text(context.Config, "Operation") switch
            {
                Upload => await UploadAsync(context, limit.Token),
                Download => await DownloadAsync(context, limit.Token),
                _ => await RunAsync(context, limit.Token)
            });
        }
        catch (Exception) when (limit.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new NodeExecutionException($"Timeout after {timeout} s");
        }
    }

    private async Task<WorkflowItems> RunAsync(NodeContext context, CancellationToken ct)
    {
        var text = context.Shell("Command");
        if (NodeConfig.Text(context.Config, "Directory").Trim() is { Length: > 0 } directory)
            text = $"cd {ShellText.Path(directory)} || exit 1\n{text}";
        using var client = await connections.ShellAsync(SecretId(context), ct);
        using var command = client.CreateCommand(text);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var running = command.ExecuteAsync(stop.Token);
        var output = ReadAsync(command.OutputStream, stop);
        var errors = ReadAsync(command.ExtendedOutputStream, stop);
        try
        {
            await running;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new NodeExecutionException($"The output exceeds {MaxOutput / 1024 / 1024} MB");
        }
        var row = new Dictionary<string, object?>
        {
            ["stdout"] = await output, ["stderr"] = await errors, ["exitCode"] = command.ExitStatus is { } code ? (long)code : null, ["signal"] = command.ExitSignal
        };
        context.Origins.Link(row, [.. context.Input.Items]);
        return context.Input.WithRows([row], [new("stdout", "string"), new("stderr", "string"), new("exitCode", "int"), new("signal", "string")]);
    }

    private static async Task<string> ReadAsync(Stream stream, CancellationTokenSource stop)
    {
        using var kept = new MemoryStream();
        var buffer = new byte[32 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, CancellationToken.None)) > 0)
        {
            if (kept.Length + read > MaxOutput)
            {
                await stop.CancelAsync();
                break;
            }
            kept.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(kept.GetBuffer(), 0, (int)kept.Length).TrimEnd('\r', '\n');
    }

    private async Task<WorkflowItems> UploadAsync(NodeContext context, CancellationToken ct)
    {
        var files = context.Input.Files;
        var rename = NodeConfig.Text(context.Config, "FileName").Trim();
        if (files.Count == 0)
            throw new NodeExecutionException("The input has no files");
        if (rename.Length > 0 && files.Count > 1)
            throw new NodeExecutionException($"File name applies to one file and the input has {files.Count} files");
        var folder = ShellText.Remote(NodeConfig.Text(context.Config, "TargetDirectory").Trim());
        using var client = await connections.FilesAsync(SecretId(context), ct);
        foreach (var file in files)
        {
            if (!File.Exists(file.Path))
                throw new NodeExecutionException($"File {file.Name} is not available in this run");
            await using var content = File.OpenRead(file.Path);
            await client.UploadFileAsync(content, $"{folder.TrimEnd('/')}/{Name(rename.Length > 0 ? rename : file.Name)}", ct);
        }
        return context.Input;
    }

    private async Task<WorkflowItems> DownloadAsync(NodeContext context, CancellationToken ct)
    {
        var remote = ShellText.Remote(NodeConfig.Text(context.Config, "RemotePath").Trim());
        var rename = NodeConfig.Text(context.Config, "FileName").Trim();
        var name = Name(rename.Length > 0 ? rename : remote);
        var folder = Directory.CreateDirectory(System.IO.Path.Combine(context.WorkFolder, context.Node.Id, context.Scope.ItemIndex.ToString())).FullName;
        var path = SafePath.Combine(folder, $"{context.Scope.RunIndex}_{name}");
        using var client = await connections.FilesAsync(SecretId(context), ct);
        await using (var target = File.Create(path))
            await client.DownloadFileAsync(remote, target, ct);
        return context.Input.WithFiles([.. context.Input.Files, new(path, name, MimeTypes.GetMimeType(name), new FileInfo(path).Length)]);
    }

    private static int SecretId(NodeContext context) => NodeConfig.Id(context.Config, "SecretId");

    // The last part of a path, so a name cannot select another folder
    private static string Name(string path) => path.Split('/', '\\')[^1].Trim() is { Length: > 0 } name and not "." and not ".."
        ? name
        : throw new NodeExecutionException($"'{path}' has no file name");
}
