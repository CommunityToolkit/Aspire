# CommunityToolkit.Aspire.Hosting.OpenSearch library

Provides extension methods and resource definitions for the Aspire AppHost to support running [OpenSearch](https://opensearch.org) containers.

## Getting Started

### Install the package

In your AppHost project, install the package using the following command:

```dotnetcli
dotnet add package CommunityToolkit.Aspire.Hosting.OpenSearch
```

### Example usage

Then, in the _Program.cs_ file of `AppHost`, add a OpenSearch resource and consume the connection using the following methods:

```csharp
var builder = DistributedApplication.CreateBuilder(args);

var opensearch = builder.AddOpenSearch("opensearch")
                       .WithDataVolume();

var myService = builder.AddProject<Projects.MyService>()
                       .WithReference(opensearch)
                       .WaitFor(opensearch);

builder.Build().Run();
```

The connection string is the cluster URL, `http://{host}:{port}`.

The container is meant for local development: it runs a single node over plain HTTP with the security plugin turned off, so no credentials are needed, and caps the JVM heap at 512 MB. Without `WithDataVolume` or `WithDataBindMount`, indexes live inside the container and are lost when it is removed.

## Feedback & contributing

https://github.com/CommunityToolkit/Aspire
