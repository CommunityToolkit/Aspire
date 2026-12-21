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

    internal Task StartAutomaticAsync(FlociAzureBlobSeedResource seed, CancellationToken applicationStopping)
    {
        SeedSlot slot = _slots.GetOrAdd(seed, static _ => new SeedSlot());
        slot.CapturePreviousFinished(notifications, seed);
        CancellationTokenSource attempt = slot.BeginAttempt(applicationStopping);
        Task task = RunAsync(seed, overwrite: false, attempt);
        slot.Track(task);
        return Task.CompletedTask;
    }

    internal async Task CancelAsync(FlociAzureBlobSeedResource seed, DateTime stoppedAt)
    {
        if (!_slots.TryGetValue(seed, out SeedSlot? slot))
        {
            return;
        }

        CancellationTokenSource? attempt = slot.CurrentAttempt;
        if (attempt is null || slot.AttemptStartedAt > stoppedAt)
        {
            return;
        }

        Task? current = slot.Current;
        slot.Cancel(attempt);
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

        if (attempt is not null && slot.IsCurrent(attempt))
        {
            await RestoreAfterCancelAsync(seed, slot).ConfigureAwait(false);
        }
    }

    internal async Task<ExecuteCommandResult> ReseedAsync(FlociAzureBlobSeedResource seed, CancellationToken cancellationToken)
    {
        SeedSlot slot = _slots.GetOrAdd(seed, static _ => new SeedSlot());
        slot.CapturePreviousFinished(notifications, seed);
        CancellationTokenSource attempt = slot.BeginAttempt(cancellationToken);
        Task<ExecuteCommandResult> task = ReseedTrackedAsync(seed, attempt);
        slot.Track(task);
        return await task.ConfigureAwait(false);
    }

    private async Task<ExecuteCommandResult> ReseedTrackedAsync(FlociAzureBlobSeedResource seed, CancellationTokenSource attempt)
    {
        try
        {
            await RunAsync(seed, overwrite: true, attempt).ConfigureAwait(false);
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

    private async Task RunAsync(FlociAzureBlobSeedResource seed, bool overwrite, CancellationTokenSource attempt)
    {
        SeedSlot slot = _slots.GetOrAdd(seed, static _ => new SeedSlot());
        await slot.Gate.WaitAsync(attempt.Token).ConfigureAwait(false);
        ILogger logger = loggers.GetLogger(seed);

        try
        {
            await PublishStartingAsync(seed).ConfigureAwait(false);
            EnsureEmulatorRunning(seed);
            string connectionString = await ResolveConnectionStringAsync(seed, attempt.Token).ConfigureAwait(false);
            await FlociBlobSeedUploader.SeedAsync(seed, connectionString, overwrite, logger, attempt.Token).ConfigureAwait(false);
            await PublishTerminalAsync(seed, KnownResourceStates.Finished, 0).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (attempt.IsCancellationRequested)
        {
            logger.LogInformation("Blob seed '{ResourceName}' was cancelled.", seed.Name);
            if (slot.IsCurrent(attempt))
            {
                await RestoreAfterCancelAsync(seed, slot).ConfigureAwait(false);
            }

            throw;
        }
        catch (ObjectDisposedException) when (attempt.IsCancellationRequested)
        {
            if (slot.IsCurrent(attempt))
            {
                await RestoreAfterCancelAsync(seed, slot).ConfigureAwait(false);
            }

            throw new OperationCanceledException(attempt.Token);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Blob seed '{ResourceName}' failed.", seed.Name);
            await PublishTerminalAsync(seed, KnownResourceStates.FailedToStart, 1).ConfigureAwait(false);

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
        DateTime started = DateTime.UtcNow;
        await notifications.PublishUpdateAsync(seed, state => state with
        {
            State = KnownResourceStates.Starting,
            ExitCode = null,
            StartTimeStamp = started,
            StopTimeStamp = null
        }).ConfigureAwait(false);
    }

    private async Task PublishTerminalAsync(
        FlociAzureBlobSeedResource seed,
        string stateName,
        int exitCode)
    {
        DateTime started = notifications.TryGetCurrentState(seed.Name, out ResourceEvent? current) &&
            current.Snapshot.StartTimeStamp is DateTime start
            ? start
            : DateTime.UtcNow;
        DateTime stopped = DateTime.UtcNow;
        await notifications.PublishUpdateAsync(seed, state => state with
        {
            State = stateName,
            ExitCode = exitCode,
            StartTimeStamp = started,
            StopTimeStamp = stopped
        }).ConfigureAwait(false);
    }

    private async Task RestoreAfterCancelAsync(FlociAzureBlobSeedResource seed, SeedSlot slot)
    {
        if (!notifications.TryGetCurrentState(seed.Name, out ResourceEvent? current) ||
            current.Snapshot.State?.Text != KnownResourceStates.Starting)
        {
            return;
        }

        if (slot.TryGetPreviousFinished(out FinishedSnapshot previous))
        {
            await notifications.PublishUpdateAsync(seed, state => state with
            {
                State = KnownResourceStates.Finished,
                ExitCode = previous.ExitCode,
                StartTimeStamp = previous.StartTimeStamp,
                StopTimeStamp = previous.StopTimeStamp
            }).ConfigureAwait(false);
            return;
        }

        DateTime started = current.Snapshot.StartTimeStamp ?? DateTime.UtcNow;
        await notifications.PublishUpdateAsync(seed, state => state with
        {
            State = KnownResourceStates.Exited,
            ExitCode = 1,
            StartTimeStamp = started,
            StopTimeStamp = DateTime.UtcNow
        }).ConfigureAwait(false);
    }

    private void EnsureEmulatorRunning(FlociAzureBlobSeedResource seed)
    {
        string emulatorName = seed.Parent.Parent.Name;
        if (!notifications.TryGetCurrentState(emulatorName, out ResourceEvent? current) ||
            current.Snapshot.State?.Text != KnownResourceStates.Running)
        {
            throw new InvalidOperationException($"The Floci Azure emulator '{emulatorName}' is not running.");
        }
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
        private DateTime _attemptStartedAt;
        private FinishedSnapshot? _previousFinished;

        public SemaphoreSlim Gate { get; } = new(1, 1);

        public Task? Current { get; private set; }

        public CancellationTokenSource? CurrentAttempt
        {
            get
            {
                lock (_sync)
                {
                    return _attempt;
                }
            }
        }

        public DateTime AttemptStartedAt
        {
            get
            {
                lock (_sync)
                {
                    return _attemptStartedAt;
                }
            }
        }

        public CancellationTokenSource BeginAttempt(CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                CancelUnlocked(_attempt);
                CancellationTokenSource attempt = cancellationToken.CanBeCanceled
                    ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                    : new CancellationTokenSource();
                _attempt = attempt;
                _attemptStartedAt = DateTime.UtcNow;
                return attempt;
            }
        }

        public void Track(Task task)
        {
            Current = task;
        }

        public void Cancel(CancellationTokenSource? attempt)
        {
            lock (_sync)
            {
                CancelUnlocked(attempt);
            }
        }

        public bool IsCurrent(CancellationTokenSource attempt)
        {
            lock (_sync)
            {
                return ReferenceEquals(_attempt, attempt);
            }
        }

        public void CapturePreviousFinished(ResourceNotificationService notifications, FlociAzureBlobSeedResource seed)
        {
            lock (_sync)
            {
                if (notifications.TryGetCurrentState(seed.Name, out ResourceEvent? current) &&
                    current.Snapshot.State?.Text == KnownResourceStates.Finished)
                {
                    _previousFinished = new FinishedSnapshot(
                        current.Snapshot.ExitCode,
                        current.Snapshot.StartTimeStamp,
                        current.Snapshot.StopTimeStamp);
                    return;
                }

                if (current?.Snapshot.State?.Text == KnownResourceStates.Starting)
                {
                    return;
                }

                _previousFinished = null;
            }
        }

        public bool TryGetPreviousFinished(out FinishedSnapshot previous)
        {
            lock (_sync)
            {
                if (_previousFinished is null)
                {
                    previous = default;
                    return false;
                }

                previous = _previousFinished.Value;
                return true;
            }
        }

        private void CancelUnlocked(CancellationTokenSource? attempt)
        {
            if (attempt is not null && ReferenceEquals(_attempt, attempt) && !attempt.IsCancellationRequested)
            {
                attempt.Cancel();
            }
        }
    }

    private readonly record struct FinishedSnapshot(
        int? ExitCode,
        DateTime? StartTimeStamp,
        DateTime? StopTimeStamp);
}
