using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Reef.Core.Services;
using Reef.Core.Workflows.Triggers;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class SchedulerConfigurationTests(ReefApiFactory factory)
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void SchedulerSettingControlsBothWorkersAndKeepsQueueMetricsAvailable(string? setting, bool enabled)
    {
        var config = new ConfigurationManager();
        if (setting is not null)
            config["Reef:Scheduler:Enabled"] = setting;
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        Program.RegisterServices(services, config, factory.Services.GetRequiredService<EncryptionService>(), "Data Source=:memory:");
        using var provider = services.BuildServiceProvider();
        var workers = provider.GetServices<IHostedService>().ToArray();

        workers.Contains(provider.GetRequiredService<JobScheduler>()).Should().Be(enabled);
        workers.OfType<WorkflowSchedulerService>().Should().HaveCount(enabled ? 1 : 0);
    }
}
