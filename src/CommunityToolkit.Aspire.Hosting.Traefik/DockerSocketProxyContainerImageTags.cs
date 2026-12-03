// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace CommunityToolkit.Aspire.Hosting.Traefik;

/// <summary>
/// The default container image of the Docker socket proxy, through which a published Traefik reads the Docker API.
/// </summary>
internal static class DockerSocketProxyContainerImageTags
{
    /// <remarks>docker.io</remarks>
    public const string Registry = "docker.io";

    /// <remarks>tecnativa/docker-socket-proxy</remarks>
    public const string Image = "tecnativa/docker-socket-proxy";

    /// <remarks>v0.5.0</remarks>
    public const string Tag = "v0.5.0";
}
