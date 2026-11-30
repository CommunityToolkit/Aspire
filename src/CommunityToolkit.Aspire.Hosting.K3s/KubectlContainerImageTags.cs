namespace CommunityToolkit.Aspire.Hosting;

internal static class KubectlContainerImageTags
{
    public const string Registry = "docker.io";
    // alpine/kubectl: Alpine-based image with kubectl and /bin/sh, required by the
    // manifest apply script. Tag matches the default k3s server Kubernetes version.
    public const string Image = "alpine/kubectl";
    public const string Tag = "1.36.4";
}
