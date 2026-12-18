# CommunityToolkit.Aspire.MQTTnet

Registers an [MQTTnet](https://github.com/dotnet/MQTTnet) client and its connection options with dependency injection, using Aspire configuration and optional broker connectivity health checks.

## Getting started

Install the client package in your application:

```dotnetcli
dotnet add package CommunityToolkit.Aspire.MQTTnet
```

Register the client in `Program.cs`:

```csharp
builder.AddMQTTnetClient("mqtt");
```

Inject `IMqttClient` and `MqttClientOptions` from the `MQTTnet` namespace. Both are registered as singletons. The integration does not connect automatically, manage subscriptions, or reconnect on your behalf.

```csharp
var result = await client.ConnectAsync(options, cancellationToken);

if (result.ResultCode != MqttClientConnectResultCode.Success)
{
    throw new InvalidOperationException($"MQTT connection rejected: {result.ResultCode}");
}
```

## Configuration

The connection name is used to look up the broker URI in the `ConnectionStrings` section.

```json
{
  "ConnectionStrings": {
    "mqtt": "mqtt://localhost:1883"
  }
}
```

The integration accepts `mqtt://` and `mqtts://` TCP endpoints, defaulting to ports 1883 and 8883 respectively. Paths, queries, fragments, embedded credentials, and port zero are not supported. TLS uses MQTTnet's normal certificate validation unless explicitly customized; `mqtts://` requires TLS.

Use the `Aspire:MQTTnet:Client` section for shared settings, and the nested connection-name section for overrides.

```json
{
  "Aspire": {
    "MQTTnet": {
      "Client": {
        "DisableHealthChecks": false,
        "HealthCheckTimeout": "00:00:05",
        "mqtt": {
          "ClientId": "my-app",
          "Username": "my-user"
        }
      }
    }
  }
}
```

Supply passwords using environment variables, user secrets, or another secret configuration provider. Do not embed passwords in the broker URI.

Settings are applied in this order, with later sources taking precedence: shared settings, named settings, connection string (endpoint only), and the explicit settings delegate. Advanced MQTTnet options can be configured using `ConfigureClientOptions`.

```csharp
builder.AddMQTTnetClient("mqtt", settings =>
{
    settings.ConfigureClientOptions = options =>
    {
        options.WithKeepAlivePeriod(TimeSpan.FromSeconds(30));
    };
});
```

The advanced options delegate may also be invoked for each health probe. It must be repeatable and thread-safe. The integration validates the resulting TCP transport and enforces TLS for `mqtts://`.

## Keyed services

Register multiple independent clients using their connection names as service keys:

```csharp
builder.AddKeyedMQTTnetClient("mqtt1");
builder.AddKeyedMQTTnetClient("mqtt2");
```

Use `[FromKeyedServices("mqtt1")]` on both the `IMqttClient` and `MqttClientOptions` constructor parameters, or resolve them using `GetRequiredKeyedService<T>()`.

## Health checks

The health check attempts a separate MQTT connection to the broker. It uses a unique client ID, a clean session, zero session expiry, and no Last Will. This avoids replacing the application's connection or persisting probe sessions.

It checks broker connectivity and authentication, not whether the application client is connected, subscribed, or successfully processing messages. A broker requiring a specific client ID may reject the probe; in that case, configure the broker accordingly or disable the health check.

Set `DisableHealthChecks` to `true` to disable the probe. `HealthCheckTimeout` defaults to five seconds.

Health checks are named `MQTTnet` for the unkeyed client and `MQTTnet_{connectionName}` for keyed clients. If a name is already used by another MQTTnet health check (ignoring case), a numeric suffix starting at `_2` is appended. DI service keys remain case-sensitive and unchanged.

## AppHost integration

The client works with any compatible MQTT broker. To run Eclipse Mosquitto with Aspire, add the `CommunityToolkit.Aspire.Hosting.Mosquitto` package to your AppHost:

```csharp
var builder = DistributedApplication.CreateBuilder(args);

var mqtt = builder.AddMosquitto("mqtt");

builder.AddDotnetProject("worker", "../MyWorker/MyWorker.csproj")
    .WithReference(mqtt)
    .WaitFor(mqtt);

builder.Build().Run();
```

The project path is relative to the AppHost directory. `WithReference(mqtt)` passes the broker URI as `ConnectionStrings:mqtt`. In the worker, call `builder.AddMQTTnetClient("mqtt")` to consume it.

See the [sample AppHost and worker](https://github.com/CommunityToolkit/Aspire/tree/main/examples/mqttnet) for a publish/subscribe round trip.
