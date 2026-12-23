# CommunityToolkit.Aspire.Hosting.Ollama library

Provides extension methods and resource definitions for the Aspire AppHost to support running [Ollama](https://ollama.com) containers with support for downloading a model on startup.

It also provides support for running [Open WebUI](https://openwebui.com) to interact with the Ollama container.

## Getting Started

### Install the package

In your AppHost project, install the package using the following command:

```dotnetcli
dotnet add package CommunityToolkit.Aspire.Hosting.Ollama
```

### Example usage

Then, in the _Program.cs_ file of `AppHost`, define an Ollama resource, then call `AddOllama`:

```csharp
var ollama = builder.AddOllama("ollama")
    .WithModel("phi3")
    .WithOpenWebUI();
```

### Upgrading persisted Open WebUI data

The default image moves from `0.11.4` to `0.14.3`. The upstream [v0.13.0](https://github.com/open-webui/open-webui/releases/tag/v0.13.0) and [v0.14.0](https://github.com/open-webui/open-webui/releases/tag/v0.14.0) releases change the database schema.

1. Stop Open WebUI before starting the AppHost with the new image. Back up the entire Open WebUI volume or bind mount at `/app/backend/data` (including the default SQLite database and uploads). If you configured an external database or object store, back those up too.
2. Keep the same data mount and external connections. Start one instance on `0.14.3` and let it finish the startup migrations. Verify that your existing data is accessible before restarting any other instances on `0.14.3`. Do not roll out mixed versions against the same database.
3. If you need to roll back, stop the new instance and restore the pre-upgrade backups before restarting `0.11.4`. Do not point the old image at the migrated database.

See the upstream [update and backup guide](https://docs.openwebui.com/getting-started/updating/) for details.

## Additional Information

https://learn.microsoft.com/dotnet/aspire/community-toolkit/ollama

## Feedback & contributing

https://github.com/CommunityToolkit/Aspire

