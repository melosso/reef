using System.Net;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class EmailApprovalAccessTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact(DisplayName = "Emails reserved for a role are hidden from other roles")]
    public async Task ReservedEmailsAreHiddenFromOtherRoles()
    {
        var admin = await factory.CreateAdminClientAsync();
        var name = $"user{Guid.NewGuid():N}"[..16];
        (await admin.PostAsJsonAsync("/api/admin/users", new { username = name, password = "Secret-Pass-123", role = "User" }, _ct)).EnsureSuccessStatusCode();
        var user = factory.CreateClient();
        var login = await user.PostAsJsonAsync("/api/auth/login", new { username = name, password = "Secret-Pass-123" }, _ct);
        user.DefaultRequestHeaders.Authorization = new("Bearer", (await login.Content.ReadFromJsonAsync<JsonObject>(_ct))!["token"]!.GetValue<string>());

        await using var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")}");
        var (reserved, open) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        const string insert = """
            INSERT INTO PendingEmailApprovals (Guid, Recipients, Subject, HtmlBody, Status, ApproverRoles, CreatedAt, Hash)
            VALUES (@guid, 'test@example.com', 'Report', 'private', 'Approved', @roles, '2099-01-01', 'test')
            """;
        await db.ExecuteAsync(insert, new[] { new { guid = reserved, roles = (string?)"""["Admin"]""" }, new { guid = open, roles = (string?)null } });
        try
        {
            async Task<string> ReadAsync(HttpClient client, string url) => await (await client.GetAsync(url, _ct)).EnsureSuccessStatusCode().Content.ReadAsStringAsync(_ct);
            foreach (var url in new[] { "/api/email-approvals?status=Approved&pageSize=100", "/api/inbox?tab=approved&pageSize=100" })
            {
                (await ReadAsync(user, url)).Should().Contain(open).And.NotContain(reserved);
                (await ReadAsync(admin, url)).Should().Contain(open).And.Contain(reserved);
            }
            (await user.GetAsync($"/api/email-approvals/{open}/preview", _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
            foreach (var path in new[] { "", "/preview" })
                (await user.GetAsync($"/api/email-approvals/{reserved}{path}", _ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await user.PostAsync($"/api/email-approvals/{reserved}/send-now", null, _ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await user.DeleteAsync($"/api/email-approvals/{reserved}", _ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            await db.ExecuteAsync("DELETE FROM PendingEmailApprovals WHERE Guid IN (@reserved, @open)", new { reserved, open });
        }
    }
}
