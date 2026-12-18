namespace CommunityToolkit.Aspire.Testing;

/// <summary>
/// Serializes the Go and TypeScript AppHost tests of a test project.
/// </summary>
/// <remarks>
/// Both run <c>aspire restore</c> for the same example, which builds the integration project into its shared
/// <c>bin/Debug</c> folder. xUnit runs test classes in parallel, so two of those builds could write the same
/// <c>*.deps.json</c> at once and fail with "The process cannot access the file ... because it is being used by
/// another process".
/// </remarks>
internal static class PolyglotAppHostLock
{
    private static readonly SemaphoreSlim Semaphore = new(1, 1);

    /// <summary>
    /// Waits until no other polyglot AppHost test of this process runs.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>An object that releases the lock when disposed.</returns>
    public static async Task<IDisposable> AcquireAsync(CancellationToken cancellationToken)
    {
        await Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Releaser();
    }

    private sealed class Releaser : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                Semaphore.Release();
            }
        }
    }
}
