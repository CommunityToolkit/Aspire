# Keycloak hosting integration for Azure PostgreSQL

Use this integration to model, configure, and orchestrate Keycloak with Azure Database for PostgreSQL Flexible Server. Keycloak waits for the database to be ready before starting.

## Getting started

Install the integration in your AppHost.

```shell
aspire add CommunityToolkit.Aspire.Hosting.Keycloak.Azure.PostgreSQL
```

## Usage example

```csharp
var db = builder.AddAzurePostgresFlexibleServer("pg")
    .WithPasswordAuthentication()
    .RunAsContainer()
    .AddDatabase("keycloakdb");

builder.AddKeycloak("kc").WithPostgres(db);
```

`RunAsContainer()` uses a local PostgreSQL container during development. When publishing, Keycloak connects to the Azure server with `sslmode=require`. The username and password are passed separately from the JDBC URL.

This overload uses password authentication. For an existing password-enabled server, you can pass the database user's parameters to `WithPostgres(db, username, password)`. Passing credentials to Keycloak does not enable password authentication on the server or create a database user.

Set `xaEnabled: true` to enable XA transactions. They are disabled by default.

## Additional documentation

The [example AppHost](https://github.com/CommunityToolkit/Aspire/tree/main/examples/keycloak-postgres/CommunityToolkit.Aspire.Hosting.Keycloak.Azure.PostgreSQL.AppHost) runs locally with Docker. Deploying the database to Azure requires an Azure subscription.

## Feedback & contributing

[Report an issue or contribute to the Aspire Community Toolkit](https://github.com/CommunityToolkit/Aspire).
