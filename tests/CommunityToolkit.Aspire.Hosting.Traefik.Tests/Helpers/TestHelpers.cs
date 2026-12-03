// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Aspire.Hosting.Testing;

namespace CommunityToolkit.Aspire.Hosting.Traefik.Tests;

/// <summary>
/// Creates app builders configured like the ones the Traefik tests were written against: publish mode uses the
/// pipeline settings, and the developer certificate is never trusted.
/// </summary>
internal static class TestDistributedApplicationBuilder
{
    public static IDistributedApplicationTestingBuilder Create(DistributedApplicationOperation operation, string outputPath = "./", string? logLevel = "information", string? step = "publish")
    {
        string[] args = operation switch
        {
            DistributedApplicationOperation.Run => [],
            DistributedApplicationOperation.Publish => ["AppHost:Operation=publish", $"Pipeline:OutputPath={outputPath}", $"Pipeline:LogLevel={logLevel}", $"Pipeline:Step={step}"],
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        return global::Aspire.Hosting.Utils.TestDistributedApplicationBuilder.Create(ConfigureOptions, testOutputHelper: null, args);
    }

    public static IDistributedApplicationTestingBuilder Create(ITestOutputHelper testOutputHelper, params string[] args) =>
        global::Aspire.Hosting.Utils.TestDistributedApplicationBuilder.Create(ConfigureOptions, testOutputHelper, args);

    private static void ConfigureOptions(DistributedApplicationOptions options) => options.TrustDeveloperCertificate = false;
}

/// <summary>
/// A temporary directory that is deleted when disposed.
/// </summary>
internal sealed class TemporaryWorkspace : IDisposable
{
    private readonly ITestOutputHelper _outputHelper;
    private readonly DirectoryInfo _directory;

    private TemporaryWorkspace(ITestOutputHelper outputHelper, DirectoryInfo directory)
    {
        _outputHelper = outputHelper;
        _directory = directory;
    }

    public string Path => _directory.FullName;

    public static TemporaryWorkspace Create(ITestOutputHelper outputHelper)
    {
        var directory = Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "aspire-traefik-tests", Guid.NewGuid().ToString("N")));
        return new TemporaryWorkspace(outputHelper, directory);
    }

    public void Dispose()
    {
        try
        {
            _directory.Delete(recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _outputHelper.WriteLine($"Failed to delete temporary workspace '{_directory.FullName}': {ex.Message}");
        }
    }
}

/// <summary>
/// Timeouts for tests that start containers, longer on CI where images may need pulling.
/// </summary>
internal static class TestConstants
{
    private static readonly int s_ciMultiplier = Environment.GetEnvironmentVariable("CI") is not null ? 2 : 1;

    public static readonly int DefaultTimeoutDuration = 30 * 1000 * s_ciMultiplier;
    public static readonly int LongTimeoutDuration = 60 * 1000 * 3 * s_ciMultiplier;
    public static readonly int ExtraLongTimeoutDuration = 60 * 1000 * 6 * s_ciMultiplier;
    public static readonly int DefaultOrchestratorTestLongTimeout = 60 * 1000 * 3 * s_ciMultiplier;

    public static TimeSpan DefaultTimeoutTimeSpan => TimeSpan.FromMilliseconds(DefaultTimeoutDuration);
    public static TimeSpan LongTimeoutTimeSpan => TimeSpan.FromMilliseconds(LongTimeoutDuration);
    public static TimeSpan ExtraLongTimeoutTimeSpan => TimeSpan.FromMilliseconds(ExtraLongTimeoutDuration);
}

internal static class AsyncTestHelpers
{
    public static CancellationTokenSource CreateDefaultTimeoutTokenSource(int milliseconds) => new(TimeSpan.FromMilliseconds(milliseconds));

    public static Task DefaultTimeout(this Task task, int milliseconds) => task.WaitAsync(TimeSpan.FromMilliseconds(milliseconds));
}
