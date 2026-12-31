// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Docker;
using ComposeNetwork = Aspire.Hosting.Docker.Resources.ComposeNodes.Network;
using ComposeService = Aspire.Hosting.Docker.Resources.ComposeNodes.Service;
using Aspire.Hosting.Kubernetes;
using Aspire.Hosting.Kubernetes.Resources;

namespace Aspire.Hosting;

public static partial class FlareBuilderExtensions
{
    // Flare's query API finds the containers to draw by these labels. flare.relationships lists the
    // roles a container depends on, as role:Reference pairs.
    private const string ResourceLabel = "flare.resource";
    private const string RoleLabel = "flare.role";
    private const string RelationshipsLabel = "flare.relationships";
    private const string StorageRelationships = "clickhouse:Reference,redis:Reference";

    private const int DockerProxyPort = 2375;

    // The only Docker API requests the query API makes: list containers, and inspect one by its ID. The proxy anchors
    // the pattern at both ends, so archives, exports, logs and every other route are refused.
    private const string DockerProxyUser = "0:0";

    private const string DockerProxyAllowedGets = @"(/v[0-9.]+)?/containers/(json|[a-f0-9]{12,64}/json)";

    /// <summary>
    /// Turns on the Resources page of the Flare dashboard, a live graph of the Flare containers and the
    /// ClickHouse and Redis resources they use. The query API reads the graph from the container runtime:
    /// from Docker through a read-only socket proxy, or, when the app is published to Kubernetes, from the
    /// Kubernetes API with a read-only service account.
    /// </summary>
    /// <ats-summary>Turns on the Resources page of the Flare dashboard</ats-summary>
    /// <param name="builder">The Flare resource builder.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>
    /// <para>
    /// The Flare containers, ClickHouse and Redis get <c>flare.resource</c>, <c>flare.role</c> and
    /// <c>flare.relationships</c> labels, both locally and in Docker Compose and Kubernetes output.
    /// </para>
    /// <para>
    /// Locally and with Docker Compose, a <c>wollomatic/socket-proxy</c> container is added with the Docker socket
    /// mounted read-only. It accepts connections only from the query API, and only the two requests the API makes:
    /// listing containers and inspecting one. In Docker Compose output the proxy is attached only to an internal
    /// network shared with the query API.
    /// </para>
    /// <para>
    /// When the query API is published to a Kubernetes environment, no proxy is added. Instead the query API runs
    /// under its own service account, with a role that can only get, list and watch pods and services in its
    /// namespace.
    /// </para>
    /// </remarks>
    [AspireExport]
    public static IResourceBuilder<FlareResource> WithResourceGraph(this IResourceBuilder<FlareResource> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var resource = builder.Resource;
        var applicationBuilder = builder.ApplicationBuilder;
        var api = applicationBuilder.CreateResourceBuilder(resource.Api);

        FlareLabels[] labels =
        [
            new(resource, "ingest", StorageRelationships),
            new(resource.Api, "api", StorageRelationships),
            new(resource.AlertWorker, "alert-worker", StorageRelationships),
            new(resource.Dashboard, "dashboard", "api:Reference"),
            new(resource.ClickHouse, "clickhouse", null),
            new(resource.Redis, "redis", null),
        ];

        foreach (var label in labels)
        {
            applicationBuilder.CreateResourceBuilder(label.Resource).WithContainerRuntimeArgs([.. label.RuntimeArgs()]);
        }

        var proxy = applicationBuilder.AddContainer($"{resource.Name}-docker-proxy", FlareDockerProxyContainerImageTags.Image, FlareDockerProxyContainerImageTags.Tag)
            .WithImageRegistry(FlareDockerProxyContainerImageTags.Registry)
            .WithBindMount("/var/run/docker.sock", "/var/run/docker.sock", isReadOnly: true)
            .WithEnvironment("SP_LISTENIP", "0.0.0.0")
            // The proxy looks the name up on every request, so it doesn't matter which container starts first.
            .WithEnvironment("SP_ALLOWFROM", resource.Api.Name)
            .WithEnvironment("SP_ALLOW_GET", DockerProxyAllowedGets)
            // The image runs as nobody, but the Docker socket only admits root and the host's docker group, whose id
            // differs between hosts.
            .WithContainerRuntimeArgs("--user", DockerProxyUser)
            .WithHttpEndpoint(targetPort: DockerProxyPort, name: "http")
            .WithParentRelationship(builder)
            .WithIconName("PlugConnected");

        // Decided when the environment is read rather than now, so an environment added or assigned after this call
        // still counts.
        api.WithEnvironment(context =>
        {
            if (GetApiComputeEnvironment(applicationBuilder, resource.Api) is KubernetesEnvironmentResource)
            {
                context.EnvironmentVariables["KubernetesResources__Enabled"] = "true";
            }
            else
            {
                context.EnvironmentVariables["DockerResources__ProxyUrl"] = proxy.GetEndpoint("http");
            }
        });

        if (applicationBuilder.ExecutionContext.IsPublishMode)
        {
            // The publishers reject Compose or Kubernetes settings on a resource when that environment is
            // missing, so they are only added once the whole app model, environments included, is built.
            applicationBuilder.Eventing.Subscribe<BeforeStartEvent>((@event, _) =>
            {
                var model = @event.Model.Resources;

                if (model.OfType<DockerComposeEnvironmentResource>().Any())
                {
                    foreach (var label in labels)
                    {
                        applicationBuilder.CreateResourceBuilder(label.Resource).PublishAsDockerComposeService((_, service) => label.Apply(service));
                    }
                }

                if (model.OfType<KubernetesEnvironmentResource>().Any())
                {
                    foreach (var label in labels)
                    {
                        applicationBuilder.CreateResourceBuilder(label.Resource).PublishAsKubernetesService(label.Apply);
                    }
                }

                switch (GetApiComputeEnvironment(applicationBuilder, resource.Api))
                {
                    case KubernetesEnvironmentResource:
                        api.PublishAsKubernetesService(service => AddResourceGraphRbac(service, resource.Name));

                        // A Docker socket has no meaning on a Kubernetes node, so the proxy is left out there.
                        proxy.ExcludeFromManifest();
                        break;

                    case DockerComposeEnvironmentResource compose:
                        IsolateDockerProxy(applicationBuilder, compose, api, proxy);
                        break;
                }

                return Task.CompletedTask;
            });
        }

        return builder;
    }

    // The environment the query API is published to: the one it was assigned with WithComputeEnvironment, or the
    // only one there is. `aspire run` always runs containers on Docker, so there is none in run mode.
    private static IComputeEnvironmentResource? GetApiComputeEnvironment(IDistributedApplicationBuilder builder, FlareApiResource api)
    {
        if (!builder.ExecutionContext.IsPublishMode)
        {
            return null;
        }

        if (api.GetComputeEnvironment() is { } assigned)
        {
            return assigned;
        }

        var environments = builder.Resources.OfType<IComputeEnvironmentResource>().Take(2).ToList();
        return environments.Count == 1 ? environments[0] : null;
    }

    // The proxy can inspect every container on the host, so in Compose output it joins only an internal network shared
    // with the query API, and is published to the same environment as the API.
    private static void IsolateDockerProxy(
        IDistributedApplicationBuilder builder,
        DockerComposeEnvironmentResource compose,
        IResourceBuilder<FlareApiResource> api,
        IResourceBuilder<ContainerResource> proxy)
    {
        var network = proxy.Resource.Name;
        var composeBuilder = builder.CreateResourceBuilder(compose);

        proxy.WithComputeEnvironment(composeBuilder)
            .PublishAsDockerComposeService((_, service) =>
            {
                service.Networks.Clear();
                service.Networks.Add(network);
                service.User = DockerProxyUser;
            });

        api.PublishAsDockerComposeService((_, service) => service.Networks.Add(network));

        composeBuilder.ConfigureComposeFile(file => file.AddNetwork(new ComposeNetwork { Name = network, Driver = "bridge", Internal = true }));
    }

    private static void AddResourceGraphRbac(KubernetesResource service, string name)
    {
        // Aspire resource names may contain capitals, which Kubernetes object names may not. Aspire lowercases the
        // names of the objects it generates, and these follow the same rule.
        var objectName = $"{name}-resource-graph".ToLowerInvariant();

        var serviceAccount = new ServiceAccountV1();
        serviceAccount.Metadata.Name = objectName;

        var role = new Role();
        role.Metadata.Name = objectName;
        role.Rules.Add(new PolicyRuleV1
        {
            ApiGroups = { "" },
            Resources = { "pods", "services" },
            Verbs = { "get", "list", "watch" },
        });

        var roleBinding = new RoleBinding();
        roleBinding.Metadata.Name = objectName;
        roleBinding.RoleRef = new RoleRefV1
        {
            ApiGroup = "rbac.authorization.k8s.io",
            Kind = "Role",
            Name = role.Metadata.Name,
        };
        roleBinding.Subjects.Add(new SubjectV1
        {
            Kind = "ServiceAccount",
            Name = serviceAccount.Metadata.Name,
            // A service account subject needs its namespace; the release's namespace is where all of
            // these objects are installed.
            Namespace = "{{ .Release.Namespace }}",
        });

        service.AdditionalResources.Add(serviceAccount);
        service.AdditionalResources.Add(role);
        service.AdditionalResources.Add(roleBinding);

        if (service.Workload is { } workload)
        {
            workload.PodTemplate.Spec.ServiceAccountName = serviceAccount.Metadata.Name;
        }
    }

    // The labels one container carries in the graph: its role, and the roles it depends on.
    private sealed record FlareLabels(ContainerResource Resource, string Role, string? Relationships)
    {
        public IEnumerable<string> RuntimeArgs()
        {
            yield return "--label";
            yield return $"{ResourceLabel}=true";
            yield return "--label";
            yield return $"{RoleLabel}={Role}";

            if (Relationships is not null)
            {
                yield return "--label";
                yield return $"{RelationshipsLabel}={Relationships}";
            }
        }

        public void Apply(ComposeService service)
        {
            service.Labels[ResourceLabel] = "true";
            service.Labels[RoleLabel] = Role;

            if (Relationships is not null)
            {
                service.Labels[RelationshipsLabel] = Relationships;
            }
        }

        public void Apply(KubernetesResource service)
        {
            if (service.Workload is not { } workload)
            {
                return;
            }

            workload.PodTemplate.Metadata.Labels[ResourceLabel] = "true";
            workload.PodTemplate.Metadata.Labels[RoleLabel] = Role;

            // Label values can't contain ':' or ',', so the relationships go in an annotation on Kubernetes.
            if (Relationships is not null)
            {
                workload.PodTemplate.Metadata.Annotations[RelationshipsLabel] = Relationships;
            }
        }
    }
}
