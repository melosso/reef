using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Secrets;
using Reef.Core.Secrets.Models;
using Reef.Core.Ssh;
using Reef.Tests.Templates;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public sealed partial class SshStepApiTests(ReefApiFactory factory)
{
    private const string Password = "Reef-Test-123";
    private static readonly string? Server = Environment.GetEnvironmentVariable("SSH_TEST_SERVER");
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact(DisplayName = "A command returns its output and exit code per row")]
    public async Task RunsCommandPerRow()
    {
        var run = await RunAsync(Ssh(new() { ["Command"] = "echo \"{{ json.name }}\"; echo oops >&2; pwd; exit {{ json.code }}", ["Directory"] = "/tmp", ["RunPerRow"] = true }),
            before: Code("return [{ name: 'a b', code: 0 }, { name: 'c', code: 3 }]"),
            after: Node("read", "set", new() { ["Fields"] = new JsonArray(new JsonObject { ["name"] = "name", ["value"] = "{{ node.rows.item.name }}" }) }));

        Rows(run, "read").Select(r => r!.ToJsonString()).Should().Equal(
            """{"stdout":"a b\n/tmp","stderr":"oops","exitCode":0,"signal":null,"name":"a b"}""",
            """{"stdout":"c\n/tmp","stderr":"oops","exitCode":3,"signal":null,"name":"c"}""");
    }

    [Theory(DisplayName = "A row value cannot add a command")]
    [InlineData("echo {{ json.v }}")]
    [InlineData("echo \"{{ json.v }}\"")]
    [InlineData("echo '{{ json.v }}'")]
    public async Task ValuesAreEscaped(string command)
    {
        const string value = "x'; echo hacked; \"$(id)\" `id`  $HOME";
        var run = await RunAsync(Ssh(new() { ["Command"] = command }), before: Code($"return [{{ v: {System.Text.Json.JsonSerializer.Serialize(value)} }}]"));
        Rows(run, "ssh").Single()!["stdout"]!.GetValue<string>().Should().Be(value);
    }

    [Fact(DisplayName = "A command that waits for input or has too much output fails")]
    public async Task LimitsApply()
    {
        (await RunAsync(Ssh(new() { ["Command"] = "cat", ["TimeoutSeconds"] = 2 })))["errorMessage"]!.GetValue<string>().Should().Contain("Timeout after 2 s");
        (await RunAsync(Ssh(new() { ["Command"] = "yes" })))["errorMessage"]!.GetValue<string>().Should().Contain("The output exceeds 10 MB");
    }

    [Fact(DisplayName = "Files are uploaded and downloaded and stay with the rows")]
    public async Task TransfersFiles()
    {
        using var source = new MockHttpServer();
        source.Handle = (_, _) => "id\n7";
        var fetch = Node("rows", "fetch", new() { ["From"] = "Http", ["Response"] = "File", ["Settings"] = new JsonObject { ["url"] = source.BaseUrl + "orders.csv" } });
        var name = $"up {Guid.NewGuid():N}.csv";
        var uploaded = await RunAsync(Ssh(new() { ["Operation"] = "Upload", ["TargetDirectory"] = "~/", ["FileName"] = $"../../{name}" }), before: fetch, after: Node("read", "parse", new() { ["Format"] = "CSV" }));
        Rows(uploaded, "read").Single()!["id"]!.ToString().Should().Be("7", uploaded.ToJsonString());

        var downloaded = await RunAsync(Ssh(new() { ["Operation"] = "Download", ["RemotePath"] = $"~/{name}", ["FileName"] = "copy.csv" }), after: Node("read", "parse", new() { ["Format"] = "CSV" }));
        Rows(downloaded, "read").Single()!["id"]!.ToString().Should().Be("7", downloaded.ToJsonString());
        NodeRun(downloaded, "ssh")!.ToJsonString().Should().Contain("copy.csv");

        (await RunAsync(Ssh(new() { ["Operation"] = "Upload", ["TargetDirectory"] = "/tmp" })))["errorMessage"]!.GetValue<string>().Should().Contain("The input has no files");
        (await RunAsync(Ssh(new() { ["Operation"] = "Download", ["RemotePath"] = "~root/x" })))["errorMessage"]!.GetValue<string>().Should().Contain("Use ~/ for the home directory");
    }

    [Fact(DisplayName = "An SFTP destination replaces the file of the previous run")]
    public async Task SftpDestinationReplacesFile()
    {
        RequireServer();
        var client = await factory.CreateAdminClientAsync();
        var address = Server!.Split(':');
        var folder = $"/tmp/{Guid.NewGuid():N}";
        var config = new JsonObject { ["Host"] = address[0], ["Port"] = address.Length > 1 ? int.Parse(address[1]) : 22, ["Username"] = "reef", ["Password"] = Password, ["RemotePath"] = folder };
        var destination = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/destinations",
            new { name = $"Sftp {Guid.NewGuid():N}", type = "Sftp", configurationJson = config.ToJsonString(), isActive = true }, _ct));

        foreach (var value in new[] { "first", "second" })
        {
            var workflow = await CreateChainAsync(client, Code($"return [{{ v: '{value}' }}]"),
                Node("upload", "destination", new() { ["DestinationId"] = destination, ["Format"] = "JSON", ["FileName"] = "status.json" }));
            var run = await TestWorkflows.RunAsync(client, workflow);
            run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        }

        var read = await RunAsync(Ssh(new() { ["Command"] = $"cd {folder} && find . -type f && cat status.json" }));
        Rows(read, "ssh").Single()!["stdout"]!.GetValue<string>().Should().StartWith("./status.json\n").And.Contain("second").And.NotContain("first");
    }

    [Theory(DisplayName = "A private key signs in, also from a single line")]
    [InlineData(null, false)]
    [InlineData("pass phrase", false)]
    [InlineData(null, true)]
    public async Task PrivateKeySignsIn(string? passphrase, bool singleLine)
    {
        using var rsa = RSA.Create(2048);
        await RunAsync(Ssh(new() { ["Command"] = $"mkdir -p ~/.ssh && chmod 700 ~/.ssh && echo '{PublicKey(rsa)}' >> ~/.ssh/authorized_keys && chmod 600 ~/.ssh/authorized_keys" }));
        var pem = passphrase is null ? rsa.ExportRSAPrivateKeyPem()
            : rsa.ExportEncryptedPkcs8PrivateKeyPem(passphrase, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000));
        var client = await factory.CreateAdminClientAsync();
        var id = await SecretAsync(client, "SshKey", singleLine ? pem.ReplaceLineEndings(" ") : pem, passphrase);

        var test = await (await client.PostAsync($"/api/secrets/{id}/test", null, _ct)).Content.ReadFromJsonAsync<JsonObject>(_ct);
        test!["success"]!.GetValue<bool>().Should().BeTrue(test.ToJsonString());
    }

    [Fact(DisplayName = "A changed host key is refused until the value is entered again")]
    public async Task ChangedHostKeyIsRefused()
    {
        RequireServer();
        var client = await factory.CreateAdminClientAsync();
        var id = await SecretAsync(client, "SshPassword", Password);
        using var scope = factory.Services.CreateScope();
        var secrets = scope.ServiceProvider.GetRequiredService<SecretService>();
        var internalId = (await secrets.ListAsync(_ct)).MaxBy(s => s.Id)!.Id;
        await secrets.SaveHostKeyAsync((await secrets.RevealSshAsync(internalId, _ct))!, "other", _ct);

        (await TestAsync(client, id))["message"]!.GetValue<string>().Should().Contain("The host key of").And.Contain("changed");
        (await client.PutAsJsonAsync($"/api/secrets/{id}", Body("SshPassword", Password), _ct)).EnsureSuccessStatusCode();
        (await TestAsync(client, id))["success"]!.GetValue<bool>().Should().BeTrue();
        (await secrets.RevealSshAsync(internalId, _ct))!.Credential.HostKey.Should().NotBeNullOrEmpty();
        (await client.GetStringAsync($"/api/secrets/{id}", _ct)).Should().NotContain(Password);
    }

    [Fact(DisplayName = "Only administrators change what an SSH step does")]
    public async Task UsersCannotChangeSshSteps()
    {
        var admin = await factory.CreateAdminClientAsync();
        var user = await UserAsync(admin);
        var step = Ssh(new() { ["Command"] = "uptime", ["SecretId"] = await SecretAsync(admin, "SshPassword", Password, host: "server.example.com") });
        (await user.PostAsJsonAsync("/api/workflows", Document(step), _ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var created = await admin.PostAsJsonAsync("/api/workflows", Document(step), _ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(_ct));
        var saved = (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!;
        saved["name"] = $"Renamed {Guid.NewGuid():N}";
        var renamed = await user.PutAsJsonAsync($"/api/workflows/{saved["id"]}", saved, _ct);
        renamed.StatusCode.Should().Be(HttpStatusCode.OK, await renamed.Content.ReadAsStringAsync(_ct));
        saved = (await renamed.Content.ReadFromJsonAsync<JsonObject>(_ct))!;
        saved["nodes"]!.AsArray().Single(n => n!["id"]!.GetValue<string>() == "ssh")!["config"]!["Command"] = "reboot";
        (await user.PutAsJsonAsync($"/api/workflows/{saved["id"]}", saved, _ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory(DisplayName = "An incomplete SSH secret is invalid")]
    [InlineData("SshPassword", "x", "", "server", "KeyName")]
    [InlineData("SshPassword", "x", "me", "https://server/x", "Host")]
    [InlineData("SshKey", "not a key", "me", "server", "Value")]
    public async Task InvalidSecrets(string type, string value, string user, string host, string field)
    {
        var client = await factory.CreateAdminClientAsync();
        var created = await client.PostAsJsonAsync("/api/secrets", Body(type, value, null, host, user), _ct);
        created.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["errors"]!.AsArray().Select(e => e!["field"]!.GetValue<string>()).Should().Equal(field);
    }

    [Theory]
    [InlineData("ping {{x}}", "192.0.2.1", "ping 192.0.2.1")]
    [InlineData("ping {{x}}", "-f", "reef_1='-f'\nping \"${reef_1}\"")]
    [InlineData("a \"b\\\" {{x}}\"", "1 2", "reef_1='1 2'\na \"b\\\" ${reef_1}\"")]
    [InlineData("a 'b' '{{x}}'", "it's", "reef_1='it'\\''s'\na 'b' ''\"${reef_1}\"''")]
    public void Bind_Value_IsPlainTextOrVariable(string command, string value, string expected) =>
        ShellText.Bind(command, Block(), _ => value).Should().Be(expected);

    [GeneratedRegex(@"\{\{(.+?)\}\}")]
    private static partial Regex Block();

    private static void RequireServer()
    {
        if (Server is null)
            Assert.Skip("No SSH test server");
    }

    private static JsonObject Ssh(JsonObject config)
    {
        config["Operation"] ??= "Command";
        return Node("ssh", "ssh", config);
    }

    private static JsonObject Code(string code) => Node("rows", "code", new() { ["Code"] = code });

    private static JsonObject Body(string type, string value, string? passphrase = null, string? host = null, string user = "reef") => new()
    {
        ["name"] = $"Ssh {Guid.NewGuid():N}", ["type"] = type, ["value"] = value, ["passphrase"] = passphrase, ["host"] = host ?? Server, ["keyName"] = user
    };

    private async Task<string> SecretAsync(HttpClient client, string type, string value, string? passphrase = null, string? host = null) =>
        await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/secrets", Body(type, value, passphrase, host), _ct));

    private async Task<JsonObject> TestAsync(HttpClient client, string id) =>
        (await (await client.PostAsync($"/api/secrets/{id}/test", null, _ct)).Content.ReadFromJsonAsync<JsonObject>(_ct))!;

    private static JsonObject Document(JsonObject step, JsonObject? before = null, JsonObject? after = null)
    {
        JsonObject[] nodes = [Node("start", "manual"), .. new[] { before, step, after }.OfType<JsonObject>().Select(n => n.DeepClone().AsObject())];
        var edges = nodes.Zip(nodes.Skip(1), (a, b) => (JsonNode)Edge(a["id"]!.GetValue<string>(), b["id"]!.GetValue<string>())).ToArray();
        return new() { ["name"] = $"Ssh {Guid.NewGuid():N}", ["nodes"] = new JsonArray(nodes), ["edges"] = new JsonArray(edges) };
    }

    private async Task<JsonObject> RunAsync(JsonObject step, JsonObject? before = null, JsonObject? after = null)
    {
        RequireServer();
        var client = await factory.CreateAdminClientAsync();
        step["config"]!["SecretId"] = await SecretAsync(client, "SshPassword", Password);
        var created = await client.PostAsJsonAsync("/api/workflows", Document(step, before, after), _ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(_ct));
        return await TestWorkflows.RunAsync(client, (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>());
    }

    private async Task<HttpClient> UserAsync(HttpClient admin)
    {
        var name = $"user{Guid.NewGuid():N}"[..16];
        (await admin.PostAsJsonAsync("/api/admin/users", new { username = name, password = "Secret-Pass-123", role = "User" }, _ct)).EnsureSuccessStatusCode();
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { username = name, password = "Secret-Pass-123" }, _ct);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<JsonObject>(_ct))!["token"]!.GetValue<string>());
        return client;
    }

    private static string PublicKey(RSA rsa)
    {
        var key = rsa.ExportParameters(false);
        byte[] Part(byte[] value) => [.. BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(value.Length)), .. value];
        return $"ssh-rsa {Convert.ToBase64String([.. Part(Encoding.ASCII.GetBytes("ssh-rsa")), .. Part(key.Exponent!), .. Part([0, .. key.Modulus!])])}";
    }

    private static JsonArray Rows(JsonObject run, string node) =>
        JsonNode.Parse(NodeRun(run, node)?["outputSampleJson"]?.GetValue<string>() ?? throw new InvalidOperationException(run.ToJsonString()))!["main"]!["items"]!.AsArray();
}
