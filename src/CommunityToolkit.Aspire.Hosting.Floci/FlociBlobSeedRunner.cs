using System.Collections.Concurrent;
using System.Data.Common;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Logging;

namespace CommunityToolkit.Aspire.Hosting.Floci;

internal sealed class FlociBlobSeedRunner(
    ResourceNotificationService notifications,
    ResourceLoggerService loggers)
{
    private readonly ConcurrentDictionary<FlociAzureBlobSeedResource, SeedSlot> _slots = new();

    internal Task StartAutomaticAsync(FlociAzureBlobSeedResource seed)
    {
        SeedSlot slot = _slots.GetOrAdd(seed, static _ => new SeedSlot());
        CancellationTokenSource attempt = slot.BeginAttempt(CancellationToken.None);
        Task task = RunTrackedAsync(seed, overwrite: false, attempt);
        slot.Track(task);
        return Task.CompletedTask;
    }

    internal async Task CancelAsync(FlociAzureBlobSeedResource seed)
    {
        if (!_slots.TryGetValue(seed, out SeedSlot? slot))
        {
            return;
        }

        slot.CancelCurrent();
        Task? current = slot.Current;
        if (current is not null)
        {
            try
            {
                await current.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        await PublishStartingAsync(seed).ConfigureAwait(false);
    }

    internal async Task<ExecuteCommandResult> ReseedAsync(FlociAzureBlobSeedResource seed, CancellationToken cancellationToken)
    {
        SeedSlot slot = _slots.GetOrAdd(seed, static _ => new SeedSlot());
        CancellationTokenSource attempt = slot.BeginAttempt(cancellationToken);
        Task<ExecuteCommandResult> task = ReseedTrackedAsync(seed, attempt);
        slot.Track(task);
        return await task.ConfigureAwait(false);
    }

    private async Task RunTrackedAsync(FlociAzureBlobSeedResource seed, bool overwrite, CancellationTokenSource attempt)
    {
        await RunAsync(seed, overwrite, attempt.Token).ConfigureAwait(false);
    }

    private async Task<ExecuteCommandResult> ReseedTrackedAsync(FlociAzureBlobSeedResource seed, CancellationTokenSource attempt)
    {
        try
        {
            await RunAsync(seed, overwrite: true, attempt.Token).ConfigureAwait(false);
            return CommandResults.Success();
        }
        catch (OperationCanceledException) when (attempt.IsCancellationRequested)
        {
            return CommandResults.Failure("Blob reseed was cancelled.");
        }
        catch (Exception ex)
        {
            return CommandResults.Failure(ex.Message);
        }
    }

    private async Task RunAsync(FlociAzureBlobSeedResource seed, bool overwrite, CancellationToken cancellationToken)
    {
        SeedSlot slot = _slots.GetOrAdd(seed, static _ => new SeedSlot());
        await slot.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        ILogger logger = loggers.GetLogger(seed);

        try
        {
            await PublishStartingAsync(seed).ConfigureAwait(false);
            string connectionString = await ResolveConnectionStringAsync(seed, cancellationToken).ConfigureAwait(false);
            await FlociBlobSeedUploader.SeedAsync(seed, connectionString, overwrite, logger, cancellationToken).ConfigureAwait(false);
            await notifications.PublishUpdateAsync(seed, state => state with
            {
                State = KnownResourceStates.Finished,
                ExitCode = 0,
                StopTimeStamp = DateTime.UtcNow
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("Blob seed '{ResourceName}' was cancelled.", seed.Name);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Blob seed '{ResourceName}' failed.", seed.Name);
            await notifications.PublishUpdateAsync(seed, state => state with
            {
                State = KnownResourceStates.FailedToStart,
                ExitCode = 1,
                StopTimeStamp = DateTime.UtcNow
            }).ConfigureAwait(false);

            if (overwrite)
            {
                throw;
            }
        }
        finally
        {
            slot.Gate.Release();
        }
    }

    private async Task PublishStartingAsync(FlociAzureBlobSeedResource seed)
    {
        await notifications.PublishUpdateAsync(seed, state => state with
        {
            State = KnownResourceStates.Starting,
            ExitCode = null,
            StopTimeStamp = null
        }).ConfigureAwait(false);
    }

    private static async Task<string> ResolveConnectionStringAsync(FlociAzureBlobSeedResource seed, CancellationToken cancellationToken)
    {
        string? connectionString = await seed.Parent.ConnectionStringExpression.GetValueAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException($"The Floci Azure Storage resource '{seed.Parent.Name}' did not provide a connection string.");
        }

        string? expectedEndpoint = await seed.Parent.ServiceEndpoint.GetValueAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(expectedEndpoint))
        {
            throw new InvalidOperationException($"The Floci Azure Storage resource '{seed.Parent.Name}' did not provide a blob endpoint.");
        }

        DbConnectionStringBuilder builder = new()
        {
            ConnectionString = connectionString
        };

        if (!builder.TryGetValue("BlobEndpoint", out object? blobEndpoint) ||
            blobEndpoint is not string endpoint ||
            !string.Equals(endpoint.TrimEnd('/'), expectedEndpoint.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"The connection string for '{seed.Parent.Name}' does not target the selected Floci Azure emulator.");
        }

        if (!builder.TryGetValue("AccountName", out object? accountName) ||
            accountName is not string account ||
            !string.Equals(account, seed.Parent.AccountName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The connection string for '{seed.Parent.Name}' does not use the selected Floci Azure storage account.");
        }

        return connectionString;
    }

    private sealed class SeedSlot
    {
        private readonly object _sync = new();
        private CancellationTokenSource? _attempt;

        public SemaphoreSlim Gate { get; } = new(1, 1);

        public Task? Current { get; private set; }

        public CancellationTokenSource BeginAttempt(CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                CancelCurrent();
                CancellationTokenSource attempt = cancellationToken.CanBeCanceled
                    ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                    : new CancellationTokenSource();
                _attempt = attempt;
                return attempt;
            }
        }

        public void Track(Task task)
        {
            Current = task;
        }

        public void CancelCurrent()
        {
            lock (_sync)
            {
                if (_attempt is { IsCancellationRequested: false })
                {
                    _attempt.Cancel();
                }
            }
        }
    }
}
