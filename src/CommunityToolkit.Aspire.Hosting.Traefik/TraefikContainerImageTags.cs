// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace CommunityToolkit.Aspire.Hosting.Traefik;

/// <summary>
/// The default container image of Traefik.
/// </summary>
internal static class TraefikContainerImageTags
{
    /// <remarks>docker.io</remarks>
    public const string Registry = "docker.io";

    /// <remarks>library/traefik</remarks>
    public const string Image = "library/traefik";

    /// <remarks>v3.7</remarks>
    public const string Tag = "v3.7";
}
