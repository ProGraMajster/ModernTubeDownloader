using System.Diagnostics;
using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Services;

internal enum StartupPhase { Initialize, Check, Available, Download, Verify, PrepareInstall, Offline, UpdateFailed, StartServices, Ready, LoadSettings, CreateServices, LoadData, Tools, ConstructUi }
internal enum StartupUpdateChoice { Continue, UpdateNow, Later, Skip }
internal sealed record StartupUpdateOffer(string Version, bool CanInstall);

internal sealed class StartupCoordinator(ApplicationUpdateService updates, IAppLogger logger, Guid operationId,
    TimeSpan? budget = null) : IDisposable
{
    private readonly TimeSpan startupBudget = budget ?? TimeSpan.FromSeconds(8);
    private readonly CancellationTokenSource cancellation = new();
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private long lastTransition = Stopwatch.GetTimestamp();
    internal CancellationTokenSource Cancellation => cancellation;
    internal TimeSpan Remaining
    {
        get { var remaining = startupBudget - elapsed.Elapsed; return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero; }
    }
    internal StartupPhase Phase { get; private set; } = StartupPhase.Initialize;
    internal StartupUpdateOutcome Outcome { get; private set; }
    internal string? AcceptedVersion { get; private set; }
    internal string? TargetVersion => updates.StartupTargetVersion;
    internal StartupTransfer? Transfer => updates.StartupProgress;
    internal event EventHandler? Changed;

    internal async Task<StartupUpdateOutcome> PrepareAsync(bool installAtStartup, Func<CancellationToken, Task<bool>> readPendingWork,
        Func<bool> hasPendingWork, Func<StartupUpdateOffer, CancellationToken, Task<StartupUpdateChoice>>? choose = null)
    {
        updates.Changed += UpdateChanged;
        Record(DiagnosticStage.Startup, DiagnosticOutcome.Started);
        using var deadline = new CancellationTokenSource(Remaining);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token, deadline.Token);
        try
        {
            if (installAtStartup)
            {
                var pending = await readPendingWork(linked.Token);
                Outcome = await updates.PrepareStartupAsync(true, () => pending || hasPendingWork(), linked.Token, operationId: operationId);
            }
            else
            {
                Outcome = await updates.CheckForStartupAsync(linked.Token, operationId);
                if (Outcome == StartupUpdateOutcome.Available && TargetVersion is { } offered && choose is not null)
                {
                    Report(StartupPhase.Available);
                    await ApplyChoiceAsync(offered, choose);
                }
            }

            switch (Outcome)
            {
                case StartupUpdateOutcome.Available: Report(StartupPhase.Available); break;
                case StartupUpdateOutcome.TimedOut:
                case StartupUpdateOutcome.Offline: Report(StartupPhase.Offline); break;
                case StartupUpdateOutcome.Failed: Report(StartupPhase.UpdateFailed); break;
                case StartupUpdateOutcome.Ready: Report(StartupPhase.PrepareInstall); break;
            }
            Record(DiagnosticStage.Check, Outcome switch
            {
                StartupUpdateOutcome.NotRequested or StartupUpdateOutcome.Deferred => DiagnosticOutcome.Skipped,
                StartupUpdateOutcome.Failed => DiagnosticOutcome.Failed,
                StartupUpdateOutcome.Offline => DiagnosticOutcome.Unavailable,
                _ => DiagnosticOutcome.Completed
            }, new(Code: (int)Outcome));
        }
        catch (OperationCanceledException)
        {
            Outcome = cancellation.IsCancellationRequested ? StartupUpdateOutcome.Deferred : StartupUpdateOutcome.TimedOut;
            if (installAtStartup || AcceptedVersion is not null) await updates.RecordStartupOutcomeAsync(Outcome);
            if (Outcome == StartupUpdateOutcome.TimedOut) Report(StartupPhase.Offline);
            Record(DiagnosticStage.Check, cancellation.IsCancellationRequested ? DiagnosticOutcome.Cancelled : DiagnosticOutcome.Unavailable,
                new(Code: (int)Outcome));
        }
        finally { updates.Changed -= UpdateChanged; }
        return Outcome;

        async Task ApplyChoiceAsync(string version, Func<StartupUpdateOffer, CancellationToken, Task<StartupUpdateChoice>> presenter)
        {
            var pending = hasPendingWork();
            if (!pending && updates.CanOfferStartupInstall(version))
                pending = await readPendingWork(linked.Token);
            var canInstall = !pending && !hasPendingWork() && updates.CanOfferStartupInstall(version);
            StartupUpdateChoice choice;
            try { choice = await presenter(new(version, canInstall), linked.Token); }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellation.IsCancellationRequested)
            {
                return; // Normal startup when the available offer expires without a choice.
            }
            linked.Token.ThrowIfCancellationRequested();
            switch (choice)
            {
                case StartupUpdateChoice.UpdateNow when canInstall && !hasPendingWork() && updates.CanOfferStartupInstall(version):
                    if (await readPendingWork(linked.Token) || hasPendingWork())
                    {
                        Outcome = StartupUpdateOutcome.Deferred;
                        break;
                    }
                    AcceptedVersion = version;
                    Outcome = await updates.PrepareStartupAsync(true, hasPendingWork, linked.Token, operationId: operationId, acceptedVersion: version);
                    break;
                case StartupUpdateChoice.UpdateNow:
                    Outcome = StartupUpdateOutcome.Deferred;
                    break;
                case StartupUpdateChoice.Later:
                case StartupUpdateChoice.Skip:
                    if (await updates.DeferVersionAsync(choice == StartupUpdateChoice.Skip, version, linked.Token))
                        Outcome = StartupUpdateOutcome.Deferred;
                    break;
            }
        }
    }

    internal void Report(StartupPhase phase)
    {
        if (Phase != phase)
        {
            var now = Stopwatch.GetTimestamp();
            logger.Event(new(DiagnosticModule.Application, DiagnosticStage.Startup, DiagnosticOutcome.Progress,
                OperationId: operationId, DurationMs: (long)Stopwatch.GetElapsedTime(lastTransition, now).TotalMilliseconds,
                Counts: new(Code: (int)phase, Context: (int)Phase)));
            lastTransition = now;
            Phase = phase;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateChanged(object? sender, EventArgs args)
    {
        switch (updates.StatusKey)
        {
            case "Updates.Checking": Report(StartupPhase.Check); break;
            case "Updates.Available" when TargetVersion is not null: Report(StartupPhase.Available); break;
            case "Updates.Downloading": Report(StartupPhase.Download); break;
            case "Startup.Verify": Report(StartupPhase.Verify); break;
        }
    }

    private void Record(DiagnosticStage stage, DiagnosticOutcome outcome, DiagnosticCounters? counts = null) =>
        logger.Event(new(DiagnosticModule.Application, stage, outcome, OperationId: operationId,
            DurationMs: elapsed.ElapsedMilliseconds, Counts: counts));

    internal void Complete() { Report(StartupPhase.Ready); Record(DiagnosticStage.Startup, DiagnosticOutcome.Completed); }

    public void Dispose() => cancellation.Dispose();
}
