using System.Runtime.CompilerServices;
using Aspire.Hosting;

namespace CommunityToolkit.Aspire.Hosting.Python.Extensions.Tests;

#pragma warning disable CS0612 // Type or member is obsolete
#pragma warning disable CS0618 // Type or member is obsolete
#pragma warning disable CTASPIRE001 // Experimental API
public class ResourceCreationTests(ITestOutputHelper testOutputHelper)
{
    [Fact(Skip = "Being removed with https://github.com/CommunityToolkit/Aspire/issues/917")]
    public void DefaultUvicornApp()
    {
        var builder = DistributedApplication.CreateBuilder();

        builder.AddUvicornApp("uvicornapp", "../../examples/python/uvicornapp-api", "main:app");

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var resource = appModel.Resources.OfType<UvicornAppResource>().SingleOrDefault();

        Assert.NotNull(resource);

        Assert.Equal("uvicorn", resource.Command);
        Assert.Equal(NormalizePathForCurrentPlatform("../../examples/python/uvicornapp-api"), resource.WorkingDirectory);
    }

    [Fact]
    public void DefaultUvApp()
    {
        var builder = DistributedApplication.CreateBuilder();

        builder.AddUvApp("uvapp", "../../examples/python/uv-api", "uv-api");

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var resource = appModel.Resources.OfType<UvAppResource>().SingleOrDefault();

        Assert.NotNull(resource);

        Assert.Equal("uv", resource.Command);
        Assert.Equal(NormalizePathForCurrentPlatform("../../examples/python/uv-api"), resource.WorkingDirectory);
    }

    [Fact]
    public void DefaultStreamlitApp()
    {
        var builder = DistributedApplication.CreateBuilder();

        builder.AddStreamlitApp("streamlitapp", "../../examples/python/streamlit-api", "app.py");

        using var app = builder.Build();

        var appModel = app.Services.GetRequiredService<DistributedApplicationModel>();

        var resource = appModel.Resources.OfType<StreamlitAppResource>().SingleOrDefault();

        Assert.NotNull(resource);

        // Command will be the full path to streamlit executable in venv, so just check it contains "streamlit"
        Assert.Contains("streamlit", resource.Command);
        Assert.Equal(NormalizePathForCurrentPlatform("../../examples/python/streamlit-api"), resource.WorkingDirectory);
    }

    [Fact]
    public void StreamlitAppPublishModeDiagnostics()
    {
        void Log(string msg) => testOutputHelper.WriteLine(msg);

        var builder = DistributedApplication.CreateBuilder(["--publisher", "manifest"]);
        Log($"=== Step 1: Publish-mode builder created ===");
        Log($"builder.ExecutionContext.IsPublishMode = {builder.ExecutionContext.IsPublishMode}");

        var pythonBuilder = builder.AddPythonExecutable("dashboard", "../../examples/python/streamlit-api", "streamlit");
        Log($"=== Step 2: After AddPythonExecutable(\"dashboard\", ...) ===");
        Log($"pythonBuilder.Resource: Type={pythonBuilder.Resource.GetType().FullName}, Name={pythonBuilder.Resource.Name}, IdentityHash={RuntimeHelpers.GetHashCode(pythonBuilder.Resource)}");

        Log($"builder.Resources count = {builder.Resources.Count}");
        for (int i = 0; i < builder.Resources.Count; i++)
        {
            var r = builder.Resources[i];
            Log($"  [{i}] Type={r.GetType().FullName}, Name={r.Name}, IdentityHash={RuntimeHelpers.GetHashCode(r)}, ReferenceEquals(pythonBuilder.Resource)={ReferenceEquals(r, pythonBuilder.Resource)}");
        }

        Log($"builder.Resources.Contains(pythonBuilder.Resource) = {builder.Resources.Contains(pythonBuilder.Resource)}");

        var removed = builder.Resources.Remove(pythonBuilder.Resource);
        Log($"=== Step 3: After builder.Resources.Remove(pythonBuilder.Resource) ===");
        Log($"Remove returned: {removed}");
        Log($"Remaining builder.Resources count = {builder.Resources.Count}");
        for (int i = 0; i < builder.Resources.Count; i++)
        {
            var r = builder.Resources[i];
            Log($"  [{i}] Type={r.GetType().FullName}, Name={r.Name}, IdentityHash={RuntimeHelpers.GetHashCode(r)}");
        }

        Log($"=== Step 4: Calling AddStreamlitApp(\"dashboard\", ...) in publish mode ===");
        var streamlitAppBuilder = DistributedApplication.CreateBuilder(["--publisher", "manifest"]);
        try
        {
            streamlitAppBuilder.AddStreamlitApp("dashboard", "../../examples/python/streamlit-api", "app.py");
            Log("AddStreamlitApp succeeded without exception.");
        }
        catch (Exception ex)
        {
            Log($"Exception thrown: {ex.GetType().FullName}: {ex.Message}");
        }
    }

    static string NormalizePathForCurrentPlatform(string path)
    {
        if (string.IsNullOrWhiteSpace(path) == true)
        {
            return path;
        }

        // Fix slashes
        path = path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

        return Path.GetFullPath(path);
    }
}