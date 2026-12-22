using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using CommunityToolkit.Aspire.Hosting.Perl;
using CommunityToolkit.Aspire.Hosting.Perl.Annotations;
using CommunityToolkit.Aspire.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace CommunityToolkit.Aspire.Hosting.Perl.Tests;

public class WithEntrypointTests
{
    public static TheoryData<EntrypointType, string, string, string[]> EntrypointCases => new()
    {
        { EntrypointType.Script, "worker.pl", "perl", ["-s", "worker.pl", "--after"] },
        { EntrypointType.Module, "MyApp::Worker", "perl", ["-MMyApp::Worker", "-e", "MyApp::Worker->run()", "--after"] },
        { EntrypointType.API, "server.pl", "perl", ["server.pl", "daemon", "--after"] },
        { EntrypointType.Executable, "perl-worker", "perl-worker", ["--after"] },
    };

    [Theory]
    [MemberData(nameof(EntrypointCases))]
    public async Task WithEntrypoint_ConfiguresLatestEntrypointAndPreservesLaterArgs(
        EntrypointType entrypointType,
        string entrypoint,
        string expectedCommand,
        string[] expectedArgs)
    {
        var builder = DistributedApplication.CreateBuilder();
        var app = builder.AddPerlScript("perl-app", "app", "app.pl")
            .WithArgs("--before")
            .WithEntrypoint(entrypointType, entrypoint)
            .WithArgs("--after");

        using var distributedApp = builder.Build();
        var resource = distributedApp.Services
            .GetRequiredService<DistributedApplicationModel>()
            .Resources
            .OfType<PerlAppResource>()
            .Single();

        Assert.Equal(expectedCommand, resource.Command);
        var annotation = Assert.Single(resource.Annotations.OfType<PerlEntrypointAnnotation>());
        Assert.Equal(entrypointType, annotation.Type);
        Assert.Equal(entrypoint, annotation.Entrypoint);
        var actualArgs = await ResolveArgumentsAsync(resource);
        Assert.Equal(expectedArgs, actualArgs);
        Assert.DoesNotContain("--before", actualArgs);
    }

    [Fact]
    public async Task WithEntrypoint_CalledTwiceUsesLastEntrypoint()
    {
        var builder = DistributedApplication.CreateBuilder();
        var app = builder.AddPerlScript("perl-app", "app", "app.pl")
            .WithEntrypoint(EntrypointType.Module, "MyApp::First")
            .WithEntrypoint(EntrypointType.Script, "worker.pl")
            .WithArgs("--verbose");

        using var distributedApp = builder.Build();
        var annotation = Assert.Single(app.Resource.Annotations.OfType<PerlEntrypointAnnotation>());

        Assert.Equal(EntrypointType.Script, annotation.Type);
        Assert.Equal("worker.pl", annotation.Entrypoint);
        Assert.Equal("perl", app.Resource.Command);
        Assert.Equal(["-s", "worker.pl", "--verbose"], await ResolveArgumentsAsync(app.Resource));
    }

    [Fact]
    public void WithEntrypoint_ValidatesInputs()
    {
        IResourceBuilder<PerlAppResource> nullBuilder = null!;
        Assert.Throws<ArgumentNullException>(() =>
            nullBuilder.WithEntrypoint(EntrypointType.Script, "worker.pl"));

        var builder = DistributedApplication.CreateBuilder();
        var app = builder.AddPerlScript("perl-app", "app", "app.pl");

        Assert.Throws<ArgumentNullException>(() =>
            app.WithEntrypoint(EntrypointType.Script, null!));
        Assert.Throws<ArgumentException>(() =>
            app.WithEntrypoint(EntrypointType.Script, string.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            app.WithEntrypoint((EntrypointType)999, "worker.pl"));
    }

    [Fact, RequiresLinux]
    public async Task WithEntrypoint_AfterPerlbrewUsesManagedInterpreter()
    {
        var builder = DistributedApplication.CreateBuilder();
        var expectedPerl = Path.Combine(
            "/opt/perlbrew", "perls", "perl-5.38.0", "bin", "perl");
        var app = builder.AddPerlScript("perl-app", "app", "app.pl")
            .WithPerlbrew("5.38.0", perlbrewRoot: "/opt/perlbrew")
            .WithEntrypoint(EntrypointType.Module, "MyApp::Worker");

        using var distributedApp = builder.Build();

        Assert.Equal(expectedPerl, app.Resource.Command);
        Assert.Equal(
            ["-MMyApp::Worker", "-e", "MyApp::Worker->run()"],
            await ResolveArgumentsAsync(app.Resource));
    }

    [Fact, RequiresLinux]
    public void WithPerlbrew_AfterExecutableEntrypointUsesDirectExecutable()
    {
        var builder = DistributedApplication.CreateBuilder();
        var app = builder.AddPerlScript("perl-app", "app", "app.pl")
            .WithEntrypoint(EntrypointType.Executable, "perl-worker")
            .WithPerlbrew("5.38.0", perlbrewRoot: "/opt/perlbrew");

        using var distributedApp = builder.Build();

        Assert.Equal("perl-worker", app.Resource.Command);
    }

    [Fact, RequiresLinux]
    public void WithEntrypoint_ExecutableAfterPerlbrewUsesDirectExecutable()
    {
        var builder = DistributedApplication.CreateBuilder();
        var app = builder.AddPerlScript("perl-app", "app", "app.pl")
            .WithPerlbrew("5.38.0", perlbrewRoot: "/opt/perlbrew")
            .WithEntrypoint(EntrypointType.Executable, "perl-worker");

        using var distributedApp = builder.Build();

        Assert.Equal("perl-worker", app.Resource.Command);
    }

    [Fact]
    public async Task WithEntrypoint_ChangesMojoliciousAppToPerlScript()
    {
        var builder = DistributedApplication.CreateBuilder();
        var app = builder.AddMojoliciousApp("mojo-api", "app", "app.pl")
            .WithEntrypoint(EntrypointType.Script, "worker.pl");

        using var distributedApp = builder.Build();

        Assert.Equal("perl", app.Resource.Command);
        Assert.Equal(["-s", "worker.pl"], await ResolveArgumentsAsync(app.Resource));
    }

    [Fact, RequiresLinux]
    public async Task WithEntrypoint_ChangedMojoliciousAppDoesNotRequireMorbo()
    {
        var builder = DistributedApplication.CreateBuilder();
        var app = builder.AddMojoliciousApp("mojo-api", "app", "app.pl")
            .WithPerlbrew("5.38.0", perlbrewRoot: "/opt/perlbrew")
            .WithEntrypoint(EntrypointType.Script, "worker.pl");

        using var distributedApp = builder.Build();
        await LoggingTestHelper.PublishBeforeStartAsync(builder, distributedApp);

#pragma warning disable ASPIRECOMMAND001
        Assert.DoesNotContain(
            app.Resource.Annotations.OfType<RequiredCommandAnnotation>(),
            annotation => annotation.Command.EndsWith(
                "morbo",
                StringComparison.Ordinal));
#pragma warning restore ASPIRECOMMAND001
    }

    [Fact, RequiresLinux]
    public async Task WithEntrypoint_ExecutableMorboDoesNotResolveMojoliciousDefault()
    {
        using var temp = new TempDirectory();
        var localMorbo = Path.Combine(temp.Path, "local", "bin", "morbo");
        Directory.CreateDirectory(Path.GetDirectoryName(localMorbo)!);
        File.WriteAllText(localMorbo, string.Empty);
        var builder = DistributedApplication.CreateBuilder();
        var app = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithLocalLib()
            .WithEntrypoint(EntrypointType.Executable, "morbo");
        using var distributedApp = builder.Build();

        _ = await GetEnvironmentAsync(builder, app.Resource);

        Assert.Equal("morbo", app.Resource.Command);
    }

    [Fact, RequiresLinux]
    public async Task WithEntrypoint_PreservesMojoliciousAndPerlbrewRunConfiguration()
    {
        using var temp = new TempDirectory();
        var localMorbo = Path.Combine(temp.Path, "local", "bin", "morbo");
        Directory.CreateDirectory(Path.GetDirectoryName(localMorbo)!);
        File.WriteAllText(localMorbo, string.Empty);
        var perlbrewRoot = Path.Combine(temp.Path, "perlbrew");
        var expectedPerl = Path.Combine(
            perlbrewRoot, "perls", "perl-5.38.0", "bin", "perl");
        var builder = DistributedApplication.CreateBuilder();
        var app = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithLocalLib()
            .WithPerlbrew("5.38.0", perlbrewRoot)
            .WithEntrypoint(EntrypointType.API, "server.pl")
            .WithArgs("--verbose");

        using var distributedApp = builder.Build();
        _ = await GetEnvironmentAsync(builder, app.Resource);

        Assert.Equal(expectedPerl, app.Resource.Command);
        Assert.Equal(
            [localMorbo, "server.pl", "--verbose"],
            await ResolveArgumentsAsync(app.Resource));
    }

    [Fact]
    public void WithEntrypoint_IsExportedForPolyglotAppHosts()
    {
        var method = typeof(PerlAppResourceBuilderExtensions)
            .GetMethods()
            .Single(method => method.Name == "WithEntrypoint");

        Assert.Contains(
            method.GetCustomAttributes(inherit: false),
            attribute => attribute.GetType().Name == "AspireExportAttribute");
    }

    private static async Task<Dictionary<string, object>> GetEnvironmentAsync(
        IDistributedApplicationBuilder builder,
        PerlAppResource resource)
    {
        Dictionary<string, object> environment = [];
        EnvironmentCallbackContext context = new(builder.ExecutionContext, environment);

        foreach (var annotation in resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await annotation.Callback(context);
        }

        return environment;
    }

    private static async Task<string[]> ResolveArgumentsAsync(PerlAppResource resource)
    {
        CommandLineArgsCallbackContext context = new([]);
        foreach (var annotation in resource.Annotations.OfType<CommandLineArgsCallbackAnnotation>())
        {
            await annotation.Callback(context);
        }

        return context.Args.Select(argument => Assert.IsType<string>(argument)).ToArray();
    }
}
