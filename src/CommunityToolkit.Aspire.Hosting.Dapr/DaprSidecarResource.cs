// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Aspire.Hosting.ApplicationModel;

namespace CommunityToolkit.Aspire.Hosting.Dapr;

/// <summary>
/// Represents a Dapr sidecar resource.
/// </summary>
internal sealed class DaprSidecarResource(string name) : Resource(name), IDaprSidecarResource
{
    /// <summary>
    /// Gets the name of the health check that reports the readiness of the Dapr CLI process running this sidecar.
    /// </summary>
    public string HealthCheckKey => $"{Name}_dapr_sidecar_check";

    /// <summary>
    /// Gets or sets the executable resource that runs this sidecar via the Dapr CLI, once it has been created.
    /// </summary>
    public ExecutableResource? CliResource { get; set; }
}
