---
name: Container image metadata
description: Authoring and review rules for Hosting container image defaults and the isolated image updater.
applyTo: "src/CommunityToolkit.Aspire.Hosting.*/**/*.cs,eng/container-images/**"
---

# Container image metadata

- Each tagged image has one `internal static class {Role}ContainerImageTags` in a matching `{Role}ContainerImageTags.cs` file beside its integration.
- Its only members are `public const string Registry`, `Image`, and `Tag`, in that order, with nonempty literal values. Registry is a hostname; Image is a repository path, without a registry, tag or digest.
- Give companion/provider images separate holders, even when registry/tag values repeat. Do not mix authentication variables, paths or other settings into these holders.
- Preserve upstream prefixes, precision and suffixes. Do not convert a legitimate upstream tag into SemVer or `latest` for consistency.
- Builders and mutable public settings use the constants for defaults; preserve caller overrides.
- Flare's four holders and vLLM's two holders have coordinated tags. Add/update their policy and relationship checks together.
- Keep k6's browser, SurrealDb's run-mode and Ollama's ROCm derived variants working; update `TagPolicy` when adding derived variants or compatibility relationships.
- StableDiffusionCpp remains digest-pinned and explicitly excluded until tracking references are agreed. Perl publishing bases and Kind's delegated node version are also outside tagged-resource updates.
- Flag new inline defaults, nonliteral/unclassified metadata, mismatched type/file names, extra holder members, or missing updater policy as review findings.
- If changing a value-only XML summary inherited by public APIs, update it along with the constant.
- Run `dotnet run --project eng/container-images/ContainerImages -- validate --root .` for the network-free convention/policy check.
- The updater and its tests belong only to `eng/container-images/ContainerImages.slnx`, not the main solution or integration test matrix.
