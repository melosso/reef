using FluentAssertions;
using Reef.Core.Models;
using Reef.Core.Services;

namespace Reef.Tests.Services;

public class JobQueueTests
{
    [Fact(DisplayName = "Critical jobs run before low jobs")]
    public async Task Priority()
    {
        var queue = new JobQueue(4);
        foreach (var priority in new[] { 0, 3, 1, 2 })
            await queue.EnqueueAsync(new Job { Id = priority + 1, Name = $"p{priority}", Priority = priority });

        var order = new List<int>();
        for (var i = 0; i < 4; i++)
            order.Add((await queue.DequeueAsync(TestContext.Current.CancellationToken))!.Priority);

        order.Should().Equal(3, 2, 1, 0);
    }

    [Fact(DisplayName = "Queue numbers count running jobs, not waiting jobs")]
    public async Task Metrics()
    {
        var queue = new JobQueue(5);
        for (var id = 1; id <= 3; id++)
            await queue.EnqueueAsync(new Job { Id = id, Name = $"j{id}" });
        await queue.DequeueAsync(TestContext.Current.CancellationToken);

        var metrics = await queue.GetMetricsAsync();

        (metrics.ActiveJobs, metrics.QueueDepth, metrics.AvailableSlots, metrics.MaxConcurrentJobs).Should().Be((1, 2, 4, 5));
    }
}
