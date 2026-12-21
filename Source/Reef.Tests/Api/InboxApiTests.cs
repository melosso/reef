using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Reef.Core.Models;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class InboxApiTests(ReefApiFactory factory)
{
    [Fact]
    public async Task HistoryPagesCombineDecisionsAndEmailsWithoutLosingTiedRows()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = await factory.CreateAdminClientAsync();
        await using var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")}");
        await db.OpenAsync(ct);
        var name = Guid.NewGuid().ToString();
        var workflow = await db.ExecuteScalarAsync<int>("""
            INSERT INTO Workflows (Name, DocumentJson, Hash, CreatedAt, UpdatedAt)
            VALUES (@name, '{}', 'test', datetime('now'), datetime('now')) RETURNING Id
            """, new { name });
        try
        {
            var run = await db.ExecuteScalarAsync<int>("""
                INSERT INTO WorkflowExecutions (WorkflowId, WorkflowVersion, TriggerNodeId, Status, StartedAt)
                VALUES (@workflow, 1, 'test', 'Success', datetime('now')) RETURNING Id
                """, new { workflow });
            await db.ExecuteAsync("""
                INSERT INTO WorkflowHolds (Guid, WorkflowExecutionId, NodeId, StepName, RequestJson, Payload, Status, CreatedAt, DecidedAt)
                VALUES (@name, @run, 'gate', 'Gate', '{"title":"Review"}', '', 'Approved', '2020-01-01', '2099-01-01')
                """, new { run, name });
            await db.ExecuteAsync("""
                INSERT INTO PendingEmailApprovals (Guid, WorkflowExecutionId, Recipients, Subject, HtmlBody, Status, CreatedAt, Hash)
                VALUES (@guid, @run, 'test@example.com', 'Report', 'private', @status, '2098-01-01', 'test')
                """, Enumerable.Range(0, 29).Select(i => new
                {
                    guid = Guid.NewGuid().ToString(),
                    run,
                    status = i switch
                    {
                        0 => "Pending", 1 => "Approved", 2 => "Skipped", 3 => "Rejected", 4 => "Failed", _ => "Sent"
                    }
                }));

            var pending = await client.GetFromJsonAsync<InboxPage>("/api/inbox", ct);
            pending!.Data.Should().ContainSingle(e => e.From == name && e.Status == "Pending");
            var approved = await client.GetFromJsonAsync<InboxPage>("/api/inbox?tab=approved", ct);
            approved!.Data.Should().ContainSingle(e => e.From == name && e.Status == "Approved");

            var first = await client.GetFromJsonAsync<InboxPage>("/api/inbox?tab=history", ct);
            var second = await client.GetFromJsonAsync<InboxPage>("/api/inbox?tab=history&page=2", ct);
            first!.Counts.History.Should().BeGreaterThanOrEqualTo(28);
            first.Data.Should().HaveCount(25);
            first.Data.First().Kind.Should().Be("step");
            first.Data.First().Title.Should().Be("Review");
            var entries = first.Data.Concat(second!.Data).Where(e => e.From == name).ToList();
            entries.Should().HaveCount(28).And.OnlyHaveUniqueItems(e => e.Guid);
            entries.Should().Contain(e => e.Status == "Skipped");
            var last = await client.GetFromJsonAsync<InboxPage>("/api/inbox?tab=history&page=999999&pageSize=50", ct);
            last!.Page.Should().Be(last.TotalPages);
            last.PageSize.Should().Be(50);
        }
        finally
        {
            await db.ExecuteAsync("DELETE FROM Workflows WHERE Id = @workflow", new { workflow });
        }
    }
}
