## 💡 Creating an Integration

So, you want to create a new integration for the Aspire Community Toolkit? That's awesome! This guide will walk you through the process of creating a new integration.

First up, make sure you've had a read of the [Contributing guide](../CONTRIBUTING.md) to understand the contribution guidelines, and then familiarise yourself with creating a custom Aspire integration for [hosting](https://aspire.dev/integrations/custom-integrations/hosting-integrations/) or for [clients](https://aspire.dev/integrations/custom-integrations/client-integrations/).

## 📂 Repository Structure

The repository structure for the Aspire Community Toolkit is as follows:

-   `src/` - Contains the source code for the toolkit and where you'll create your integration.
-   `tests/` - Contains the test projects for the toolkit and where you'll create unit and integration tests (where applicable).
-   `examples/` - Contains example projects that demonstrate how to use the integrations.

## 🛠️ Setting up your Development Environment

Be sure to read through the [Setting up your Development Environment](./setup.md) guide to get your environment set up correctly, after all, there are a lot of runtimes and environments that are supported by the toolkit, so setup can be a bit complex!

## 🚀 Getting Started

To create a new integration, you'll need to create a new project in the `src/` directory. The project needs to be prefixed with `CommunityToolkit.Aspire.` and should be named after the integration you're creating, using the naming guidelines from the Aspire team. For example, if you're creating a **Hosting** integration, then the project name should be `CommunityToolkit.Aspire.Hosting.MyIntegration`, whereas if you're creating a **Client** integration, then the project name should be `CommunityToolkit.Aspire.MyIntegration`.

> Note: All integration packages will have the `Aspire.Hosting` NuGet package added as a dependency, as well as some standard MSBuild properties. You can see what is pre-configured in the `Directory.Build.props` file.

## 🔎 Namespaces

To improve discovery of the integration when someone consumes the NuGet package, extension methods for adding the integration should be placed in the `Aspire.Hosting` for hosting integrations or `Microsoft.Extensions.Hosting` for client integrations. For custom resources created in hosting integrations, use the `Aspire.Hosting.ApplicationModel` namespace.

If your integration pulls a container image, put its defaults in an internal static `{Role}ContainerImageTags` class in a matching file, with only `public const string Registry`, `Image`, and `Tag` in that order. Give every companion image its own holder, even when values repeat. Preserve the upstream tag format, prefix, precision and variants; prefer a versioned release over `latest`. A version tag may still be mutable. Digest-only images require an explicit policy rather than conversion to a floating tag.

Run the network-free convention check with `dotnet run --project eng/container-images/ContainerImages -- validate --root .`. The independent [container image updater](../eng/container-images/README.md) maintains compatible defaults weekly; register coordinated releases or derived variants in its policy when adding them.

## 🪧 Example application

To demonstrate how to use the integration, you should create an example application in the `examples/` directory. This should be a simple application that demonstrates the minimal usage of the integration. At minimum there will need to be an AppHost project which uses the integration. This example application will also be used in the integration tests if it's a hosting integration.

## 🧪 Testing

The testing framework used is [`xunit`](https://xunit.net/), and you'll need to create a new test project in the `tests/` directory. The test project should be named `CommunityToolkit.Aspire.Hosting.MyIntegration.Tests` or `CommunityToolkit.Aspire.MyIntegration.Tests` following the same naming guidelines as the integration project. It's easiest to create a **Class Library** project as the `Directory.Build.props` will automatically add the necessary test dependencies.

Asserts can be written using the `Assert` type.

### Unit Tests

Unit tests should be created to test the functionality of the publicly exposed methods and classes in the integration. The `DistributedApplication.CreateBuilder` method should be used to create a stub AppHost builder for testing.

Here's an example test:

```csharp
[Fact]
public void DefaultViteAppUsesNpm()
{
    var builder = DistributedApplication.CreateBuilder();

    builder.AddViteApp("vite");

    using var app = builder.Build();

    var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

    var resource = appModel.Resources.OfType<NodeAppResource>().SingleOrDefault();

    Assert.NotNull(resource);

    Assert.Equal("npm", resource.Command);
}
```

### Integration Tests

If you are creating a hosting integration, it's important to add integration tests that verify the end-to-end functionality of the integration. To do this, add a project reference to your example AppHost project and then inherit your test class from `IClassFixture<AspireIntegrationTestFixture<TExampleAppHost>>` which will inject a `AspireIntegrationTestFixture<TExampleAppHost>` into the constructor of your test class. You can learn more about ClassFixtures in the [xUnit documentation](https://xunit.net/docs/shared-context#class-fixture).

The `AspireIntegrationTestFixture<TExampleAppHost>` object exposes methods such as `CreateHttpClient` to get access to a `HttpClient` that can be used to make requests to the integrations HTTP endpoints (if applicable). It also exposes the `App` property which provides access to the `DistributedApplication` for more advanced testing scenarios.

Here's an example integration test:

```csharp
[Theory]
[InlineData("vite-demo")]
[InlineData("yarn-demo")]
[InlineData("pnpm-demo")]
public async Task ResourceStartsAndRespondsOk(string appName)
{
    var httpClient = fixture.CreateHttpClient(appName);

    await fixture.App.WaitForTextAsync("VITE", appName).WaitAsync(TimeSpan.FromSeconds(30));

    var response = await httpClient.GetAsync("/");

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
}
```

#### Docker and CI

GitHub Actions Windows runners do not support Linux container images, so if your integration will require a container image it needs to be marked with a `[RequiresDocker]` attribute. This will dynamically add a _Trait_ (category) to the test that can be used to filter tests in the CI pipeline.

#### Waiting for the resource to start

If the resource your integration exposes does not integrate into the Aspire health check model, you may need to parse its logs to determine when it is ready to accept requests. To do this, use the `WaitForTextAsync` extension method on the `DistributionApplication` object to wait for a specific message to appear in the logs. Do note that this method is marked with `CTASPIRE001` so you will need to disable that warning where you use it. You can learn more about `CTASPIRE001` in the [Diagnostics documentation](./diagnostics.md).

### Adding Tests to the CI pipeline

The reusable `.github/workflows/tests.yaml` workflow generates its matrix from the test projects in the repository. Run `./eng/testing/generate-test-list-for-workflow.sh --json` to verify that a new test project is discovered before opening a pull request.

## 📃 Documentation

You'll need to add a `README.md` file to the folder your integration is created in, this will be used in the NuGet package that is generated. This should be a high level overview of the integration and does not need to be a complete doc set.

For the complete docs, you'll need to create a PR to the [`microsoft/aspire.dev`](https://github.com/microsoft/aspire.dev) repository. This will be reviewed by the docs owners and merged into the main docs for Aspire. The aspire.dev repository has an agent that can scaffold out a docs page from the README to help speed up your work.

Lastly, update the `README.md` in the root of this repository to include your new integration in the table of integrations.

## 📦 NuGet Packaging

Your integration will be automatically packaged as a NuGet package when a PR is created and added as an artifact to the CI job (assuming it builds!), allowing you to test it in other projects while it is being reviewed. Once reviewed it will move through the release workflow that the maintainers have set up. You can learn more about that in the [versioning documentation](./versioning.md).

### 💡 NuGet Package metadata

Most of the NuGet metadata will be automatically added to the generated nuspec file during the packaging process in the CI pipeline but there are two pieces of metadata that you will need to add manually to the csproj file for your integration:

-   `Description` - A short description of the integration.
-   `AdditionalTags` - A space-separated list of tags that describe the integration (some tags are added by default, such as `aspire`, use this to add more specific tags for your integration). Ensure to add the integration type (`client` or `hosting`) as a tag so the integration can be easily discovered in the Visual Studio tooling for Aspire.

Here's an example from the OllamaSharp integration:

```xml
  <PropertyGroup>
    <Description>An Aspire client integration for the OllamaSharp library.</Description>
    <AdditionalPackageTags>ollama ai ollamasharp</AdditionalPackageTags>
  </PropertyGroup>
```

## 🎉 You're done

That's it! You've created a new integration for the Aspire Community Toolkit. If you have any questions or need help, feel free to reach out to the maintainers or the community on GitHub Discussions.
