namespace CommunityToolkit.Aspire.Hosting.VLLM;

// The AMD ROCm image is published separately using the same release tags as the default vLLM image.
internal static class VLLMRocmContainerImageTags
{
    /// <summary>docker.io</summary>
    public const string Registry = "docker.io";

    /// <summary>vllm/vllm-openai-rocm</summary>
    public const string Image = "vllm/vllm-openai-rocm";

    /// <summary>v0.33.0</summary>
    public const string Tag = "v0.33.0";
}
