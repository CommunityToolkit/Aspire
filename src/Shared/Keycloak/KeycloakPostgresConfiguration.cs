using Aspire.Hosting.ApplicationModel;

namespace Aspire.Hosting;

internal static class KeycloakPostgresConfiguration
{
    internal static IResourceBuilder<KeycloakResource> WithPostgresData(
        IResourceBuilder<KeycloakResource> builder,
        IResourceBuilder<IResource> database,
        ReferenceExpression jdbcUrl,
        ReferenceExpression username,
        ReferenceExpression password,
        bool xaEnabled)
    {
        return builder.WithEnvironment("KC_DB", "postgres")
            .WithEnvironment("KC_DB_URL", jdbcUrl)
            .WithEnvironment("KC_DB_USERNAME", username)
            .WithEnvironment("KC_DB_PASSWORD", password)
            .WithEnvironment("KC_TRANSACTION_XA_ENABLED", xaEnabled ? "true" : "false")
            .WaitFor(database);
    }
}
