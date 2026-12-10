# Container image maintenance

This independent C# app and solution are engineering tooling, not shipped packages.
They do not load or execute integrations or AppHosts. Nothing is added to the main solution.
Run these commands from the repository root using the SDK in `global.json`:

```shell
dotnet build eng/container-images/ContainerImages.slnx
dotnet run --project eng/container-images/ContainerImages.Tests
dotnet run --project eng/container-images/ContainerImages -- validate --root .
dotnet run --project eng/container-images/ContainerImages -- check --root . --report image-report.md --release-lines release-lines.md
dotnet run --project eng/container-images/ContainerImages -- update --root . --report image-report.md
```

`validate` checks source conventions and policy without network access.
`check` is a registry-backed dry run. `update` performs the same resolution before
rewriting any source. Reports include updates, unchanged images, rejected candidates,
explicit exclusions and newer release lines. Registry errors fail the run rather than appearing as
"already current"; a failed lookup cannot publish a partial update PR.
`--release-lines` writes the tracking-issue body, or an empty file when none are found.

## Metadata and update policy

Each tagged image lives in a matching `*ContainerImageTags.cs` file containing an
internal static class with exactly three public string constants: `Registry`,
`Image`, `Tag`, in that order. Values must be nonempty literals, not references
to another holder. Roslyn reads and rewrites syntax, preserving surrounding source
and updating value-only tag summaries used by inherited XML documentation.
The convention check also rejects literal defaults in image builder calls and
`ContainerImageAnnotation` initializers. It is not a full dataflow analysis:
reviewers must still reject defaults hidden behind unrelated helpers or properties.

- Select the numerically highest compatible published tag, never registry list order.
- Stay within the current major, and the current minor for `0.x`.
- Preserve upstream precision, `v` prefixes and suffixes such as `-alpine` and `-latest`.
  This does not migrate partial/rolling tags to immutable releases or detect retags.
- Compare K3s build revisions numerically; keep kubectl on the selected server minor.
- Select a common tag across Flare's four images and across vLLM/ROCm.
- Verify derived k6 `-with-browser`, SurrealDb `-dev` and Ollama `-rocm` tags.
- Before updating, retain every runnable platform advertised by the current image
  (including variants). Read Docker Hub's upstream tag/platform metadata to avoid
  consuming anonymous manifest-pull quota; use OCI manifests/config metadata for
  other registries. Never pull layers. This is not a runtime test.
- SFTP's `debian` alias is reported but unchanged. New nonnumeric defaults fail
  validation until an explicit policy is supplied.
- StableDiffusionCpp's five digest pins are excluded until tracking refs are agreed.
  Perl Dockerfile publishing bases, upstream-owned image defaults, Kind's delegated
  node version, test fixtures and infrastructure images are outside this catalog.

`TagPolicy.cs` holds only relationships and exceptions, not a second version catalog.
Add focused offline tests when changing these rules. Public registries use anonymous
OCI/Docker Registry HTTP API access, including Bearer token challenges, paginated
tag lists and bounded retries for throttling/server errors. Registry aliases whose
authentication challenge identifies Docker Hub (such as Redpanda's registry) also
use Hub's public platform metadata. Private registries are not currently supported.

## Newer release lines

Tags beyond the automatic boundary (the next major, or the next minor for `0.x`) are
reported but never applied. For each image or coordinated group, the newest such tag
with the same prefix, suffix and precision is verified with the same derived-variant
and baseline-platform checks as automatic updates (up to 10 candidates). Release
candidates and other suffixes are ignored. Results appear in the report and in one
rolling issue, "Container images: newer release lines available". Maintainers update
these defaults manually after reviewing upstream release notes.

## Workflows

`container-images-ci.yml` independently builds/tests on Linux and Windows and checks
the actual repository catalog on Hosting source changes. It never needs a registry
or Docker. `container-images-update.yml` runs Mondays at 04:23 UTC and supports a
manual dry run (the manual default).

The updater runs with read-only permissions. Only its allowlisted source patch and
report pass to a separate write-enabled job, which creates or refreshes
`automation/container-images`. No diff means no PR. A closed, unmerged update PR
pauses future publication until a manual run sets `resume=true`; there is no auto-merge.
Publication refuses to overwrite an update branch containing unexpected commits.
Existing maintainer-written PR content is preserved outside bot-managed blocks.
The report lists checks performed and explicitly notes that integration builds and
runtime tests were not run by the updater.

After every successful scan, including dry runs and paused updates, a separate job with
only `issues: write` maintains the release-line issue. It creates the issue when needed,
replaces its body when results change, and closes it when none remain. It only manages
open issues created by `github-actions[bot]` that contain its hidden marker.

No hosted bot account, organization installation, PAT or registry secret is needed.
Enable **Allow GitHub Actions to create and approve pull requests** in repository
Actions settings; organization policy must permit this. PRs created/updated with
`GITHUB_TOKEN` require a maintainer to **Approve workflows to run** for integration CI.
This intentionally avoids a GitHub App/PAT solely to trigger CI unattended.

Optionally set repository variable `CONTAINER_IMAGES_ISSUE` to an approved maintenance
issue number. Otherwise the PR records scheduled maintenance as its issue context,
following the release-housekeeping workflow precedent. Maintainers should agree this
same-repository automation exception to the contributor fork/issue template before
enabling the schedule. Image changes affect shipped packages, so the workflow does
not apply `skip-nuget-publish`.
