using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Data.Common;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Logging;

namespace CommunityToolkit.Aspire.Hosting.Floci;

internal sealed class FlociBlobSeedRunner(
    ResourceNotificationService notifications,
    ResourceLoggerService loggers)
{
    internal const string CyclePropertyName = "blob-seed.cycle";

    private readonly ConcurrentDictionary<FlociAzureBlobSeedResource, SeedSlot> _slots = new();

    internal async Task StartAutomaticAsync(FlociAzureBlobSeedResource seed)
    {
        SeedSlot slot = _slots.GetOrAdd(seed, static _ => new SeedSlot());
        CancellationTokenSource attempt = slot.BeginAttempt(CancellationToken.None);
        await PublishStartingAsync(seed, slot).ConfigureAwait(false);
        Task task = RunTrackedAsync(seed, overwrite: false, attempt);
        slot.Track(task);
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
            await PublishStartingAsync(seed, slot).ConfigureAwait(false);
        }
    }

    internal async Task<ExecuteCommandResult> ReseedAsync(FlociAzureBlobSeedResource seed, CancellationToken cancellationToken)
    {
        SeedSlot slot = _slots.GetOrAdd(seed, static _ => new SeedSlot());
        CancellationTokenSource attempt = slot.BeginAttempt(cancellationToken);
        await PublishStartingAsync(seed, slot).ConfigureAwait(false);
        Task<ExecuteCommandResult> task = ReseedTrackedAsync(seed, attempt);
        slot.Track(task);
        return await task.ConfigureAwait(false);
    }

    internal async Task RestoreStateAsync(FlociAzureBlobSeedResource seed)
    {
        if (!_slots.TryGetValue(seed, out SeedSlot? slot) || !slot.TryGetDesired(out SeedDesiredState desired))
        {
            return;
        }

        if (!notifications.TryGetCurrentState(seed.Name, out ResourceEvent? current) ||
            (current.Snapshot.State?.Text == desired.State &&
             current.Snapshot.ExitCode == desired.ExitCode &&
             current.Snapshot.StartTimeStamp == desired.StartTimeStamp &&
             current.Snapshot.StopTimeStamp == desired.StopTimeStamp))
        {
            return;
        }

        await notifications.PublishUpdateAsync(seed, state => state with
        {
            State = desired.State,
            ExitCode = desired.ExitCode,
            StartTimeStamp = desired.StartTimeStamp,
            StopTimeStamp = desired.StopTimeStamp,
            Properties = WithCycle(state.Properties, desired.Cycle)
        }).ConfigureAwait(false);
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
            int cycle = slot.NextCycle();
            await PublishStartingAsync(seed, slot, cycle).ConfigureAwait(false);
            EnsureEmulatorRunning(seed);
            string connectionString = await ResolveConnectionStringAsync(seed, cancellationToken).ConfigureAwait(false);
            await FlociBlobSeedUploader.SeedAsync(seed, connectionString, overwrite, logger, cancellationToken).ConfigureAwait(false);
            await PublishTerminalAsync(seed, slot, KnownResourceStates.Finished, 0, cycle).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("Blob seed '{ResourceName}' was cancelled.", seed.Name);
            throw;
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Blob seed '{ResourceName}' failed.", seed.Name);
            await PublishTerminalAsync(seed, slot, KnownResourceStates.FailedToStart, 1, slot.Cycle).ConfigureAwait(false);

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

    private async Task PublishStartingAsync(FlociAzureBlobSeedResource seed, SeedSlot slot, int? cycle = null)
    {
        int publishedCycle = cycle ?? slot.Cycle;
        DateTime started = DateTime.UtcNow;
        slot.SetDesired(KnownResourceStates.Starting, null, started, null, publishedCycle);
        await notifications.PublishUpdateAsync(seed, state => state with
        {
            State = KnownResourceStates.Starting,
            ExitCode = null,
            StartTimeStamp = started,
            StopTimeStamp = null,
            Properties = WithCycle(state.Properties, publishedCycle)
        }).ConfigureAwait(false);
    }

    private async Task PublishTerminalAsync(
        FlociAzureBlobSeedResource seed,
        SeedSlot slot,
        string stateName,
        int exitCode,
        int cycle)
    {
        DateTime started = slot.TryGetDesired(out SeedDesiredState desired) && desired.StartTimeStamp is DateTime start
            ? start
            : DateTime.UtcNow;
        DateTime stopped = DateTime.UtcNow;
        slot.SetDesired(stateName, exitCode, started, stopped, cycle);
        await notifications.PublishUpdateAsync(seed, state => state with
        {
            State = stateName,
            ExitCode = exitCode,
            StartTimeStamp = started,
            StopTimeStamp = stopped,
            Properties = WithCycle(state.Properties, cycle)
        }).ConfigureAwait(false);
    }

    private static ImmutableArray<ResourcePropertySnapshot> WithCycle(ImmutableArray<ResourcePropertySnapshot> properties, int cycle)
    {
        return
        [
            .. properties.Where(property => property.Name != CyclePropertyName),
            new ResourcePropertySnapshot(CyclePropertyName, cycle)
        ];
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
        private SeedDesiredState? _desired;

        public SemaphoreSlim Gate { get; } = new(1, 1);

        public Task? Current { get; private set; }

        public int Cycle { get; private set; }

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

        public int NextCycle()
        {
            lock (_sync)
            {
                Cycle++;
                return Cycle;
            }
        }

        public void SetDesired(string state, int? exitCode, DateTime? startTimeStamp, DateTime? stopTimeStamp, int cycle)
        {
            lock (_sync)
            {
                _desired = new SeedDesiredState(state, exitCode, startTimeStamp, stopTimeStamp, cycle);
            }
        }

        public bool TryGetDesired(out SeedDesiredState desired)
        {
            lock (_sync)
            {
                if (_desired is null)
                {
                    desired = default;
                    return false;
                }

                desired = _desired.Value;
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
}

internal readonly record struct SeedDesiredState(
    string State,
    int? ExitCode,
    DateTime? StartTimeStamp,
    DateTime? StopTimeStamp,
    int Cycle);
