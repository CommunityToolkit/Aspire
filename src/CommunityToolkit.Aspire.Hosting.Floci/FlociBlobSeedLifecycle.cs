using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Eventing;
using Aspire.Hosting.Lifecycle;
using Microsoft.Extensions.DependencyInjection;

namespace CommunityToolkit.Aspire.Hosting.Floci;

internal sealed class FlociBlobSeedLifecycle(FlociBlobSeedRunner runner) : IDistributedApplicationEventingSubscriber
{
    public Task SubscribeAsync(
        IDistributedApplicationEventing eventing,
        DistributedApplicationExecutionContext executionContext,
        CancellationToken cancellationToken)
    {
        if (executionContext.IsRunMode)
        {
            eventing.Subscribe<ResourceReadyEvent>(OnContainerReadyAsync);
            eventing.Subscribe<ResourceStoppedEvent>(OnContainerStoppedAsync);
        }

        return Task.CompletedTask;
    }

    private async Task OnContainerReadyAsync(ResourceReadyEvent @event, CancellationToken cancellationToken)
    {
        if (@event.Resource is not FlociAzureContainerResource container)
        {
            return;
        }

        foreach (FlociAzureBlobSeedResource seed in GetSeeds(@event.Services, container))
        {
            await runner.StartAutomaticAsync(seed).ConfigureAwait(false);
        }
    }

    private async Task OnContainerStoppedAsync(ResourceStoppedEvent @event, CancellationToken cancellationToken)
    {
        if (@event.Resource is not FlociAzureContainerResource container)
        {
            return;
        }

        foreach (FlociAzureBlobSeedResource seed in GetSeeds(@event.Services, container))
        {
            await runner.CancelAsync(seed).ConfigureAwait(false);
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
