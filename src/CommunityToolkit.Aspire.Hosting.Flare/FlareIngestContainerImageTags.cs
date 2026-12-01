// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Aspire.Hosting;

// The four Flare images (ingest, API, alert worker and dashboard) are released in lockstep and must share a tag.
internal static class FlareIngestContainerImageTags
{
    /// <summary>docker.io</summary>
    public const string Registry = "docker.io";

    /// <summary>apardev/flare-ingest</summary>
    public const string Image = "apardev/flare-ingest";

    /// <summary>0.6</summary>
    public const string Tag = "0.6";
}
