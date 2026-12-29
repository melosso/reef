using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Reef.Api;
using Reef.Core.Models;
using Reef.Core.Services;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class JobStartRaceTests(ReefApiFactory factory)
{
    [Fact(DisplayName = "Twenty starts at once run a job one time")]
    public async Task OneStart()
    {
        var client = await factory.CreateAdminClientAsync();
        var name = $"Race {Guid.NewGuid():N}";
        (await client.PostAsJsonAsync("/api/jobs", new { name, type = "HealthCheck", scheduleType = "Manual", isEnabled = true }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        using var scope = factory.Services.CreateScope();
        var job = (await scope.ServiceProvider.GetRequiredService<JobService>().GetAllAsync()).Single(j => j.Name == name);

        var starts = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => StartAsync(job))));

        starts.Count(started => started).Should().Be(1);
    }

    private async Task<bool> StartAsync(Job job)
    {
        using var scope = factory.Services.CreateScope();
        try
        {
            await scope.ServiceProvider.GetRequiredService<JobExecutorService>().StartAsync(job, false, null);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
