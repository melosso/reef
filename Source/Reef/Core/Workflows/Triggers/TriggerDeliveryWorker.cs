using Reef.Core.Workflows.Models;
using Serilog;

namespace Reef.Core.Workflows.Triggers;

public sealed class TriggerDeliveryWorker(TriggerDeliveryStore deliveries, IServiceScopeFactory scopes) : BackgroundService
{
    private const int MaxParallel = 4;
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(2);
    private readonly SemaphoreSlim _slots = new(MaxParallel);

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await deliveries.ResetInterruptedAsync();
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                await _slots.WaitAsync(stoppingToken);
                TriggerDelivery? next = null;
                try
                {
                    next = await deliveries.ClaimAsync(DateTime.UtcNow, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Waiting deliveries could not be read");
                }
                if (next is not null)
                {
                    _ = Task.Run(() => RunAsync(next, stoppingToken), CancellationToken.None);
                    continue;
                }
                _slots.Release();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeout.CancelAfter(Poll);
                try
                {
                    await deliveries.Arrivals.ReadAsync(timeout.Token);
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
                }
            }
        }
        finally
        {
            for (var i = 0; i < MaxParallel; i++)
                await _slots.WaitAsync(CancellationToken.None);
        }
    }

    private async Task RunAsync(TriggerDelivery delivery, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TriggerDeliveryRunner>().RunQueuedAsync(delivery, ct);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Delivery {DeliveryId} stopped", delivery.Id);
            await deliveries.FinishAsync(delivery.Id, $"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _slots.Release();
        }
    }
}
