// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace CommunityToolkit.Aspire.Hosting.Traefik;

/// <summary>
/// The default container image of oauth2-proxy, which forward-authentication middlewares run between Traefik and an OpenID Connect provider.
/// </summary>
internal static class OAuth2ProxyContainerImageTags
{
    /// <remarks>quay.io</remarks>
    public const string Registry = "quay.io";

    /// <remarks>oauth2-proxy/oauth2-proxy</remarks>
    public const string Image = "oauth2-proxy/oauth2-proxy";

    /// <remarks>v7.15.5</remarks>
    public const string Tag = "v7.15.5";
}
