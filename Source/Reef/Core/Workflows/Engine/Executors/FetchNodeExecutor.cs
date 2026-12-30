using Reef.Core.Models;
using Reef.Core.Nodes;
using Reef.Core.Secrets;
using Reef.Core.Sources;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;
using Reef.Helpers;

namespace Reef.Core.Workflows.Engine.Executors;

public class FetchNodeExecutor(DestinationSourceAdapter sourceAdapter, SecretService secrets, ConnectionSecrets connections) : INodeExecutor
{
    public IReadOnlyCollection<string> Types { get; } = ["fetch"];

    public async Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var config = context.Config;
        var secret = NodeConfig.Text(config, "From") == "Http" && NodeConfig.Text(config, "Settings.authType") == WorkflowNodeCatalog.SavedSecret
            ? await secrets.RevealAsync(NodeConfig.Id(config, "SecretId"), ct) ?? throw new NodeExecutionException("Secret not found")
            : null;
        if (NodeConfig.Text(config, "From") == ConnectionSecrets.AzureBlob && NodeConfig.Text(config, WorkflowSecrets.AzureConnection) is { Length: > 0 } settings)
        {
            config = config.DeepClone().AsObject();
            ConfigPath.Set(config, WorkflowSecrets.AzureConnection, connections.Open(ConnectionSecrets.AzureBlob, settings));
        }
        var profile = await sourceAdapter.ResolveSourceConfigAsync(new ImportSourceOptions
        {
            Name = context.Workflow.Name,
            SourceType = NodeConfig.Text(config, "From"),
            SourceConfig = config["Settings"]?.ToJsonString(),
            SourceFilePath = NodeConfig.Text(config, "Path"),
            SourceFilePattern = NodeConfig.Text(config, "Pattern") is { Length: > 0 } pattern ? pattern : null,
            SourceFileSelection = NodeConfig.Text(config, "Pick") is { Length: > 0 } pick ? pick : "Latest",
            ArchiveAfterImport = NodeConfig.Flag(config, "Archive"),
            ArchivePath = NodeConfig.Text(config, "ArchiveFolder"),
            HttpMethod = NodeConfig.Text(config, "Method") is { Length: > 0 } method ? method : "GET",
            HttpBodyTemplate = NodeConfig.Text(config, "Body"),
            HttpPaginationEnabled = NodeConfig.Text(config, "Pagination.Type").Length > 0,
            HttpPaginationConfig = NodeConfig.Text(config, "Pagination") is { Length: > 0 } pagination ? pagination : null,
            HttpDataRootPath = NodeConfig.Text(config, "RecordsPath"),
            HttpNeverError = NodeConfig.Flag(config, "NeverError"),
            HttpSecret = secret
        }, ct);
        var source = ImportSourceFactory.Create(profile.SourceType);

        var files = new List<WorkflowFile>();
        var fetchedIds = new List<string>();
        ImportSourceFile? http = null;
        var folder = Directory.CreateDirectory(Path.Combine(context.WorkFolder, context.Node.Id, context.Scope.ItemIndex.ToString())).FullName;
        foreach (var fetched in await source.FetchAsync(profile, ct))
        {
            await using var content = fetched.Content;
            var name = FileName(fetched);
            var path = SafePath.Combine(folder, $"{files.Count}_{name}");
            await using (var target = File.Create(path))
                await content.CopyToAsync(target, ct);
            fetchedIds.Add(fetched.Identifier);
            http = fetched;
            files.Add(new WorkflowFile(path, name, fetched.ContentType ?? "application/octet-stream", new FileInfo(path).Length));
        }

        var output = profile.SourceType == "Http" && files.Count == 1
            ? await ResponseItems.ReadAsync(files[0], http!, NodeConfig.Text(config, "Response"), NodeConfig.Flag(config, "FullResponse"), ct)
            : new WorkflowItems { Files = files };
        return new NodeResult
        {
            Outputs = { [WorkflowPorts.Main] = output },
            Warning = http?.Warning,
            OnRunSuccess = profile.ArchiveAfterImport ? () => ArchiveAsync(source, profile, fetchedIds) : null
        };
    }

    // File name is the last url path segment
    private static string FileName(ImportSourceFile fetched)
    {
        var web = Uri.TryCreate(fetched.Identifier, UriKind.Absolute, out var uri) && uri.Scheme.StartsWith("http");
        var name = Path.GetFileName((web ? uri!.AbsolutePath : fetched.Identifier).TrimEnd('/', '\\'));
        if (name.Length == 0)
            name = web ? "response" : $"{Guid.NewGuid():N}.dat";
        return Path.HasExtension(name) || fetched.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) != true ? name : $"{name}.json";
    }

    private static async Task ArchiveAsync(IImportSource source, ImportSourceOptions profile, List<string> identifiers)
    {
        foreach (var identifier in identifiers)
            await source.ArchiveAsync(profile, identifier);
    }
}
