using System.Data.Common;
using System.Net;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Reef.Tests.Templates;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public sealed class ConnectionPasswordSecretTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<(string Id, string Name)> SecretAsync(HttpClient client, string host, string value, string type = "ConnectionPassword")
    {
        var name = $"Erp; \"main\" = {Guid.NewGuid():N}";
        var response = await client.PostAsJsonAsync("/api/secrets", new { name, type, value, host }, _ct);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(_ct));
        return (await EmailProfiles.IdOfAsync(response), name);
    }

    private Task<HttpResponseMessage> SaveAsync(HttpClient client, string type, string connectionString) =>
        client.PostAsJsonAsync("/api/connections", new { name = $"Db {Guid.NewGuid():N}", type, connectionString, isActive = true, hash = "" }, _ct);

    private async Task<JsonObject> TestAsync(HttpClient client, string type, string connectionString, string? connectionId = null)
    {
        var response = await client.PostAsJsonAsync("/api/connections/test", new { type, connectionString, connectionId }, _ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!;
    }

    [Fact(DisplayName = "A connection reads its password from a secret, also after a rename, and never returns it")]
    public async Task ConnectionUsesTheSecret()
    {
        var client = await factory.CreateAdminClientAsync();
        var (secret, name) = await SecretAsync(client, "example.test", "sample-token");
        var settings = $"Url=https://example.test/app;Table=orders;Token={{{{secret:{name}}}}}";
        var id = await EmailProfiles.IdOfAsync(await SaveAsync(client, "TrailBase", settings));
        var workflow = await CreateChainAsync(client, Node("read", "query", new JsonObject { ["ConnectionId"] = id, ["Query"] = "SELECT * FROM orders" }));

        (await client.PutAsJsonAsync($"/api/secrets/{secret}", new { name = $"Renamed {Guid.NewGuid():N}", type = "ConnectionPassword", value = "", host = "example.test" }, _ct)).EnsureSuccessStatusCode();
        var run = await RunAsync(client, workflow);

        run["status"]!.ToString().Should().Be("Success", run.ToJsonString());
        (await TestAsync(client, "TrailBase", "", id))["success"]!.GetValue<bool>().Should().BeTrue();
        foreach (var path in new[] { "/api/connections", $"/api/connections/{id}", "/api/secrets", $"/api/secrets/{secret}", $"/api/workflows/{workflow}", "/api/admin/audit-logs" })
            (await (await client.GetAsync(path, _ct)).Content.ReadAsStringAsync(_ct)).Should().NotContain("sample-token");
        run.ToJsonString().Should().NotContain("sample-token");

        (await client.DeleteAsync($"/api/secrets/{secret}", _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.DeleteAsync($"/api/workflows/{workflow}", _ct)).EnsureSuccessStatusCode();
        (await client.DeleteAsync($"/api/connections/{id}", _ct)).EnsureSuccessStatusCode();
        (await client.DeleteAsync($"/api/secrets/{secret}", _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory(DisplayName = "A secret is refused outside the password and for a server that is not on its host")]
    [InlineData("SqlServer", "Server=evil.test;User Id=sa;Password=$", "may only be sent to db.test")]
    [InlineData("SqlServer", "Server=db.test;Failover Partner=evil.test;Database=a;User Id=sa;Password=$", "may only be sent to db.test")]
    [InlineData("SqlServer", @"Server=np:\\evil.test\pipe\sql;User Id=sa;Password=$", "may only be sent to db.test")]
    [InlineData("SqlServer", "Server=db.test,1500;User Id=sa;Password=$", "may only be sent to db.test")]
    [InlineData("SqlServer", "Server=db.test,1433;User Id=sa;Password=x;Workstation ID=$", "complete password")]
    [InlineData("SqlServer", "Server=db.test,1433;User Id=sa;Password=a$", "complete password")]
    [InlineData("MySQL", "Server=db.test,evil.test;Port=1433;User=root;Password=$", "may only be sent to db.test")]
    [InlineData("PostgreSQL", "Host=db.test:1433,evil.test:1433;Username=a;Password=$", "may only be sent to db.test")]
    [InlineData("PostgreSQL", "Host=db.test;Port=1433;Username=a;Database=$;Password=x", "complete password")]
    [InlineData("RabbitMQ", "amqp://reef:$@evil.test:1433/", "may only be sent to db.test")]
    [InlineData("RabbitMQ", "amqp://reef:x@db.test:1433/$", "complete password")]
    [InlineData("Kafka", "Servers=db.test:1433,evil.test:1433;Username=a;Password=$", "may only be sent to db.test")]
    [InlineData("TrailBase", "Url=https://evil.test;Table=a;Token=$", "may only be sent to db.test")]
    [InlineData("Sqlite", "Data Source=/tmp/reef-none.db;Password=$", "does not support secrets")]
    public async Task SecretStaysOnItsHost(string type, string settings, string reason)
    {
        var client = await factory.CreateAdminClientAsync();
        var (_, name) = await SecretAsync(client, "db.test:1433", "s3cret-value");
        var text = settings.Replace("$", $"{{{{secret:{name}}}}}");

        var saved = await SaveAsync(client, type, text);
        var body = await saved.Content.ReadAsStringAsync(_ct);
        var test = (await TestAsync(client, type, text)).ToJsonString();

        saved.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.Should().Contain(reason).And.Contain("ConnectionString").And.NotContain("s3cret-value");
        test.Should().Contain(reason).And.Contain("\"success\":false").And.NotContain("s3cret-value");
    }

    [Fact(DisplayName = "Only an existing connection password can be used, and saved ciphertext is refused")]
    public async Task OtherSecretsAreRefused()
    {
        var client = await factory.CreateAdminClientAsync();
        var (_, bearer) = await SecretAsync(client, "https://db.test", "s3cret-value", "Bearer");
        string cipher;
        await using (var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False"))
            cipher = (await db.QueryFirstAsync<string>("SELECT Value FROM Secrets"))!;

        foreach (var password in new[] { $"Server=db.test;Password={{{{secret:{bearer}}}}}", "Server=db.test;Password={{secret:missing}}", cipher })
        {
            (await SaveAsync(client, "SqlServer", password)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await TestAsync(client, "SqlServer", password)).ToJsonString().Should().Contain("\"success\":false").And.NotContain("s3cret-value");
        }
    }

    [Theory(DisplayName = "A real server accepts a password with special characters from a secret")]
    [InlineData("PostgreSQL", "POSTGRES_TEST_CONNECTION", "Host")]
    [InlineData("SqlServer", "SQLSERVER_TEST_CONNECTION", "Server")]
    [InlineData("MySQL", "MYSQL_TEST_CONNECTION", "Server")]
    public async Task RealServerAcceptsTheSecret(string type, string variable, string hostKey)
    {
        var connection = Environment.GetEnvironmentVariable(variable);
        Assert.SkipUnless(connection is { Length: > 0 }, $"Set {variable} to run this test");
        var settings = new DbConnectionStringBuilder { ConnectionString = connection };
        var client = await factory.CreateAdminClientAsync();
        var value = settings["Password"].ToString()!;
        var (_, name) = await SecretAsync(client, settings[hostKey].ToString()!.Split(',')[0], value);
        settings.Remove("Password");
        var id = await EmailProfiles.IdOfAsync(await SaveAsync(client, type, $"{settings.ConnectionString};Password={{{{secret:{name}}}}}"));

        var test = await TestAsync(client, type, "", id);
        var table = $"reef_secret_{Guid.NewGuid():N}";
        var workflow = await CreateChainAsync(client,
            Node("read", "query", new JsonObject { ["ConnectionId"] = id, ["Query"] = "SELECT 1 AS id" }),
            Node("save", "write", new JsonObject { ["ConnectionId"] = id, ["To"] = "Database", ["Table"] = table, ["Load"] = "Insert" }));
        var run = await RunAsync(client, workflow);

        test["success"]!.GetValue<bool>().Should().BeTrue(test.ToJsonString());
        NodeRun(run, "read")!["status"]!.ToString().Should().Be("Success", run.ToJsonString());
        // The missing table proves that the write step signed in
        run.ToJsonString().Should().Contain(table).And.NotContain(value);
    }

    [Theory(DisplayName = "An API that repeats a secret does not put it in the run")]
    [InlineData("Bearer", "s3cret/value\"1", 200)]
    [InlineData("Bearer", "s3cret/value\"1", 401)]
    [InlineData("Basic", "reef:s3cret/value\"1", 200)]
    [InlineData("ApiKeyQuery", "s3cret/value\"1", 200)]
    public async Task EchoedSecretIsHidden(string type, string value, int status)
    {
        using var api = new MockHttpServer();
        api.Handle = (request, response) =>
        {
            response.StatusCode = status;
            response.Headers["X-Echo"] = value;
            return new JsonObject { ["plain"] = value, ["sent"] = request.Headers["Authorization"] ?? request.RawUrl, ["id"] = 7 }.ToJsonString();
        };
        var client = await factory.CreateAdminClientAsync();
        var secret = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/secrets", new { name = $"Echo {Guid.NewGuid():N}", type, value, host = api.BaseUrl, keyName = "key" }, _ct));
        var workflow = await CreateChainAsync(client, Node("api", "fetch", new JsonObject
        {
            ["From"] = "Http", ["SecretId"] = secret, ["FullResponse"] = true, ["Settings"] = new JsonObject { ["url"] = api.BaseUrl, ["authType"] = "Secret" }
        }));

        var run = await RunAsync(client, workflow);

        run["status"]!.ToString().Should().Be(status == 200 ? "Success" : "Failed", run.ToJsonString());
        run.ToJsonString().Should().Contain("[SECRET]").And.NotContain("s3cret").And.NotContain(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value)));
    }

    [Fact(DisplayName = "A destination keeps its saved credentials only for its own address")]
    public async Task MovedDestinationNeedsItsCredentialsAgain()
    {
        var client = await factory.CreateAdminClientAsync();
        var name = $"Ftp {Guid.NewGuid():N}";
        var id = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/destinations", new { name, type = "Ftp", isActive = true, configurationJson = """{"Host":"ftp.test","Username":"reef","Password":"s3cret-value"}""" }, _ct));
        Task<HttpResponseMessage> Put(string host, string password) => client.PutAsJsonAsync($"/api/destinations/{id}",
            new { id, name, type = "Ftp", isActive = true, configurationJson = new JsonObject { ["Host"] = host, ["Username"] = password == "[SECRET]" ? password : "reef", ["Password"] = password }.ToJsonString() }, _ct);

        (await Put("ftp.test", "[SECRET]")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Put("evil.test", "[SECRET]")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Put("evil.test", "new-value")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact(DisplayName = "An endpoint path cannot send the credentials of its destination to another host")]
    public async Task EndpointStaysOnTheDestinationHost()
    {
        using var api = new MockHttpServer();
        using var other = new MockHttpServer();
        var client = await factory.CreateAdminClientAsync();
        var id = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/destinations", new { name = $"Http {Guid.NewGuid():N}", type = "Http", isActive = true, configurationJson = new JsonObject { ["Url"] = api.BaseUrl, ["AuthType"] = "Bearer", ["AuthToken"] = "s3cret-value" }.ToJsonString() }, _ct));
        var endpoint = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync($"/api/destinations/{id}/endpoints", new { name = "Out", pathSuffix = other.BaseUrl, method = "POST" }, _ct));
        var rows = await EmailProfiles.IdOfAsync(await SaveAsync(client, "Sqlite", $"Data Source={Path.Combine(factory.DataFolder, "endpoint.db")}"));
        var workflow = await CreateChainAsync(client, Node("read", "query", new JsonObject { ["ConnectionId"] = rows, ["Query"] = "SELECT 1 AS id" }), Node("send", "destination", new JsonObject { ["DestinationId"] = id, ["EndpointId"] = endpoint, ["Format"] = "JSON" }));

        var run = await RunAsync(client, workflow);

        run.ToJsonString().Should().Contain("points to another host").And.NotContain("s3cret-value");
        other.RequestCount.Should().Be(0);
    }

    [Fact(DisplayName = "RabbitMQ accepts a password with special characters from a secret")]
    public async Task RabbitMqAcceptsTheSecret()
    {
        TestQueue.Require("RabbitMQ");
        var address = new Uri(Environment.GetEnvironmentVariable("RABBITMQ_TEST_URL")!);
        var login = address.UserInfo.Split(':');
        var client = await factory.CreateAdminClientAsync();
        var (_, name) = await SecretAsync(client, address.Host, Uri.UnescapeDataString(login[1]));

        var test = await TestAsync(client, "RabbitMQ", $"amqp://{login[0]}:{{{{secret:{name}}}}}@{address.Authority}/");

        test["success"]!.GetValue<bool>().Should().BeTrue(test.ToJsonString());
    }

    [Fact(DisplayName = "An Azure destination reads its account key from a secret for its own account only")]
    public async Task AzureDestinationUsesTheSecret()
    {
        var client = await factory.CreateAdminClientAsync();
        var key = Convert.ToBase64String("s3cret-value"u8.ToArray());
        var (secret, name) = await SecretAsync(client, "127.0.0.1:1", key);
        Task<HttpResponseMessage> Save(string settings) => client.PostAsJsonAsync("/api/destinations", new
        {
            name = $"Azure {Guid.NewGuid():N}", type = "AzureBlob", isActive = true,
            configurationJson = new JsonObject { ["ConnectionString"] = settings.Replace("$", $"{{{{secret:{name}}}}}"), ["ContainerName"] = "a" }.ToJsonString()
        }, _ct);

        (await Save("AccountName=reef;AccountKey=$")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Save("AccountName=reef;AccountKey=$;BlobEndpoint=http://evil.test:1/reef")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Save("AccountName=reef;AccountKey=$;BlobEndpoint=http://127.0.0.1:1/reef;BlobSecondaryEndpoint=http://evil.test/reef")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var saved = await Save("AccountName=reef;AccountKey=$;BlobEndpoint=http://127.0.0.1:1/reef");
        var body = await saved.Content.ReadAsStringAsync(_ct);

        saved.StatusCode.Should().Be(HttpStatusCode.Created, body);
        body.Should().NotContain(key).And.NotContain("secret:");
        (await client.DeleteAsync($"/api/secrets/{secret}", _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }
}
