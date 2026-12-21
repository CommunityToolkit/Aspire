using System.Collections.Concurrent;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Eventing;
using Aspire.Hosting.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace CommunityToolkit.Aspire.Hosting.Floci;

internal sealed class FlociBlobSeedLifecycle(FlociBlobSeedRunner runner) : IDistributedApplicationEventingSubscriber
{
    private readonly ConcurrentDictionary<string, DateTime> _seededStarts = new();

    public Task SubscribeAsync(
        IDistributedApplicationEventing eventing,
        DistributedApplicationExecutionContext executionContext,
        CancellationToken cancellationToken)
    {
        if (executionContext.IsRunMode)
        {
            eventing.Subscribe<BeforeStartEvent>(OnBeforeStartAsync);
            eventing.Subscribe<ResourceReadyEvent>(OnContainerReadyAsync);
            eventing.Subscribe<ResourceStoppedEvent>(OnContainerStoppedAsync);
        }

        return Task.CompletedTask;
    }

    private Task OnBeforeStartAsync(BeforeStartEvent @event, CancellationToken cancellationToken)
    {
        IHostApplicationLifetime lifetime = @event.Services.GetRequiredService<IHostApplicationLifetime>();
        ResourceNotificationService notifications = @event.Services.GetRequiredService<ResourceNotificationService>();
        _ = WatchAsync(@event.Services, notifications, lifetime.ApplicationStopping);
        return Task.CompletedTask;
    }

    private async Task OnContainerReadyAsync(ResourceReadyEvent @event, CancellationToken cancellationToken)
    {
        if (@event.Resource is not FlociAzureContainerResource container)
        {
            return;
        }

        await StartSeedsForCurrentCycleAsync(container, @event.Services).ConfigureAwait(false);
    }

    private async Task OnContainerStoppedAsync(ResourceStoppedEvent @event, CancellationToken cancellationToken)
    {
        if (@event.Resource is not FlociAzureContainerResource container)
        {
            return;
        }

        _seededStarts.TryRemove(container.Name, out _);
        DateTime stoppedAt = @event.ResourceEvent.Snapshot.StopTimeStamp ?? DateTime.UtcNow;
        foreach (FlociAzureBlobSeedResource seed in GetSeeds(@event.Services, container))
        {
            await runner.CancelAsync(seed, stoppedAt).ConfigureAwait(false);
        }
    }

    private async Task WatchAsync(
        IServiceProvider services,
        ResourceNotificationService notifications,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (ResourceEvent resourceEvent in notifications.WatchAsync(cancellationToken).ConfigureAwait(false))
            {
                if (resourceEvent.Resource is FlociAzureBlobSeedResource seed)
                {
                    await runner.RestoreStateAsync(seed).ConfigureAwait(false);
                    continue;
                }

                if (resourceEvent.Resource is not FlociAzureContainerResource container)
                {
                    continue;
                }

                string? state = resourceEvent.Snapshot.State?.Text;
                if (state is not null && KnownResourceStates.TerminalStates.Contains(state))
                {
                    _seededStarts.TryRemove(container.Name, out _);
                    DateTime stoppedAt = resourceEvent.Snapshot.StopTimeStamp ?? DateTime.UtcNow;
                    foreach (FlociAzureBlobSeedResource seedResource in GetSeeds(services, container))
                    {
                        await runner.CancelAsync(seedResource, stoppedAt).ConfigureAwait(false);
                    }

                    continue;
                }

                if (resourceEvent.Snapshot.HealthStatus == HealthStatus.Healthy &&
                    resourceEvent.Snapshot.State?.Text == KnownResourceStates.Running)
                {
                    await StartSeedsForCurrentCycleAsync(container, services).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task StartSeedsForCurrentCycleAsync(FlociAzureContainerResource container, IServiceProvider services)
    {
        ResourceNotificationService notifications = services.GetRequiredService<ResourceNotificationService>();
        if (!notifications.TryGetCurrentState(container.Name, out ResourceEvent? current) ||
            current.Snapshot.StartTimeStamp is not DateTime start)
        {
            return;
        }

        while (true)
        {
            if (!_seededStarts.TryGetValue(container.Name, out DateTime previous))
            {
                if (_seededStarts.TryAdd(container.Name, start))
                {
                    break;
                }

                continue;
            }

            if (previous == start)
            {
                return;
            }

            if (_seededStarts.TryUpdate(container.Name, start, previous))
            {
                break;
            }
        }
        foreach (FlociAzureBlobSeedResource seed in GetSeeds(services, container))
        {
            await runner.StartAutomaticAsync(seed).ConfigureAwait(false);
        }
    }

    private static IEnumerable<FlociAzureBlobSeedResource> GetSeeds(IServiceProvider services, FlociAzureContainerResource container)
    {
        DistributedApplicationModel model = services.GetRequiredService<DistributedApplicationModel>();
        return model.Resources
            .OfType<FlociAzureBlobSeedResource>()
            .Where(seed => ReferenceEquals(seed.Parent.Parent, container));
    }
}
