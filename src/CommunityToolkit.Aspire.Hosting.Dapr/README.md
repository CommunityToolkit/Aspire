# CommunityToolkit.Aspire.Hosting.Dapr library

Provides extension methods and resource definitions for an Aspire AppHost to configure Dapr resources.

## Getting started

### Install the package

In your AppHost project, install the Aspire Dapr Hosting library with [NuGet](https://www.nuget.org):

```dotnetcli
dotnet add package CommunityToolkit.Aspire.Hosting.Dapr
```

## Usage example

Then, in the _Program.cs_ file of `AppHost`, add Dapr resources and consume the connection using the following methods:

```csharp
var builder = DistributedApplication.CreateBuilder(args);

var stateStore = builder.AddDaprStateStore("statestore");
var pubSub = builder.AddDaprPubSub("pubsub");

builder.AddProject<Projects.MyApp>("myapp")
       .WithDaprSidecar()
       .WithReference(stateStore)
       .WithReference(pubSub);

builder.Build().Run();
```

## Additional documentation

https://dapr.io/

## Notes

Note that Aspire is only tested for compatibility with the most recently stable version of Dapr.
Currently 1.15.3 for the Dapr runtime and 1.15.0 for the Dapr CLI.

Each Dapr sidecar reports health via its `/v1.0/healthz` endpoint, so you can use `WaitForResourceHealthyAsync` on the `{resource}-dapr-cli` resource to wait until the sidecar is ready.

### Troubleshooting

- **Redis components fail to initialize**: Aspire's Redis resource serves TLS when a developer certificate is available, but Dapr's Redis components connect in plaintext by default. Use `WithoutHttpsCertificate()` on the Redis resource, or configure the component for TLS.
- **Service invocation fails**: Dapr's default mDNS name resolution can be unreliable on Windows, VPNs, and CI. Set `DaprSidecarOptions.Config` to a Dapr configuration that uses the [SQLite name resolver](https://docs.dapr.io/reference/components-reference/supported-name-resolution/nr-sqlite/). See the [Dapr example](https://github.com/CommunityToolkit/Aspire/tree/main/examples/dapr) for a sample configuration.

## Feedback & contributing

https://github.com/dotnet/aspire
