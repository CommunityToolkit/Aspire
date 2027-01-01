using CommunityToolkit.Aspire.Hosting.SqlDatabaseProjects;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Locator;
using Microsoft.SqlServer.Dac;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Aspire.Hosting.ApplicationModel;

/// <summary>
/// Represents a SQL Server Database project resource.
/// </summary>
/// <param name="name">Name of the resource.</param>
[AspireExport(ExposeProperties = true)]
public sealed class SqlProjectResource(string name) : Resource(name), IResourceWithWaitSupport, IResourceWithDacpac
{
    /// <summary>
    /// Gets the configured path to the .dacpac file.
    /// </summary>
    public string? DacpacPath => this.TryGetLastAnnotation<DacpacMetadataAnnotation>(out var dacpacMetadata)
        ? dacpacMetadata.DacpacPath
        : null;

    /// <summary>
    /// Gets the configured path to the deployment options publish profile.
    /// </summary>
    public string? DacDeployOptionsPath => this.TryGetLastAnnotation<DacDeployOptionsAnnotation>(out var optionsAnnotation)
        ? optionsAnnotation.OptionsPath
        : null;

    /// <summary>
    /// Gets a value indicating whether deployment should be skipped when the dacpac has already been deployed.
    /// </summary>
    public bool SkipWhenDeployed => this.HasAnnotationOfType<DacpacSkipWhenDeployedAnnotation>();

    private static readonly Lock s_msbuildLock = new();

    string IResourceWithDacpac.GetDacpacPath()
    {
        if (this.TryGetLastAnnotation<IProjectMetadata>(out var projectMetadata))
        {
            string? configuration = this.TryGetLastAnnotation<SqlProjectBuildAnnotation>(out var buildAnnotation)
                ? buildAnnotation.Configuration
                : projectMetadata.GetType().Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration;

            EnsureMSBuildRegistered();
            return GetProjectTargetPath(projectMetadata.ProjectPath, configuration);
        }

        if (this.TryGetLastAnnotation<DacpacMetadataAnnotation>(out var dacpacMetadata))
        {
            return dacpacMetadata.DacpacPath;
        }

        throw new InvalidOperationException($"Unable to locate SQL Server Database project package for resource {Name}.");
    }

    private static void EnsureMSBuildRegistered()
    {
        lock (s_msbuildLock)
        {
            if (!MSBuildLocator.IsRegistered)
            {
                MSBuildLocator.AllowQueryAllDotnetLocations = true;
                MSBuildLocator.RegisterDefaults();
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string GetProjectTargetPath(string projectPath, string? configuration)
    {
        using var projectCollection = new ProjectCollection();

        if (configuration is not null)
        {
            projectCollection.SetGlobalProperty("Configuration", configuration);
        }

        var project = projectCollection.LoadProject(projectPath);

        // Microsoft.Build.Sql .sqlproj has a SqlTargetPath property, so try that first
        var targetPath = project.GetPropertyValue("SqlTargetPath");
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            targetPath = project.GetPropertyValue("TargetPath");
        }

        return targetPath;
    }

    DacDeployOptions IResourceWithDacpac.GetDacpacDeployOptions()
    {
        var options = new DacDeployOptions();

        if (this.TryGetLastAnnotation<DacDeployOptionsAnnotation>(out var optionsAnnotation))
        {
            var profile = DacProfile.Load(optionsAnnotation.OptionsPath);

            if (profile == null)
            {
                throw new InvalidOperationException($"Unable to load DacProfile from path {optionsAnnotation.OptionsPath} for resource {Name}.");
            }

            options = profile.DeployOptions;
            return options;
        }

        if (this.TryGetLastAnnotation<ConfigureDacDeployOptionsAnnotation>(out var configureAnnotation))
        {
            configureAnnotation.ConfigureDeploymentOptions(options);
        }

        return options;
    }
}
