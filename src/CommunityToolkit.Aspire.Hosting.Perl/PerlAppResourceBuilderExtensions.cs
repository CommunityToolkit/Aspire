using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using CommunityToolkit.Aspire.Hosting.Perl;
using CommunityToolkit.Aspire.Hosting.Perl.Annotations;
using CommunityToolkit.Aspire.Hosting.Perl.Services;
using System.Diagnostics.CodeAnalysis;

namespace Aspire.Hosting;

/// <summary>
/// Extension methods for adding Perl application resources to the application model.
/// </summary>
public static partial class PerlAppResourceBuilderExtensions
{
    private const PerlPackageManager DefaultPackageManager = PerlPackageManager.Cpan;
    private const string MojoliciousHttpEndpointName = "http";
    private const int MojoliciousTargetPort = 3000;

    /// <summary>
    /// Adds a Perl script resource (worker, CLI tool, background service) to the application model.
    /// </summary>
    /// <param name="builder">The <see cref="IDistributedApplicationBuilder"/> to add the resource to.</param>
    /// <param name="resourceName">The name of the resource.</param>
    /// <param name="appDirectory">
    /// The path to the directory containing the Perl script. Resolved relative to the AppHost
    /// project directory; becomes the resource's working directory and the anchor for all relative
    /// path resolution (script path, <c>WithLocalLib</c>, cpanfile discovery).
    /// </param>
    /// <param name="scriptName">
    /// The path to the script relative to <paramref name="appDirectory"/>.
    /// Do not include the <paramref name="appDirectory"/> prefix — the script is resolved
    /// relative to <paramref name="appDirectory"/> automatically.
    /// </param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>
    /// <para>
    /// This method executes a Perl script directly using <c>perl -s scriptName</c>.
    /// The working directory is set to <paramref name="appDirectory"/> and all relative paths
    /// (including <c>WithLocalLib</c> and cpanfile discovery) resolve against it.
    /// </para>
    /// </remarks>
    /// <example>
    /// For your AppHost / Application Model, you'd add a Perl script like this:
    /// <code lang="csharp">
    /// var builder = DistributedApplication.CreateBuilder(args);
    ///
    /// builder.AddPerlScript("my-worker", "../scripts", "Worker.pl");
    ///
    /// builder.Build().Run();
    /// </code>
    /// </example>
    [AspireExport]
    public static IResourceBuilder<PerlAppResource> AddPerlScript(
        this IDistributedApplicationBuilder builder, [ResourceName] string resourceName, string appDirectory, string scriptName)
        => AddPerlAppCore(builder, resourceName, appDirectory, EntrypointType.Script, scriptName);

    /// <summary>
    /// Adds a Perl API server resource (e.g., Mojolicious, Dancer2) to the application model.
    /// Passes the <c>daemon</c> subcommand so HTTP frameworks start a listener.
    /// </summary>
    /// <param name="builder">The <see cref="IDistributedApplicationBuilder"/> to add the resource to.</param>
    /// <param name="resourceName">The name of the resource.</param>
    /// <param name="appDirectory">
    /// The path to the directory containing the Perl script. Resolved relative to the AppHost
    /// project directory; becomes the resource's working directory and the anchor for all relative
    /// path resolution (script path, <c>WithLocalLib</c>, cpanfile discovery).
    /// </param>
    /// <param name="scriptName">
    /// The API script path, relative to <paramref name="appDirectory"/>.
    /// Do not include the <paramref name="appDirectory"/> prefix — the script is resolved
    /// relative to <paramref name="appDirectory"/> automatically.
    /// </param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>
    /// <para>
    /// This method configures a Perl API script and passes the default API subcommand
    /// (<c>daemon</c>) so frameworks such as Mojolicious start an HTTP server.
    /// The working directory is set to <paramref name="appDirectory"/> and all relative paths
    /// (including <c>WithLocalLib</c> and cpanfile discovery) resolve against it.
    /// </para>
    /// </remarks>
    /// <example>
    /// For your AppHost / Application Model, you'd add a Perl API like this:
    /// <code lang="csharp">
    /// var builder = DistributedApplication.CreateBuilder(args);
    ///
    /// builder.AddPerlApi("perl-api", "../api", "API.pl");
    ///
    /// builder.Build().Run();
    /// </code>
    /// </example>
    [AspireExport]
    public static IResourceBuilder<PerlAppResource> AddPerlApi(
        this IDistributedApplicationBuilder builder, [ResourceName] string resourceName, string appDirectory, string scriptName)
        => AddPerlAppCore(builder, resourceName, appDirectory, EntrypointType.API, scriptName, "daemon");

    /// <summary>
    /// Adds a Mojolicious application to the application model.
    /// </summary>
    /// <param name="builder">The <see cref="IDistributedApplicationBuilder"/> to add the resource to.</param>
    /// <param name="resourceName">The name of the resource.</param>
    /// <param name="appDirectory">
    /// The path to the directory containing the Mojolicious application. Resolved relative to the
    /// AppHost project directory and used as the resource's working directory.
    /// </param>
    /// <param name="scriptName">
    /// The application script path, relative to <paramref name="appDirectory"/>.
    /// </param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>
    /// On Unix and macOS, the run-mode application is launched with <c>morbo</c> for
    /// automatic reload. Windows uses the <c>daemon</c> command because Strawberry Perl
    /// cannot provide the fork emulation required by <c>morbo</c>.
    /// In publish mode, generated containers use <c>perl &lt;scriptName&gt; daemon</c>.
    /// An HTTP endpoint and the <c>PORT</c> and <c>MOJO_LISTEN</c> environment variables are
    /// configured automatically for both modes.
    /// </remarks>
    /// <example>
    /// <code lang="csharp">
    /// var builder = DistributedApplication.CreateBuilder(args);
    ///
    /// var api = builder.AddMojoliciousApp("perl-api", "../perl-api", "app.pl")
    ///     .WithCarton()
    ///     .WithLocalLib("local");
    ///
    /// builder.AddProject&lt;Projects.Frontend&gt;("frontend")
    ///     .WithReference(api);
    ///
    /// builder.Build().Run();
    /// </code>
    /// </example>
    [AspireExport]
    public static IResourceBuilder<PerlAppResource> AddMojoliciousApp(
        this IDistributedApplicationBuilder builder,
        [ResourceName] string resourceName,
        string appDirectory,
        string scriptName)
    {
        var useMojoliciousRunCommand = !OperatingSystem.IsWindows();
        var resourceBuilder = AddPerlAppCore(
            builder,
            resourceName,
            appDirectory,
            EntrypointType.API,
            scriptName,
            "daemon",
            useMojoliciousRunCommand);

        resourceBuilder.WithAnnotation(new PerlMojoliciousAppAnnotation());

        var isPublishMode = builder.ExecutionContext.IsPublishMode;
        resourceBuilder
            .WithHttpEndpoint(
                name: MojoliciousHttpEndpointName,
                targetPort: isPublishMode ? MojoliciousTargetPort : null,
                env: "PORT")
            .WithEndpoint(MojoliciousHttpEndpointName, endpoint =>
            {
                endpoint.TargetHost = isPublishMode ? "0.0.0.0" : "127.0.0.1";
            });

        var endpoint = resourceBuilder.GetEndpoint(MojoliciousHttpEndpointName);
        resourceBuilder.WithEnvironment(context =>
        {
            context.EnvironmentVariables["MOJO_LISTEN"] = context.ExecutionContext.IsPublishMode
                ? ReferenceExpression.Create(
                    $"http://0.0.0.0:{endpoint.Property(EndpointProperty.TargetPort)}")
                : ReferenceExpression.Create(
                    $"{endpoint.EndpointAnnotation.UriScheme}://{endpoint.EndpointAnnotation.TargetHost ?? "127.0.0.1"}:{endpoint.Property(EndpointProperty.TargetPort)}");
        });

        if (builder.ExecutionContext.IsRunMode && useMojoliciousRunCommand)
        {
            resourceBuilder.WithEnvironment(_ =>
            {
                if (string.Equals(
                        resourceBuilder.Resource.Command,
                        "morbo",
                        StringComparison.Ordinal) &&
                    resourceBuilder.Resource.TryGetLastAnnotation<PerlEntrypointAnnotation>(
                        out var entrypointAnnotation) &&
                    entrypointAnnotation.Type == EntrypointType.API &&
                    ResolveMojoliciousExecutable(resourceBuilder.Resource) is { } executable)
                {
                    resourceBuilder.WithCommand(executable);
                }
            });

            builder.Eventing.Subscribe<BeforeStartEvent>((_, _) =>
            {
                if (ResolveLocalLibPath(resourceBuilder.Resource) is { } localLibPath)
                {
                    resourceBuilder.WithEnvironment(context =>
                    {
                        PrependPathEntry(
                            context.EnvironmentVariables,
                            Path.Combine(localLibPath, "bin"));
                    });
                }

                ConfigureMojoliciousRequiredCommand(resourceBuilder);
                return Task.CompletedTask;
            });
        }

        return resourceBuilder;
    }

    /// <summary>
    /// Adds a Perl module to the application model. The module is executed using
    /// <c>perl -MModule::Name -e "Module::Name-&gt;run()"</c>.
    /// </summary>
    /// <param name="builder">The <see cref="IDistributedApplicationBuilder"/> to add the resource to.</param>
    /// <param name="resourceName">The name of the resource.</param>
    /// <param name="appDirectory">The path to the working directory for the application.</param>
    /// <param name="moduleName">The fully qualified Perl module name (e.g., <c>"MyApp::Main"</c>).</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <example>
    /// <code lang="csharp">
    /// var builder = DistributedApplication.CreateBuilder(args);
    /// builder.AddPerlModule("worker", "../perl-worker", "MyApp::Worker");
    /// builder.Build().Run();
    /// </code>
    /// </example>
    [AspireExport]
    public static IResourceBuilder<PerlAppResource> AddPerlModule(
        this IDistributedApplicationBuilder builder, [ResourceName] string resourceName, string appDirectory, string moduleName)
        => AddPerlAppCore(builder, resourceName, appDirectory, EntrypointType.Module, moduleName);

    /// <summary>
    /// Adds a Perl executable (compiled binary or PAR-packed application) to the application model.
    /// The executable is run directly rather than through the <c>perl</c> interpreter.
    /// </summary>
    /// <param name="builder">The <see cref="IDistributedApplicationBuilder"/> to add the resource to.</param>
    /// <param name="resourceName">The name of the resource.</param>
    /// <param name="appDirectory">The path to the working directory for the application.</param>
    /// <param name="executablePath">The path to the executable, relative to <paramref name="appDirectory"/>.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <example>
    /// <code lang="csharp">
    /// var builder = DistributedApplication.CreateBuilder(args);
    /// builder.AddPerlExecutable("myapp", "../perl-app", "my-compiled-perl");
    /// builder.Build().Run();
    /// </code>
    /// </example>
    [AspireExport]
    public static IResourceBuilder<PerlAppResource> AddPerlExecutable(
        this IDistributedApplicationBuilder builder, [ResourceName] string resourceName, string appDirectory, string executablePath)
        => AddPerlAppCore(builder, resourceName, appDirectory, EntrypointType.Executable, executablePath);

    /// <summary>
    /// Replaces the entrypoint used to start an existing Perl application resource.
    /// </summary>
    /// <typeparam name="T">The Perl application resource type.</typeparam>
    /// <param name="builder">The resource builder whose entrypoint should be changed.</param>
    /// <param name="entrypointType">The type of entrypoint to invoke.</param>
    /// <param name="entrypoint">The script, module, API, or executable entrypoint.</param>
    /// <returns>The resource builder.</returns>
    /// <remarks>
    /// Previously configured command-line arguments are cleared. Arguments registered after this
    /// method are preserved. A configured perlbrew interpreter is retained for script, module, and
    /// API entrypoints.
    /// </remarks>
    [AspireExport]
    public static IResourceBuilder<T> WithEntrypoint<T>(
        this IResourceBuilder<T> builder,
        EntrypointType entrypointType,
        string entrypoint) where T : PerlAppResource
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(entrypoint);

        if (!Enum.IsDefined(entrypointType))
        {
            throw new ArgumentOutOfRangeException(
                nameof(entrypointType),
                entrypointType,
                "Invalid entrypoint type.");
        }

        var useMojoliciousRunCommand =
            builder.ApplicationBuilder.ExecutionContext.IsRunMode &&
            !OperatingSystem.IsWindows() &&
            builder.Resource.Annotations.OfType<PerlMojoliciousAppAnnotation>().Any() &&
            entrypointType == EntrypointType.API;
        var command = ResolveEntrypointCommand(
            builder.Resource,
            entrypointType,
            entrypoint,
            useMojoliciousRunCommand);

        builder.WithCommand(command);
        builder.WithAnnotation(new PerlEntrypointAnnotation
        {
            Type = entrypointType,
            Entrypoint = entrypoint
        }, ResourceAnnotationMutationBehavior.Replace);

        builder.WithArgs(static context => context.Args.Clear());
        if (builder.ApplicationBuilder.ExecutionContext.IsRunMode)
        {
            builder.WithArgs(context =>
                AddEntrypointArguments(context, builder.Resource, useMojoliciousRunCommand));
        }

        return builder;
    }

    private static string ResolveEntrypointCommand(
        PerlAppResource resource,
        EntrypointType entrypointType,
        string entrypoint,
        bool useMojoliciousRunCommand)
    {
        if (entrypointType == EntrypointType.Executable)
        {
            return entrypoint;
        }

        if (TryGetPerlbrewExecutable(resource, out var perlExecutable))
        {
            return perlExecutable;
        }

        return useMojoliciousRunCommand ? "morbo" : "perl";
    }

    private static void AddEntrypointArguments(
        CommandLineArgsCallbackContext context,
        PerlAppResource resource,
        bool useMojoliciousRunCommand)
    {
        if (!resource.TryGetLastAnnotation<PerlEntrypointAnnotation>(out var annotation))
        {
            return;
        }

        switch (annotation.Type)
        {
            case EntrypointType.Module:
                context.Args.Add($"-M{annotation.Entrypoint}");
                context.Args.Add("-e");
                context.Args.Add($"{annotation.Entrypoint}->run()");
                break;

            case EntrypointType.API:
                if (useMojoliciousRunCommand &&
                    TryGetPerlbrewExecutable(resource, out var perlExecutable) &&
                    string.Equals(resource.Command, perlExecutable, StringComparison.Ordinal))
                {
                    if (ResolveMojoliciousExecutable(resource) is { } morboPath)
                    {
                        context.Args.Add(morboPath);
                    }
                    else
                    {
                        context.Args.Add("-S");
                        context.Args.Add("morbo");
                    }
                }

                context.Args.Add(annotation.Entrypoint);
                if (!useMojoliciousRunCommand)
                {
                    context.Args.Add("daemon");
                }
                break;

            case EntrypointType.Executable:
                break;

            case EntrypointType.Script:
                context.Args.Add("-s");
                context.Args.Add(annotation.Entrypoint);
                break;
        }
    }

    /// <summary>
    /// Core implementation used by all Perl application entrypoint helpers.
    /// Resolves the working directory, wires command/arguments, configures
    /// required command checks, telemetry environment variables, and mode-specific
    /// startup/publish behavior.
    /// </summary>
    /// <param name="builder">The distributed application builder.</param>
    /// <param name="resourceName">The resource name to register.</param>
    /// <param name="appDirectory">The application working directory path.</param>
    /// <param name="entrypointType">How the entrypoint should be invoked.</param>
    /// <param name="entrypoint">The script/module/executable entrypoint.</param>
    /// <param name="typeOfApi">Optional API subcommand such as <c>daemon</c>.</param>
    /// <param name="useMojoliciousRunCommand">
    /// Whether API resources should use <c>morbo</c> in run mode instead of invoking the
    /// Perl interpreter with the configured API subcommand.
    /// </param>
    /// <returns>The configured Perl application resource builder.</returns>
    private static IResourceBuilder<PerlAppResource> AddPerlAppCore(
        IDistributedApplicationBuilder builder, string resourceName, string appDirectory, EntrypointType entrypointType,
        string entrypoint, string? typeOfApi = null, bool useMojoliciousRunCommand = false)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(resourceName);
        ArgumentNullException.ThrowIfNull(appDirectory);
        ArgumentException.ThrowIfNullOrEmpty(entrypoint);

        // Resolve the app directory against the AppHost directory so behavior is
        // consistent between aspire run and integration test fixtures.
        var resolvedAppDirectory = Path.IsPathRooted(appDirectory)
            ? appDirectory
            : Path.GetFullPath(appDirectory, builder.AppHostDirectory);

        var resource = new PerlAppResource(resourceName, entrypoint, resolvedAppDirectory);

        // Use just the entrypoint filename — the working directory is already set to appDirectory,
        // so Path.Combine(appDirectory, entrypoint) would double-nest the path.
        string scriptPath = entrypoint;

        // Determine command and args based on entrypoint type
        var command = entrypointType == EntrypointType.Executable
            ? entrypoint
            : useMojoliciousRunCommand && builder.ExecutionContext.IsRunMode
                ? "morbo"
                : "perl";

        var resourceBuilder = builder
            .AddResource(resource)
            .WithAnnotation(new PerlEntrypointAnnotation
            {
                Type = entrypointType,
                Entrypoint = entrypoint
            })
            .WithAnnotation(new PerlPackageManagerAnnotation(DefaultPackageManager))
            .WithIconName("Code")
            .WithCommand(command);

        // Configure args per entrypoint type
        // Note: -s enables Perl's switch processing and is appropriate for plain scripts.
        // API/Mojolicious scripts use app->start which reads @ARGV directly, so the
        // subcommand (e.g. "daemon") must be a separate positional argument without -s.
        switch (entrypointType)
        {
            case EntrypointType.Module:
                resourceBuilder.WithArgs($"-M{entrypoint}", "-e", $"{entrypoint}->run()");
                break;
            case EntrypointType.Executable:
                // Executable runs directly — no perl interpreter args needed
                break;
            case EntrypointType.API:
                if (useMojoliciousRunCommand && builder.ExecutionContext.IsRunMode)
                {
                    resourceBuilder.WithArgs(context =>
                    {
                        if (TryGetPerlbrewExecutable(resource, out var perlExecutable) &&
                            string.Equals(resource.Command, perlExecutable, StringComparison.Ordinal))
                        {
                            if (ResolveMojoliciousExecutable(resource) is { } morboPath)
                            {
                                context.Args.Add(morboPath);
                            }
                            else
                            {
                                context.Args.Add("-S");
                                context.Args.Add("morbo");
                            }
                        }

                        context.Args.Add(scriptPath);
                    });
                }
                else if (typeOfApi is not null)
                {
                    resourceBuilder.WithArgs(scriptPath, typeOfApi);
                }
                else
                {
                    resourceBuilder.WithArgs(scriptPath);
                }
                break;
            default:
                resourceBuilder.WithArgs("-s", scriptPath);
                break;
        }

        resourceBuilder.WithOtlpExporterIfEndpointAvailable(OtlpProtocol.HttpJson);
        resourceBuilder.WithRequiredCommand("perl", "https://www.perl.org/get.html");
        resourceBuilder
            .WithCertificateTrustScope(CertificateTrustScope.System)
            .WithCertificateTrustConfiguration(ConfigurePerlCertificateTrust);

        // OpenTelemetry::Exporter::OTLP supports HTTP/JSON and HTTP/protobuf, not gRPC.
        // HTTP/JSON avoids requiring Google::ProtocolBuffers::Dynamic for protobuf encoding, which can be difficult (though not impossible)to get on windows, specifically.
        resourceBuilder.WithEnvironment(context =>
        {
            if (context.ExecutionContext.IsRunMode &&
                !context.EnvironmentVariables.ContainsKey("OTEL_EXPORTER_OTLP_ENDPOINT"))
            {
                return;
            }

            context.EnvironmentVariables["OTEL_TRACES_EXPORTER"] = "otlp";
            context.EnvironmentVariables["OTEL_LOGS_EXPORTER"] = "otlp";
            context.EnvironmentVariables["OTEL_METRICS_EXPORTER"] = "otlp";

            if (!context.ExecutionContext.IsRunMode)
            {
                context.EnvironmentVariables["OTEL_PERL_TRACES_EXPORTER"] = "otlp";
                context.EnvironmentVariables["OTEL_PERL_LOGS_EXPORTER"] = "otlp";
                context.EnvironmentVariables["OTEL_PERL_METRICS_EXPORTER"] = "otlp";
                return;
            }

            // OpenTelemetry::Common reads OTEL_PERL_* before OTEL_*.
            // Resolve OTEL_PERL_* from final OTEL_* values so later standard overrides still apply.
            // Explicit OTEL_PERL_* values added later replace these mirrors.
            MirrorPerlOtelVariable(context, "OTEL_TRACES_EXPORTER", "OTEL_PERL_TRACES_EXPORTER");
            MirrorPerlOtelVariable(context, "OTEL_LOGS_EXPORTER", "OTEL_PERL_LOGS_EXPORTER");
            MirrorPerlOtelVariable(context, "OTEL_METRICS_EXPORTER", "OTEL_PERL_METRICS_EXPORTER");
            MirrorPerlOtelVariable(context, "OTEL_EXPORTER_OTLP_ENDPOINT", "OTEL_PERL_EXPORTER_OTLP_ENDPOINT");
            MirrorPerlOtelVariable(context, "OTEL_EXPORTER_OTLP_PROTOCOL", "OTEL_PERL_EXPORTER_OTLP_PROTOCOL");
            MirrorPerlOtelVariable(context, "OTEL_EXPORTER_OTLP_HEADERS", "OTEL_PERL_EXPORTER_OTLP_HEADERS");
        });

        if (builder.ExecutionContext.IsRunMode)
        {
            if (HasDependencyFiles(resolvedAppDirectory, builder.AppHostDirectory))
            {
                resourceBuilder.WithProjectDependencies();
            }

            // Wire installer ordering at BeforeStartEvent instead of here so it reflects the installers that
            // WithProjectDependencies, WithPackage, WithCpanMinus/WithCarton, and WithLocalLib end up creating,
            // regardless of call order. Installers only exist in run mode.
            var resourceToSetup = resourceBuilder.Resource;
            builder.Eventing.Subscribe<BeforeStartEvent>((evt, ct) =>
            {
                SetupDependencies(builder, resourceToSetup);
                return Task.CompletedTask;
            });
        }

        if (builder.ExecutionContext.IsPublishMode)
        {
            ConfigurePublishMode(builder, resourceBuilder, entrypointType, entrypoint, typeOfApi);
        }

        return resourceBuilder;
    }

    /// <summary>
    /// Establishes dependency ordering between installer child resources.
    /// When both a project-level installer and per-package installers exist,
    /// per-package installers are ordered to wait for the project installer,
    /// producing the DAG: project-deps-installer → per-package-installers → app.
    /// </summary>
    /// <param name="builder">The distributed application builder.</param>
    /// <param name="resource">The Perl resource whose installer dependencies are updated.</param>
    internal static void SetupDependencies(IDistributedApplicationBuilder builder, PerlAppResource resource)
    {
        var hasProjectInstaller = resource.TryGetLastAnnotation<PerlProjectInstallerAnnotation>(out var projectAnnotation);

        if (!hasProjectInstaller)
        {
            return;
        }

        foreach (var moduleAnnotation in resource.Annotations.OfType<PerlModuleInstallerAnnotation>())
        {
            // Make each per-package installer wait for the project-level installer to finish first
            if (hasProjectInstaller)
            {
                AddWaitIfMissing(moduleAnnotation.Resource, projectAnnotation!.Resource);
            }
        }
    }

    /// <summary>
    /// Adds a completion wait edge from <paramref name="targetResource"/> to
    /// <paramref name="dependencyResource"/> when one does not already exist.
    /// </summary>
    /// <param name="targetResource">The resource that should wait.</param>
    /// <param name="dependencyResource">The resource that must complete first.</param>
    private static void AddWaitIfMissing(IResource targetResource, IResource dependencyResource)
    {
        var hasExisting = targetResource.Annotations
            .OfType<WaitAnnotation>()
            .Any(wait => wait.Resource == dependencyResource && wait.WaitType == WaitType.WaitForCompletion);

        if (hasExisting)
        {
            return;
        }

        targetResource.Annotations.Add(new WaitAnnotation(dependencyResource, WaitType.WaitForCompletion, 0));
    }

    /// <summary>
    /// Configures the Perl application to use a specific perlbrew-managed Perl version.
    /// </summary>
    /// <typeparam name="T">The type of the Perl application resource.</typeparam>
    /// <param name="builder">The resource builder.</param>
    /// <param name="version">
    /// The perlbrew version name. Accepts both <c>"5.38.0"</c> and <c>"perl-5.38.0"</c>.
    /// </param>
    /// <param name="perlbrewRoot">
    /// Optional explicit path to the perlbrew root directory. If <c>null</c>, resolves from
    /// the <c>PERLBREW_ROOT</c> environment variable, or defaults to <c>~/perl5/perlbrew</c>.
    /// </param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    [AspireExport]
    public static IResourceBuilder<T> WithPerlbrew<T>(
        this IResourceBuilder<T> builder, string version, string? perlbrewRoot = null) where T : PerlAppResource
        => builder.WithPerlbrewEnvironment(version, perlbrewRoot);

    /// <summary>
    /// Configures the Perl application to use a specific perlbrew-managed Perl version.
    /// This resolves the Perl executable from the perlbrew installation and updates the resource's
    /// command and environment variables so that all subsequent operations use the specified Perl version.
    /// </summary>
    /// <typeparam name="T">The type of the Perl application resource.</typeparam>
    /// <param name="builder">The resource builder.</param>
    /// <param name="version">
    /// The perlbrew version name. Accepts both <c>"5.38.0"</c> and <c>"perl-5.38.0"</c>.
    /// </param>
    /// <param name="perlbrewRoot">
    /// Optional explicit path to the perlbrew root directory. If <c>null</c>, resolves from
    /// the <c>PERLBREW_ROOT</c> environment variable, or defaults to <c>~/perl5/perlbrew</c>.
    /// </param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>
    /// <para>
    /// Perlbrew is Linux-only. On Windows, an <see cref="InvalidOperationException"/> is thrown
    /// with a recommendation to use <see href="https://github.com/stevieb9/berrybrew">Berrybrew</see>.
    /// </para>
    /// <para>
    /// When combined with <see cref="WithLocalLib{TResource}"/>, modules are installed into the
    /// local directory rather than the perlbrew tree, keeping the perlbrew installation clean
    /// and enabling per-project module isolation.
    /// </para>
    /// </remarks>
    [AspireExport]
    public static IResourceBuilder<T> WithPerlbrewEnvironment<T>(
        this IResourceBuilder<T> builder, string version, string? perlbrewRoot = null) where T : PerlAppResource
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(version);

        // Perlbrew is unsupported on Windows. Fail early with explicit guidance and avoid
        // any perlbrew path or version checks in this code path.
        if (OperatingSystem.IsWindows())
        {
            const string windowsMessage =
                "Perlbrew is unsupported on Windows. " +
                "The recommendation is to use Berrybrew. " +
                "Support for Berrybrew is on the roadmap for a future release.";
            const string berrybrewLink = "https://github.com/stevieb9/berrybrew";

            builder.ApplicationBuilder.Eventing.Subscribe<BeforeResourceStartedEvent>(builder.Resource, async (evt, ct) =>
            {
#pragma warning disable ASPIREINTERACTION001
                var interactionService = evt.Services.GetService<IInteractionService>();
                if (interactionService is not null && interactionService.IsAvailable)
                {
                    await interactionService.PromptNotificationAsync(
                        title: "Perlbrew on Windows",
                        message: windowsMessage,
                        options: new NotificationInteractionOptions
                        {
                            Intent = MessageIntent.Warning,
                            LinkText = "Installation instructions",
                            LinkUrl = berrybrewLink,
                        },
                        cancellationToken: ct).ConfigureAwait(false);
                }
#pragma warning restore ASPIREINTERACTION001

                throw new InvalidOperationException(windowsMessage);
            });

            return builder;
        }

        var normalizedVersion = PerlbrewEnvironment.NormalizeVersion(
            PerlVersionDetector.NormalizeVersionString(version));
        var resolvedRoot = PerlbrewEnvironment.ResolvePerlbrewRoot(perlbrewRoot);
        var environment = new PerlbrewEnvironment(resolvedRoot, normalizedVersion);

        // Resolve the perl executable from the perlbrew environment
        var perlExecutable = environment.GetExecutable("perl");

        if (!builder.Resource.TryGetLastAnnotation<PerlEntrypointAnnotation>(out var entrypointAnnotation) ||
            entrypointAnnotation.Type != EntrypointType.Executable)
        {
            builder.WithCommand(perlExecutable);
        }

        // Attach the annotation with the resolved environment
        builder.WithAnnotation(new PerlbrewEnvironmentAnnotation(normalizedVersion, "perlbrew")
        {
            Environment = environment
        }, ResourceAnnotationMutationBehavior.Replace);

        // Set perlbrew environment variables so child processes and libraries resolve correctly
        EnsurePerlbrewEnvironmentCallback(builder);

        // Validate that the perlbrew perl version is installed.
#pragma warning disable ASPIRECOMMAND001
        builder.WithRequiredCommand("perlbrew", _ => Task.FromResult(
            File.Exists(perlExecutable)
                ? RequiredCommandValidationResult.Success()
                : RequiredCommandValidationResult.Failure(
                    $"Perlbrew Perl version '{normalizedVersion}' is not installed. " +
                    $"Expected: '{perlExecutable}'. " +
                    $"Install with: perlbrew install {normalizedVersion}. " +
                    "You may install perlbrew on linux with 'sudo apt install perlbrew' or using the intructions at the perlbrew website.")),
            "https://perlbrew.pl/");
#pragma warning restore ASPIRECOMMAND001

        return builder;
    }

    /// <summary>
    /// Configures the Perl application to use a local::lib directory for module isolation.
    /// Sets <c>PERL5LIB</c>, <c>PERL_LOCAL_LIB_ROOT</c>, <c>PERL_MM_OPT</c>, and <c>PERL_MB_OPT</c>
    /// environment variables so that modules are resolved from and installed into the local directory.
    /// </summary>
    /// <typeparam name="TResource">The type of the Perl application resource.</typeparam>
    /// <param name="builder">The resource builder.</param>
    /// <param name="path">
    /// The path to the local::lib directory. Relative paths are resolved against
    /// the resource's working directory (<c>appDirectory</c>), not the AppHost project.
    /// Rooted paths (e.g., <c>/opt/perl-libs</c> or <c>C:\perl-libs</c>) are used as-is.
    /// Defaults to <c>"local"</c> (the Carton convention).
    /// </param>
    /// <returns>A reference to the <see cref="IResourceBuilder{TResource}"/>.</returns>
    /// <remarks>
    /// Sets the following environment variables:
    /// <list type="bullet">
    /// <item><c>PERL5LIB</c> — <c>&lt;resolved&gt;/lib/perl5</c> (module search path)</item>
    /// <item><c>PERL_LOCAL_LIB_ROOT</c> — <c>&lt;resolved&gt;</c></item>
    /// <item><c>PERL_MM_OPT</c> — <c>INSTALL_BASE=&lt;resolved&gt;</c></item>
    /// <item><c>PERL_MB_OPT</c> — <c>--install_base &lt;resolved&gt;</c></item>
    /// </list>
    /// With Carton, sets <c>PERL_CARTON_PATH</c> instead of <c>PERL_MM_OPT</c> and
    /// <c>PERL_MB_OPT</c>, since Carton manages its own installer options.
    /// These ensure modules are resolved from and installed into the local directory
    /// without requiring system-level permissions.
    /// <para>
    /// If the active package manager is <c>cpan</c> (the default), it is automatically
    /// switched to <c>cpanm</c> since <c>cpan</c> does not support the <c>--local-lib</c> flag.
    /// 
    /// While it is possible to use <c>cpan</c> with Local::Lib it is complicated to model in Aspire.
    /// </para>
    /// </remarks>
    [AspireExport]
    public static IResourceBuilder<TResource> WithLocalLib<TResource>(
        this IResourceBuilder<TResource> builder,
        string path = "local") where TResource : PerlAppResource
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(path);

        // cpan does not support --local-lib; auto-switch to cpanm
        if (builder.Resource.TryGetLastAnnotation<PerlPackageManagerAnnotation>(out var pm) &&
            pm.PackageManager == PerlPackageManager.Cpan)
        {
            builder.WithCpanMinus();
        }

        builder.WithAnnotation(new PerlLocalLibAnnotation(path),
            ResourceAnnotationMutationBehavior.Replace);

        EnsureLocalLibEnvironmentCallback(builder);

        TryAttachLocalLibEnvironmentToProjectInstaller(builder);
        TryAttachLocalLibToExistingInstallers(builder);

        return builder;
    }

    /// <summary>
    /// Retained for compatibility. Certificate trust is configured by default for Perl resources.
    /// </summary>
    /// <typeparam name="TResource">The type of the Perl application resource.</typeparam>
    /// <param name="builder">The resource builder.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{TResource}"/>.</returns>
    /// <remarks>Use <c>WithCertificateTrustScope</c> to change or disable certificate trust.</remarks>
    [Obsolete("Certificate trust is configured by default for Perl resources. Use WithCertificateTrustScope to change or disable it.")]
    [Experimental("CTASPIREPERL001")]
    [AspireExport]
    public static IResourceBuilder<TResource> WithPerlCertificateTrust<TResource>(
        this IResourceBuilder<TResource> builder) where TResource : PerlAppResource
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder;
    }

    /// <summary>
    /// Configures Perl SSL/TLS environment variables from the resource's certificate bundle.
    /// </summary>
    private static Task ConfigurePerlCertificateTrust(CertificateTrustConfigurationCallbackAnnotationContext context)
    {
        if (context.CertificateBundlePath is { } bundlePath)
        {
            if (context.Scope == CertificateTrustScope.Append)
            {
                var logger = context.ExecutionContext.Services.GetRequiredService<ResourceLoggerService>()
                    .GetLogger(context.Resource);

                if (AppendCertificateDirectoriesIncludeDefaults(OperatingSystem.IsLinux(), Environment.GetEnvironmentVariable(SslCertDirEnvironmentVariable)))
                {
                    logger.LogInformation("Certificate trust scope is set to 'Append'; custom certificate authorities are appended to the default certificate directories through SSL_CERT_DIR.");
                }
                else
                {
                    // Aspire's SSL_CERT_DIR would contain only the custom authorities here, which makes Perl TLS
                    // clients skip their Mozilla::CA fallback and reject public certificate authorities.
                    context.EnvironmentVariables.Remove(SslCertDirEnvironmentVariable);
                    logger.LogInformation("Certificate trust scope is set to 'Append', but Perl resources cannot append to the default certificate authorities on this platform; only OTLP certificate trust will be applied. Use 'System' to trust both custom and default certificate authorities.");
                }
            }
            else
            {
                context.EnvironmentVariables["SSL_CERT_FILE"] = bundlePath;
                context.EnvironmentVariables["PERL_LWP_SSL_CA_FILE"] = bundlePath;
                context.EnvironmentVariables["MOJO_CA_FILE"] = bundlePath;
            }

            context.EnvironmentVariables["OTEL_EXPORTER_OTLP_CERTIFICATE"] = bundlePath;

            if (context.EnvironmentVariables.ContainsKey("OTEL_EXPORTER_OTLP_ENDPOINT"))
            {
                // Environment callbacks use a copy; bind here to observe final certificate-trust writes.
                context.EnvironmentVariables.TryAdd("OTEL_PERL_EXPORTER_OTLP_CERTIFICATE",
                    new PerlOtelEnvironmentVariableMirror(context.EnvironmentVariables, "OTEL_EXPORTER_OTLP_CERTIFICATE"));
            }
        }

        return Task.CompletedTask;
    }

    private const string SslCertDirEnvironmentVariable = "SSL_CERT_DIR";

    /// <summary>
    /// Determines whether Aspire's <c>Append</c> <c>SSL_CERT_DIR</c> value includes default certificate directories
    /// in addition to the custom certificate authorities.
    /// </summary>
    /// <param name="isLinux">Whether the AppHost is running on Linux, where Aspire appends the system certificate directories.</param>
    /// <param name="hostCertificateDirectories">The AppHost's <c>SSL_CERT_DIR</c> value, which Aspire appends when set.</param>
    internal static bool AppendCertificateDirectoriesIncludeDefaults(bool isLinux, string? hostCertificateDirectories) =>
        isLinux || !string.IsNullOrEmpty(hostCertificateDirectories);

    /// <summary>
    /// Sets a Perl-specific OpenTelemetry variable to resolve from the final standard variable value.
    /// </summary>
    private static void MirrorPerlOtelVariable(EnvironmentCallbackContext context, string sourceName, string targetName)
    {
        context.EnvironmentVariables[targetName] = new PerlOtelEnvironmentVariableMirror(context.EnvironmentVariables, sourceName);
    }

    /// <summary>
    /// Resolves the local::lib path from the resource's <see cref="PerlLocalLibAnnotation"/>,
    /// defaulting to <c>local</c> for Carton and returning <c>null</c> otherwise.
    /// </summary>
    /// <param name="resource">The Perl resource to inspect for local::lib annotations.</param>
    /// <param name="isPublishMode">Whether the resource is being published.</param>
    /// <returns>The resolved local::lib path, or <c>null</c> when not configured.</returns>
    private static string? ResolveLocalLibPath(PerlAppResource resource, bool isPublishMode = false)
    {
        string? configuredPath = null;
        if (resource.TryGetLastAnnotation<PerlLocalLibAnnotation>(out var localLibAnnotation))
        {
            configuredPath = localLibAnnotation.Path;
        }
        else if (resource.TryGetLastAnnotation<PerlPackageManagerAnnotation>(out var packageManager) &&
            packageManager.PackageManager == PerlPackageManager.Carton)
        {
            configuredPath = "local";
        }

        if (configuredPath is null)
        {
            return null;
        }

        return isPublishMode && !File.Exists(Path.Combine(resource.WorkingDirectory, "Dockerfile"))
            ? GetContainerLocalLibRoot(configuredPath)
            : ResolveLocalLibPath(resource.WorkingDirectory, configuredPath);
    }

    /// <summary>
    /// Resolves a configured local::lib path against the resource working directory.
    /// </summary>
    /// <param name="workingDirectory">The base working directory.</param>
    /// <param name="configuredPath">The configured local::lib path value.</param>
    /// <returns>The absolute local::lib path.</returns>
    private static string ResolveLocalLibPath(string? workingDirectory, string configuredPath)
    {
        var appDir = workingDirectory ?? ".";
        return Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(appDir, configuredPath));
    }

    /// <summary>
    /// Resolves a Mojolicious development server from the resource's isolated Perl environments.
    /// </summary>
    /// <param name="resource">The Mojolicious Perl resource.</param>
    /// <returns>The installed <c>morbo</c> path, or <c>null</c> to resolve it from <c>PATH</c>.</returns>
    internal static string? ResolveMojoliciousExecutable(PerlAppResource resource)
    {
        if (ResolveLocalLibPath(resource) is { } localLibRoot &&
            ResolveExecutable(Path.Combine(localLibRoot, "bin"), "morbo") is { } localExecutable)
        {
            return localExecutable;
        }

        if (resource.TryGetLastAnnotation<PerlbrewEnvironmentAnnotation>(out var perlbrewAnnotation) &&
            perlbrewAnnotation.Environment is { } perlbrewEnvironment)
        {
            return ResolveExecutable(perlbrewEnvironment.BinPath, "morbo");
        }

        return null;
    }

    private static string? ResolveExecutable(string directory, string command)
    {
        var candidate = Path.Combine(directory, command);
        return File.Exists(candidate) ? candidate : null;
    }

    private static void ConfigureMojoliciousRequiredCommand(
        IResourceBuilder<PerlAppResource> resourceBuilder)
    {
        var resource = resourceBuilder.Resource;
        if (!UsesMojoliciousDefaultCommand(resource) || WillInstallMojolicious(resource))
        {
            return;
        }

        var command = ResolveMojoliciousExecutable(resource) ?? "morbo";

#pragma warning disable ASPIRECOMMAND001
        if (!resource.Annotations.OfType<RequiredCommandAnnotation>()
                .Any(annotation => annotation.Command == command))
        {
            resourceBuilder.WithRequiredCommand(
                command,
                "https://metacpan.org/pod/Mojolicious");
        }
#pragma warning restore ASPIRECOMMAND001
    }

    private static bool UsesMojoliciousDefaultCommand(PerlAppResource resource) =>
        resource.Annotations.OfType<PerlMojoliciousAppAnnotation>().Any() &&
        resource.TryGetLastAnnotation<PerlEntrypointAnnotation>(
            out var entrypointAnnotation) &&
        entrypointAnnotation.Type == EntrypointType.API &&
        (string.Equals(resource.Command, "morbo", StringComparison.Ordinal) ||
         (TryGetPerlbrewExecutable(resource, out var perlExecutable) &&
          string.Equals(resource.Command, perlExecutable, StringComparison.Ordinal)));

    private static bool TryGetPerlbrewExecutable(PerlAppResource resource, [NotNullWhen(true)] out string? perlExecutable)
    {
        if (resource.TryGetLastAnnotation<PerlbrewEnvironmentAnnotation>(out var perlbrewAnnotation) &&
            perlbrewAnnotation.Environment is { } perlbrewEnvironment)
        {
            perlExecutable = perlbrewEnvironment.GetExecutable("perl");
            return true;
        }

        perlExecutable = null;
        return false;
    }

    private static bool WillInstallMojolicious(PerlAppResource resource)
    {
        if (resource.Annotations.OfType<PerlProjectInstallerAnnotation>().Any())
        {
            return true;
        }

        return resource.Annotations
            .OfType<PerlModuleInstallerAnnotation>()
            .Any(annotation =>
                annotation.PackageName.Equals("Mojolicious", StringComparison.Ordinal) ||
                annotation.PackageName.StartsWith("Mojolicious::", StringComparison.Ordinal));
    }

    /// <summary>
    /// Applies perlbrew environment variables to an environment-variable dictionary.
    /// </summary>
    /// <param name="environmentVariables">The destination environment variable map.</param>
    /// <param name="perlbrewEnvironment">The perlbrew environment metadata.</param>
    private static void ApplyPerlbrewEnvironment(
        IDictionary<string, object> environmentVariables,
        PerlbrewEnvironment perlbrewEnvironment)
    {
        environmentVariables["PERLBREW_ROOT"] = perlbrewEnvironment.PerlbrewRoot;
        environmentVariables["PERLBREW_PERL"] = perlbrewEnvironment.Version;
        environmentVariables["PERLBREW_HOME"] = Path.Combine(perlbrewEnvironment.PerlbrewRoot, ".perlbrew");

        var binPath = perlbrewEnvironment.BinPath;
        var existingPath = environmentVariables.ContainsKey("PATH")
            ? environmentVariables["PATH"]
            : null;

        environmentVariables["PATH"] = existingPath is not null
            ? $"{binPath}{Path.PathSeparator}{existingPath}"
            : binPath;
    }

    /// <summary>
    /// Applies local::lib environment variables to an environment-variable dictionary.
    /// </summary>
    /// <param name="environmentVariables">The destination environment variable map.</param>
    /// <param name="resource">The Perl resource whose final package manager and local::lib settings are applied.</param>
    /// <param name="isPublishMode">Whether to use container paths instead of host paths.</param>
    private static void ApplyLocalLibEnvironment(
        IDictionary<string, object> environmentVariables,
        PerlAppResource resource,
        bool isPublishMode)
    {
        if (ResolveLocalLibPath(resource, isPublishMode) is not { } localLibPath)
        {
            return;
        }

        var libPerl5 = isPublishMode
            ? $"{localLibPath}/lib/perl5"
            : Path.Combine(localLibPath, "lib", "perl5");

        environmentVariables["PERL5LIB"] = libPerl5;
        environmentVariables["PERL_LOCAL_LIB_ROOT"] = localLibPath;
        if (resource.TryGetLastAnnotation<PerlPackageManagerAnnotation>(out var packageManager) &&
            packageManager.PackageManager == PerlPackageManager.Carton)
        {
            environmentVariables["PERL_CARTON_PATH"] = localLibPath;
        }
        else
        {
            environmentVariables["PERL_MM_OPT"] = $"INSTALL_BASE={localLibPath}";
            environmentVariables["PERL_MB_OPT"] = $"--install_base {localLibPath}";
        }
    }

    private static void PrependPathEntry(
        IDictionary<string, object> environmentVariables,
        string binPath)
    {
        if (!environmentVariables.TryGetValue("PATH", out var configuredPath))
        {
            environmentVariables["PATH"] = PrependPathEntries(Environment.GetEnvironmentVariable("PATH"), binPath);
            return;
        }

        switch (configuredPath)
        {
            case null:
                environmentVariables["PATH"] = binPath;
                break;

            case string existingPath:
                environmentVariables["PATH"] = PrependPathEntries(existingPath, binPath);
                break;

            case IValueProvider:
            case IResourceBuilder<IResource> { Resource: IValueProvider }:
                environmentVariables["PATH"] = new PrependedPathValueProvider(binPath, configuredPath);
                break;

            default:
                environmentVariables["PATH"] = PrependPathEntries(configuredPath.ToString(), binPath);
                break;
        }
    }

    private static string PrependPathEntries(string? existingPath, string binPath)
    {
        var entries = (existingPath ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(entry => !string.Equals(entry, binPath, StringComparison.Ordinal))
            .Prepend(binPath);

        return string.Join(Path.PathSeparator, entries);
    }

    private sealed class PrependedPathValueProvider(
        string binPath,
        object existingValue) : IValueProvider, IValueWithReferences
    {
        public IEnumerable<object> References => [existingValue];

        public ValueTask<string?> GetValueAsync(CancellationToken cancellationToken = default) =>
            GetValueAsync(new ValueProviderContext(), cancellationToken);

        public async ValueTask<string?> GetValueAsync(ValueProviderContext context, CancellationToken cancellationToken = default)
        {
            var existingPath = existingValue switch
            {
                string s => s,
                IValueProvider provider => await provider.GetValueAsync(context, cancellationToken).ConfigureAwait(false),
                IResourceBuilder<IResource> { Resource: IValueProvider provider } =>
                    await provider.GetValueAsync(context, cancellationToken).ConfigureAwait(false),
                _ => existingValue.ToString()
            };

            return PrependPathEntries(existingPath, binPath);
        }
    }

    /// <summary>
    /// Ensures the resource has a single callback that applies perlbrew
    /// environment variables at runtime.
    /// </summary>
    /// <typeparam name="TResource">The resource type.</typeparam>
    /// <param name="resource">The resource builder to configure.</param>
    private static void EnsurePerlbrewEnvironmentCallback<TResource>(
        IResourceBuilder<TResource> resource) where TResource : PerlAppResource
    {
        if (resource.Resource.Annotations.OfType<PerlbrewResourceEnvironmentAnnotation>().Any())
        {
            return;
        }

        resource.Resource.Annotations.Add(new PerlbrewResourceEnvironmentAnnotation());

        resource.WithEnvironment(context =>
        {
            if (resource.Resource.TryGetLastAnnotation<PerlbrewEnvironmentAnnotation>(out var perlbrewAnnotation) &&
                perlbrewAnnotation.Environment is { } perlbrewEnvironment)
            {
                ApplyPerlbrewEnvironment(context.EnvironmentVariables, perlbrewEnvironment);
            }
        });
    }

    /// <summary>
    /// Ensures the resource has a single callback that applies local::lib
    /// environment variables at runtime.
    /// </summary>
    /// <typeparam name="TResource">The resource type.</typeparam>
    /// <param name="resource">The resource builder to configure.</param>
    private static void EnsureLocalLibEnvironmentCallback<TResource>(
        IResourceBuilder<TResource> resource) where TResource : PerlAppResource
    {
        if (resource.Resource.Annotations.OfType<PerlLocalLibResourceEnvironmentAnnotation>().Any())
        {
            return;
        }

        resource.Resource.Annotations.Add(new PerlLocalLibResourceEnvironmentAnnotation());

        resource.WithEnvironment(context =>
        {
            ApplyLocalLibEnvironment(context.EnvironmentVariables, resource.Resource, context.ExecutionContext.IsPublishMode);
        });
    }

    /// <summary>
    /// Checks whether the application directory contains standard Perl dependency files
    /// (<c>cpanfile</c>, <c>Makefile.PL</c>, or <c>Build.PL</c>).
    /// </summary>
    /// <param name="appDirectory">The application directory path, absolute or AppHost-relative.</param>
    /// <param name="appHostDirectory">The AppHost directory used to resolve relative paths.</param>
    /// <returns><c>true</c> when any supported dependency file is present; otherwise, <c>false</c>.</returns>
    internal static bool HasDependencyFiles(string appDirectory, string appHostDirectory)
    {
        var resolvedDir = Path.IsPathRooted(appDirectory)
            ? appDirectory
            : Path.GetFullPath(appDirectory, appHostDirectory);

        return GetDependencyFiles(resolvedDir).Length > 0;
    }

    /// <summary>
    /// Finds supported dependency manifests in the resolved application directory.
    /// </summary>
    private static string[] GetDependencyFiles(string appDirectory)
    {
        string[] dependencyFiles = ["cpanfile", "Makefile.PL", "Build.PL"];
        return dependencyFiles.Where(file => File.Exists(Path.Combine(appDirectory, file))).ToArray();
    }
}
