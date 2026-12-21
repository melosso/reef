using System.Text.Json.Nodes;
using FluentAssertions;
using Reef.Tests.Destinations;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class EmailFieldPairApiTests(ReefApiFactory factory)
{
    private const string Orders = "SELECT 1 AS Id, 'a@example.com' AS Email, 'First' AS Title, 'x' AS Region UNION ALL SELECT 2, 'a@example.com', 'Second', 'y' UNION ALL SELECT 3, 'a@example.com', 'Third', 'y'";

    [Fact]
    public async Task CatalogPairsFixedFieldsWithTheirColumn()
    {
        var client = await factory.CreateAdminClientAsync();

        var catalog = await client.GetFromJsonAsync<JsonObject>("/api/workflows/catalog", TestContext.Current.CancellationToken);

        var fields = catalog!["nodes"]!.AsArray().Single(n => n!["type"]!.GetValue<string>() == "email")!["fields"]!.AsArray();
        JsonNode Field(string key) => fields.Single(f => f!["key"]!.GetValue<string>() == key)!;
        Field("Recipients")["pair"]!["columnKey"]!.GetValue<string>().Should().Be("RecipientsColumn");
        Field("Recipients")["pair"]!["modeKey"]!.GetValue<string>().Should().Be("RecipientsFrom");
        Field("Cc")["pair"]!["columnKey"]!.GetValue<string>().Should().Be("CcColumn");
        Field("Subject")["pair"]!["columnKey"]!.GetValue<string>().Should().Be("SubjectColumn");
        Field("GroupByColumn")["advanced"]!.GetValue<bool>().Should().BeFalse();
        Field("GroupByColumn")["format"]!.GetValue<string>().Should().Be("column");
    }

    [Theory]
    [InlineData("", "Subject: Hi")]
    [InlineData("Title", "Subject: First")]
    public async Task SubjectComesFromTheFixedTextOrTheColumn(string column, string expected)
    {
        await using var smtp = new FakeSmtpServer();

        await RunAsync(smtp, new JsonObject { ["SubjectColumn"] = column });

        smtp.Messages.Should().ContainSingle().Which.Should().Contain(expected);
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("Region", 2)]
    public async Task GroupByColumnSendsOneEmailPerValue(string column, int emails)
    {
        await using var smtp = new FakeSmtpServer();

        await RunAsync(smtp, new JsonObject { ["GroupByColumn"] = column });

        smtp.Messages.Should().HaveCount(emails);
    }

    [Fact]
    public async Task MissingRecipientColumnIsReportedOnItsField()
    {
        var client = await factory.CreateAdminClientAsync();
        var workflow = new JsonObject
        {
            ["name"] = $"Mail {Guid.NewGuid():N}",
            ["nodes"] = new JsonArray(TestWorkflows.Node("start", "manual"), TestWorkflows.Node("mail", "email", new JsonObject { ["RecipientsFrom"] = "Column" })),
            ["edges"] = new JsonArray(TestWorkflows.Edge("start", "mail"))
        };

        var response = await client.PostAsJsonAsync("/api/workflows", workflow, TestContext.Current.CancellationToken);

        var errors = (await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken))!["errors"]!.AsArray();
        errors.Should().Contain(e => e!["nodeId"]!.GetValue<string>() == "mail" && e["field"]!.GetValue<string>() == "RecipientsColumn");
    }

    private async Task RunAsync(FakeSmtpServer smtp, JsonObject mail)
    {
        var admin = await factory.CreateAdminClientAsync();
        var id = await EmailProfiles.CreateAsync(admin, factory.DataFolder, EmailProfiles.Smtp(smtp.Port), Orders, mail);
        var run = await EmailProfiles.RunAsync(admin, id);
        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
    }
}
