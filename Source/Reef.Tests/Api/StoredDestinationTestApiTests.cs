using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Reef.Tests.Templates;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class StoredDestinationTestApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<string> CreateAsync(HttpClient client, string type, string config)
    {
        var created = await client.PostAsJsonAsync("/api/destinations",
            new { name = $"Stored {Guid.NewGuid():N}", type, configurationJson = config, isActive = true }, _ct);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
    }

    private async Task<(HttpStatusCode Status, string Body)> TestAsync(HttpClient client, string type, string config, string? id)
    {
        using var test = await client.PostAsJsonAsync("/api/destinations/test", new { type, configurationJson = config, destinationId = id }, _ct);
        return (test.StatusCode, await test.Content.ReadAsStringAsync(_ct));
    }

    private async Task<string> MaskedAsync(HttpClient client, string id) =>
        (await client.GetFromJsonAsync<JsonObject>($"/api/destinations/{id}", _ct))!["configurationJson"]!.GetValue<string>();

    [Fact(DisplayName = "Testing a saved mail server signs in with the stored password and sends no message")]
    public async Task SavedMailServer()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var commands = AcceptMailClientAsync(listener);
        var admin = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(admin, "Email", JsonSerializer.Serialize(new
        {
            EmailProvider = "SMTP", SmtpServer = "127.0.0.1", SmtpPort = ((IPEndPoint)listener.LocalEndpoint).Port, SecurityMode = "None",
            AuthType = "Basic", SmtpUsername = "mailer", SmtpPassword = "stored-pass", FromAddress = "reef@example.com", TimeoutSeconds = 5
        }));

        var (status, body) = await TestAsync(admin, "Email", await MaskedAsync(admin, id), id);

        status.Should().Be(HttpStatusCode.OK, body);
        var received = await commands.WaitAsync(TimeSpan.FromSeconds(10), _ct);
        received.Should().Contain("AUTH PLAIN " + Convert.ToBase64String(Encoding.UTF8.GetBytes("\0mailer\0stored-pass")));
        received.Should().NotContain(c => c.StartsWith("MAIL") || c.StartsWith("RCPT") || c.StartsWith("DATA"));
    }

    [Fact(DisplayName = "Testing a saved web hook sends the stored credentials, also to another path on the same host")]
    public async Task SavedWebHook()
    {
        string? token = null;
        using var server = new MockHttpServer();
        server.Handle = (request, _) => { token = request.Headers["Authorization"]; return "ok"; };
        var admin = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(admin, "Http", JsonSerializer.Serialize(new { Url = server.BaseUrl + "collect", AuthType = "bearer", AuthToken = "stored-token" }));
        var form = JsonNode.Parse(await MaskedAsync(admin, id))!;
        form["Url"] = server.BaseUrl + "collect/orders";

        var (status, body) = await TestAsync(admin, "Http", form.ToJsonString(), id);

        status.Should().Be(HttpStatusCode.OK, body);
        token.Should().Be("Bearer stored-token");
    }

    [Theory(DisplayName = "Stored credentials never go to a changed address")]
    [InlineData("Http", """{"Url":"https://a.example/x","AuthType":"bearer","AuthToken":"s"}""", "Url", "https://b.example/x")]
    [InlineData("Ftp", """{"Host":"a.example","Port":21,"Username":"u","Password":"s"}""", "Host", "b.example")]
    [InlineData("Sftp", """{"Host":"a.example","Port":22,"Username":"u","Password":"s"}""", "Port", 2222)]
    [InlineData("S3", """{"BucketName":"b","Region":"eu-west-1","AccessKey":"a","SecretKey":"s"}""", "ServiceUrl", "https://b.example")]
    [InlineData("NetworkShare", """{"BasePath":"\\\\a\\share","Username":"u","Password":"s"}""", "BasePath", "\\\\b\\share")]
    [InlineData("Email", """{"EmailProvider":"Smtp","SmtpServer":"a.example","SmtpUsername":"u","SmtpPassword":"s"}""", "SmtpServer", "b.example")]
    [InlineData("Email", """{"EmailProvider":"Smtp","AuthType":"OAuth2","SmtpServer":"a.example","OauthTokenEndpoint":"https://a.example/t","OauthClientSecret":"s"}""", "OauthTokenEndpoint", "https://b.example/t")]
    [InlineData("Email", """{"EmailProvider":"Resend","ResendApiKey":"s"}""", "ResendApiUrl", "https://b.example")]
    public async Task ChangedAddress(string type, string config, string field, object value)
    {
        var admin = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(admin, type, config);
        var form = JsonNode.Parse(await MaskedAsync(admin, id))!;
        form[field] = JsonSerializer.SerializeToNode(value);

        var (status, body) = await TestAsync(admin, type, form.ToJsonString(), id);

        status.Should().Be(HttpStatusCode.BadRequest);
        body.Should().Contain("Enter the credentials again");
    }

    [Fact(DisplayName = "A hidden credential without a saved destination is never sent as a placeholder")]
    public async Task PlaceholderWithoutDestination()
    {
        var admin = await factory.CreateAdminClientAsync();

        var (status, body) = await TestAsync(admin, "Email", """{"EmailProvider":"Resend","ResendApiKey":"[SECRET]"}""", null);

        status.Should().Be(HttpStatusCode.BadRequest);
        body.Should().Contain("Enter the credentials again");
    }

    private async Task<List<string>> AcceptMailClientAsync(TcpListener listener)
    {
        var commands = new List<string>();
        using var client = await listener.AcceptTcpClientAsync(_ct);
        using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
        await using var writer = new StreamWriter(client.GetStream(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 test");
        while (await reader.ReadLineAsync(_ct) is { } line)
        {
            commands.Add(line);
            if (line.StartsWith("EHLO")) await writer.WriteLineAsync("250-test\r\n250 AUTH PLAIN");
            else if (line.StartsWith("AUTH")) await writer.WriteLineAsync("235 ok");
            else if (line == "QUIT") { await writer.WriteLineAsync("221 bye"); break; }
            else await writer.WriteLineAsync("250 ok");
        }
        return commands;
    }
}
