using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using CommunityToolkit.Aspire.Hosting.Perl.Annotations;
using CommunityToolkit.Aspire.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace CommunityToolkit.Aspire.Hosting.Perl.Tests;

public class AddMojoliciousAppTests
{
    [Fact]
    public async Task AddMojoliciousApp_ConfiguresRunModeDefaults()
    {
        using var temp = new TempDirectory();
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl");

        using var app = builder.Build();
        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();
        var modelResource = Assert.Single(appModel.Resources.OfType<PerlAppResource>());
        var endpoint = Assert.Single(modelResource.Annotations.OfType<EndpointAnnotation>());
        CommandLineArgsCallbackContext argsContext = new([]);

        foreach (var argsAnnotation in modelResource.Annotations.OfType<CommandLineArgsCallbackAnnotation>())
        {
            await argsAnnotation.Callback(argsContext);
        }

        Assert.Equal(OperatingSystem.IsWindows() ? "perl" : "morbo", modelResource.Command);
        Assert.Equal(
            OperatingSystem.IsWindows() ? ["app.pl", "daemon"] : ["app.pl"],
            argsContext.Args);
        Assert.Equal("http", endpoint.Name);
        Assert.Equal("http", endpoint.UriScheme);
        Assert.Equal("127.0.0.1", endpoint.TargetHost);
        Assert.Null(endpoint.TargetPort);
        Assert.Contains(modelResource.Annotations.OfType<PerlMojoliciousAppAnnotation>(), _ => true);

        await LoggingTestHelper.PublishBeforeStartAsync(builder, app);

#pragma warning disable ASPIRECOMMAND001
        if (!OperatingSystem.IsWindows())
        {
            Assert.Contains(
                modelResource.Annotations.OfType<RequiredCommandAnnotation>(),
                annotation => annotation.Command == "morbo");
        }
#pragma warning restore ASPIRECOMMAND001

        var environment = await GetEnvironmentAsync(builder, resource.Resource);
        var listener = Assert.IsType<ReferenceExpression>(environment["MOJO_LISTEN"]);
        Assert.Equal(
            "http://127.0.0.1:{mojo-api.bindings.http.targetPort}",
            listener.ValueExpression);
    }

    [Fact]
    public async Task AddMojoliciousApp_ConfiguresPublishModeDefaults()
    {
        using var temp = new TempDirectory();
        var builder = DistributedApplication.CreateBuilder(["--publisher", "manifest"]);
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl");

        using var app = builder.Build();
        var endpoint = Assert.Single(resource.Resource.Annotations.OfType<EndpointAnnotation>());

        Assert.Equal("perl", resource.Resource.Command);
        Assert.Equal("0.0.0.0", endpoint.TargetHost);
        Assert.Equal(3000, endpoint.TargetPort);
#pragma warning disable ASPIRECOMMAND001
        Assert.DoesNotContain(
            resource.Resource.Annotations.OfType<RequiredCommandAnnotation>(),
            annotation => annotation.Command == "morbo");
#pragma warning restore ASPIRECOMMAND001

        var environment = await GetEnvironmentAsync(builder, resource.Resource);
        var listener = Assert.IsType<ReferenceExpression>(environment["MOJO_LISTEN"]);
        Assert.Equal(
            "http://0.0.0.0:{mojo-api.bindings.http.targetPort}",
            listener.ValueExpression);
    }

    [Fact]
    public async Task AddMojoliciousApp_UsesCustomizedRunModeEndpoint()
    {
        using var temp = new TempDirectory();
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithEndpoint("http", endpoint =>
            {
                endpoint.TargetHost = "0.0.0.0";
                endpoint.UriScheme = "https";
            });

        using var app = builder.Build();
        await LoggingTestHelper.PublishBeforeStartAsync(builder, app);
        var environment = await GetEnvironmentAsync(builder, resource.Resource);

        var listener = Assert.IsType<ReferenceExpression>(environment["MOJO_LISTEN"]);
        Assert.Equal(
            "https://0.0.0.0:{mojo-api.bindings.http.targetPort}",
            listener.ValueExpression);
    }

    [Fact]
    public async Task AddMojoliciousApp_WithLocalLib_AddsMorboDirectoryToPath()
    {
        using var temp = new TempDirectory();
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithLocalLib("vendor/perl5");

        using var app = builder.Build();
        await LoggingTestHelper.PublishBeforeStartAsync(builder, app);
        var environment = await GetEnvironmentAsync(builder, resource.Resource);
        var expectedBin = Path.Combine(temp.Path, "vendor", "perl5", "bin");

        if (OperatingSystem.IsWindows())
        {
            Assert.DoesNotContain("PATH", environment.Keys);
        }
        else
        {
            var path = Assert.IsType<string>(environment["PATH"]);
            Assert.True(
                path.StartsWith($"{expectedBin}{Path.PathSeparator}", StringComparison.Ordinal) ||
                path.Equals(expectedBin, StringComparison.Ordinal),
                $"Expected PATH to start with '{expectedBin}', actual value: '{path}'.");
        }
    }

    [Fact]
    public async Task AddMojoliciousApp_WithCarton_UsesDefaultLocalBin()
    {
        using var temp = new TempDirectory();
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithCarton();

        using var app = builder.Build();
        await LoggingTestHelper.PublishBeforeStartAsync(builder, app);
        var environment = await GetEnvironmentAsync(builder, resource.Resource);

        if (OperatingSystem.IsWindows())
        {
            Assert.DoesNotContain("PATH", environment.Keys);
        }
        else
        {
            Assert.StartsWith(
                Path.Combine(temp.Path, "local", "bin"),
                Assert.IsType<string>(environment["PATH"]),
                StringComparison.Ordinal);
        }
    }

    [Fact, RequiresLinux]
    public void ResolveMojoliciousExecutable_PrefersLocalLibExecutable()
    {
        using var temp = new TempDirectory();
        var binDirectory = Directory.CreateDirectory(Path.Combine(temp.Path, "vendor", "perl5", "bin"));
        var executablePath = Path.Combine(binDirectory.FullName, "morbo");
        File.WriteAllText(executablePath, string.Empty);
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithLocalLib("vendor/perl5");

        Assert.Equal(
            executablePath,
            PerlAppResourceBuilderExtensions.ResolveMojoliciousExecutable(resource.Resource));
    }

    [Fact, RequiresLinux]
    public async Task AddMojoliciousApp_WithPerlbrewAndLocalLib_PutsLocalBinFirst()
    {
        using var temp = new TempDirectory();
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithLocalLib("vendor/perl5")
            .WithPerlbrew("5.38.0", perlbrewRoot: "/opt/perlbrew");

        using var app = builder.Build();
        await LoggingTestHelper.PublishBeforeStartAsync(builder, app);
        var environment = await GetEnvironmentAsync(builder, resource.Resource);
        var pathEntries = Assert.IsType<string>(environment["PATH"])
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var localBin = Path.Combine(temp.Path, "vendor", "perl5", "bin");
        var perlbrewBin = Path.Combine("/opt/perlbrew", "perls", "perl-5.38.0", "bin");

        Assert.True(
            Array.IndexOf(pathEntries, localBin) < Array.IndexOf(pathEntries, perlbrewBin),
            $"Expected '{localBin}' before '{perlbrewBin}' in PATH.");
    }

    [Fact, RequiresLinux]
    public void ResolveMojoliciousExecutable_PrefersLocalLibOverPerlbrew()
    {
        using var temp = new TempDirectory();
        var localBin = Directory.CreateDirectory(Path.Combine(temp.Path, "local", "bin")).FullName;
        var localMorbo = Path.Combine(localBin, "morbo");
        File.WriteAllText(localMorbo, string.Empty);
        var perlbrewRoot = Path.Combine(temp.Path, "perlbrew");
        var perlbrewBin = Directory.CreateDirectory(
            Path.Combine(perlbrewRoot, "perls", "perl-5.38.0", "bin")).FullName;
        File.WriteAllText(Path.Combine(perlbrewBin, "morbo"), string.Empty);
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithPerlbrew("5.38.0", perlbrewRoot)
            .WithLocalLib();

        Assert.Equal(
            localMorbo,
            PerlAppResourceBuilderExtensions.ResolveMojoliciousExecutable(resource.Resource));
    }

    [Fact, RequiresLinux]
    public async Task AddMojoliciousApp_ResolvesMorboCreatedAfterModelBuild()
    {
        using var temp = new TempDirectory();
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithLocalLib();
        using var app = builder.Build();

        Assert.Equal("morbo", resource.Resource.Command);
        var morbo = Path.Combine(temp.Path, "local", "bin", "morbo");
        Directory.CreateDirectory(Path.GetDirectoryName(morbo)!);
        File.WriteAllText(morbo, string.Empty);

        _ = await GetEnvironmentAsync(builder, resource.Resource);

        Assert.Equal(morbo, resource.Resource.Command);
    }

    [Fact, RequiresLinux]
    public async Task AddMojoliciousApp_WithMojoliciousInstaller_DoesNotRequireAmbientMorbo()
    {
        using var temp = new TempDirectory();
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithPackage("Mojolicious::Lite");
        using var app = builder.Build();

        await LoggingTestHelper.PublishBeforeStartAsync(builder, app);

#pragma warning disable ASPIRECOMMAND001
        Assert.DoesNotContain(
            resource.Resource.Annotations.OfType<RequiredCommandAnnotation>(),
            annotation => annotation.Command.EndsWith("morbo", StringComparison.Ordinal));
#pragma warning restore ASPIRECOMMAND001
    }

    [Theory, RequiresLinux]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AddMojoliciousApp_WithoutIsolatedMorbo_RequiresMorboOnPath(bool usePerlbrew)
    {
        using var temp = new TempDirectory();
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl");

        if (usePerlbrew)
        {
            resource.WithPerlbrew("5.38.0", perlbrewRoot: Path.Combine(temp.Path, "perlbrew"));
        }
        else
        {
            resource.WithLocalLib("vendor/perl5");
        }

        using var app = builder.Build();
        await LoggingTestHelper.PublishBeforeStartAsync(builder, app);

#pragma warning disable ASPIRECOMMAND001
        var morboRequirement = Assert.Single(
            resource.Resource.Annotations.OfType<RequiredCommandAnnotation>(),
            annotation => annotation.Command.EndsWith("morbo", StringComparison.Ordinal));
#pragma warning restore ASPIRECOMMAND001

        Assert.Equal("morbo", morboRequirement.Command);
    }

    [Fact, RequiresLinux]
    public async Task AddMojoliciousApp_WithInstaller_BeforeResourceStartedDoesNotBlockOnInstaller()
    {
        using var temp = new TempDirectory();
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithCpanMinus()
            .WithPackage("Mojolicious::Lite")
            .WithLocalLib();
        using var app = builder.Build();

        await LoggingTestHelper.PublishBeforeStartAsync(builder, app);

        Assert.Contains(
            resource.Resource.Annotations.OfType<WaitAnnotation>(),
            wait => wait.WaitType == WaitType.WaitForCompletion);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await builder.Eventing.PublishAsync(
            new BeforeResourceStartedEvent(resource.Resource, app.Services),
            cts.Token);
    }

    [Fact, RequiresLinux]
    public async Task AddMojoliciousApp_ResolvesMorboInstalledAfterBeforeResourceStarted()
    {
        using var temp = new TempDirectory();
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithCpanMinus()
            .WithPackage("Mojolicious::Lite")
            .WithLocalLib();
        using var app = builder.Build();

        await LoggingTestHelper.PublishBeforeStartAsync(builder, app);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await builder.Eventing.PublishAsync(
            new BeforeResourceStartedEvent(resource.Resource, app.Services),
            cts.Token);

        var morbo = Path.Combine(temp.Path, "local", "bin", "morbo");
        Directory.CreateDirectory(Path.GetDirectoryName(morbo)!);
        File.WriteAllText(morbo, string.Empty);

        _ = await GetEnvironmentAsync(builder, resource.Resource);
        CommandLineArgsCallbackContext argsContext = new([]);
        foreach (var argsAnnotation in resource.Resource.Annotations.OfType<CommandLineArgsCallbackAnnotation>())
        {
            await argsAnnotation.Callback(argsContext);
        }

        Assert.Equal(morbo, resource.Resource.Command);
    }

    [Fact, RequiresLinux]
    public async Task AddMojoliciousApp_WithCustomCommand_PreservesCallerCommand()
    {
        using var temp = new TempDirectory();
        var morbo = Path.Combine(temp.Path, "local", "bin", "morbo");
        Directory.CreateDirectory(Path.GetDirectoryName(morbo)!);
        File.WriteAllText(morbo, string.Empty);
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithLocalLib()
            .WithCommand("/custom/morbo");

        using var app = builder.Build();
        await LoggingTestHelper.PublishBeforeStartAsync(builder, app);
        _ = await GetEnvironmentAsync(builder, resource.Resource);

        Assert.Equal("/custom/morbo", resource.Resource.Command);
    }

    [Fact, RequiresLinux]
    public async Task AddMojoliciousApp_WithPerlbrewAndLocalLib_RunsMorboWithPerlbrewInterpreter()
    {
        using var temp = new TempDirectory();
        var localMorbo = Path.Combine(temp.Path, "local", "bin", "morbo");
        Directory.CreateDirectory(Path.GetDirectoryName(localMorbo)!);
        File.WriteAllText(localMorbo, string.Empty);
        var perlbrewRoot = Path.Combine(temp.Path, "perlbrew");
        var expectedPerl = Path.Combine(perlbrewRoot, "perls", "perl-5.38.0", "bin", "perl");
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithLocalLib()
            .WithPerlbrew("5.38.0", perlbrewRoot)
            .WithArgs("-w", "lib");

        using var app = builder.Build();
        await LoggingTestHelper.PublishBeforeStartAsync(builder, app);
        _ = await GetEnvironmentAsync(builder, resource.Resource);

        CommandLineArgsCallbackContext argsContext = new([]);
        foreach (var argsAnnotation in resource.Resource.Annotations.OfType<CommandLineArgsCallbackAnnotation>())
        {
            await argsAnnotation.Callback(argsContext);
        }

        Assert.Equal(expectedPerl, resource.Resource.Command);
        Assert.Equal([localMorbo, "app.pl", "-w", "lib"], argsContext.Args);
    }

    [Fact, RequiresLinux]
    public async Task AddMojoliciousApp_WithPerlbrewAndAmbientMorbo_UsesPerlSearchFlag()
    {
        using var temp = new TempDirectory();
        var perlbrewRoot = Path.Combine(temp.Path, "perlbrew");
        var expectedPerl = Path.Combine(perlbrewRoot, "perls", "perl-5.38.0", "bin", "perl");
        var builder = DistributedApplication.CreateBuilder();
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithPerlbrew("5.38.0", perlbrewRoot)
            .WithArgs("-w", "lib");

        using var app = builder.Build();
        await LoggingTestHelper.PublishBeforeStartAsync(builder, app);
        _ = await GetEnvironmentAsync(builder, resource.Resource);

        CommandLineArgsCallbackContext argsContext = new([]);
        foreach (var argsAnnotation in resource.Resource.Annotations.OfType<CommandLineArgsCallbackAnnotation>())
        {
            await argsAnnotation.Callback(argsContext);
        }

        Assert.Equal(expectedPerl, resource.Resource.Command);
        Assert.Equal(["-S", "morbo", "app.pl", "-w", "lib"], argsContext.Args);
    }

    [Theory, RequiresLinux]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AddMojoliciousApp_WithLocalLibAndStructuredPath_PreservesStructuredValue(bool useReferenceExpression)
    {
        using var temp = new TempDirectory();
        var builder = DistributedApplication.CreateBuilder();
        var extraPath = builder.AddParameter("extra-path", "/custom/bin");
        var resource = builder.AddMojoliciousApp("mojo-api", temp.Path, "app.pl")
            .WithLocalLib("vendor/perl5");

        var separator = Path.PathSeparator.ToString();

        if (useReferenceExpression)
        {
            resource.WithEnvironment("PATH", ReferenceExpression.Create($"{extraPath}{separator}/usr/bin"));
        }
        else
        {
            resource.WithEnvironment("PATH", extraPath);
        }

        using var app = builder.Build();
        await LoggingTestHelper.PublishBeforeStartAsync(builder, app);
        var environment = await GetEnvironmentAsync(builder, resource.Resource);
        var resolvedPath = environment["PATH"] switch
        {
            string s => s,
            IValueProvider provider => await provider.GetValueAsync(TestContext.Current.CancellationToken),
            _ => throw new InvalidOperationException($"Unexpected PATH value type: {environment["PATH"]?.GetType().FullName}")
        };
        var expectedBin = Path.Combine(temp.Path, "vendor", "perl5", "bin");
        var expectedPath = useReferenceExpression
            ? $"{expectedBin}{Path.PathSeparator}/custom/bin{Path.PathSeparator}/usr/bin"
            : $"{expectedBin}{Path.PathSeparator}/custom/bin";

        Assert.Equal(expectedPath, resolvedPath);
    }

    [Fact]
    public void AddMojoliciousApp_ValidatesArguments()
    {
        IDistributedApplicationBuilder nullBuilder = null!;

        Assert.Throws<ArgumentNullException>(() =>
            nullBuilder.AddMojoliciousApp("mojo-api", "api", "app.pl"));

        var builder = DistributedApplication.CreateBuilder();
        Assert.Throws<ArgumentNullException>(() =>
            builder.AddMojoliciousApp(null!, "api", "app.pl"));
        Assert.Throws<ArgumentException>(() =>
            builder.AddMojoliciousApp(string.Empty, "api", "app.pl"));
        Assert.Throws<ArgumentNullException>(() =>
            builder.AddMojoliciousApp("mojo-api", null!, "app.pl"));
        Assert.Throws<ArgumentNullException>(() =>
            builder.AddMojoliciousApp("mojo-api", "api", null!));
        Assert.Throws<ArgumentException>(() =>
            builder.AddMojoliciousApp("mojo-api", "api", ""));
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
}
