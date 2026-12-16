using Aspire.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace CommunityToolkit.Aspire.Hosting.Dapr.Tests;

public class BuildingBlockComponentTests
{
    [Fact]
    public async Task InMemoryStateStoreKeepsComponentMetadata()
    {
        // https://github.com/CommunityToolkit/Aspire/issues/2431
        var builder = DistributedApplication.CreateBuilder();
        builder.AddDaprStateStore("statestore").WithMetadata("actorStateStore", "true");
        var component = Assert.Single(builder.Resources.OfType<DaprComponentResource>());

        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "statestore.yaml");

        var yaml = await DaprDistributedApplicationLifecycleHook.GetBuildingBlockComponentContentAsync(
            component, missing, missing, "state.in-memory", NullLogger.Instance);

        var schema = DaprComponentSchema.FromYaml(yaml);
        Assert.Equal("statestore", schema.Metadata.Name);
        Assert.Equal("state.in-memory", schema.Spec.Type);
        var metadata = Assert.IsType<DaprComponentSpecMetadataValue>(Assert.Single(schema.Spec.Metadata));
        Assert.Equal("actorStateStore", metadata.Name);
        Assert.Equal("true", metadata.Value);
    }

    [Fact]
    public async Task InMemoryComponentWithoutMetadataHasNoMetadata()
    {
        var builder = DistributedApplication.CreateBuilder();
        builder.AddDaprPubSub("pubsub");
        var component = Assert.Single(builder.Resources.OfType<DaprComponentResource>());

        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "pubsub.yaml");

        var yaml = await DaprDistributedApplicationLifecycleHook.GetBuildingBlockComponentContentAsync(
            component, missing, missing, "pubsub.in-memory", NullLogger.Instance);

        var schema = DaprComponentSchema.FromYaml(yaml);
        Assert.Equal("pubsub", schema.Metadata.Name);
        Assert.Equal("pubsub.in-memory", schema.Spec.Type);
        Assert.Empty(schema.Spec.Metadata);
    }

    [Fact]
    public async Task AppHostComponentFileIsUsedAndKeepsComponentMetadata()
    {
        var builder = DistributedApplication.CreateBuilder();
        builder.AddDaprStateStore("mystore").WithMetadata("actorStateStore", "true");
        var component = Assert.Single(builder.Resources.OfType<DaprComponentResource>());

        var directory = Directory.CreateTempSubdirectory();
        try
        {
            // The hook looks for "<type>.yaml" and renames "name: <type>" to the resource name.
            var appHostPath = Path.Combine(directory.FullName, "state.yaml");
            await File.WriteAllTextAsync(appHostPath, """
                apiVersion: dapr.io/v1alpha1
                kind: Component
                metadata:
                  name: state
                spec:
                  type: state.redis
                  version: v1
                  metadata:
                  - name: redisHost
                    value: localhost:6379
                """);

            var yaml = await DaprDistributedApplicationLifecycleHook.GetBuildingBlockComponentContentAsync(
                component, appHostPath, Path.Combine(directory.FullName, "missing.yaml"), "state.in-memory", NullLogger.Instance);

            var schema = DaprComponentSchema.FromYaml(yaml);
            Assert.Equal("mystore", schema.Metadata.Name);
            Assert.Equal("state.redis", schema.Spec.Type);
            Assert.Contains(schema.Spec.Metadata, m => m.Name == "redisHost");
            Assert.Contains(schema.Spec.Metadata, m => m.Name == "actorStateStore");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
