// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Aspire.Hosting;

// The read-only Docker socket proxy WithResourceGraph adds. Not released with the Flare images, so it keeps its own tag.
internal static class FlareDockerProxyContainerImageTags
{
    /// <summary>docker.io</summary>
    public const string Registry = "docker.io";

    /// <summary>tecnativa/docker-socket-proxy</summary>
    public const string Image = "tecnativa/docker-socket-proxy";

    /// <summary>3.4</summary>
    public const string Tag = "3.4";
}
