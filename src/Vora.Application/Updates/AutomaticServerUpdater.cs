using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Settings;
using Vora.Application.Settings.Schedules;

namespace Vora.Application.Updates;

public enum AutomaticUpdateStep
{
    Off,
    OutsideWindow,
    AlreadyUpdating,
    NoUpdate,
    FailedBefore,
    Busy,
    Started
}

public sealed record AutomaticUpdateDecision(AutomaticUpdateStep Step, string? Version = null, ServerActivityCounts? Activity = null);

public sealed class AutomaticServerUpdater(
    IServiceScopeFactory scopes,
    ServerInstall install,
    RunningServerVersion running,
    ServerUpdateState state,
    ServerUpdateRunner runner,
    TimeProvider clock,
    ILogger<AutomaticServerUpdater> logger)
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan RecordingMargin = TimeSpan.FromMinutes(30);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime? _openWindow;
    private string? _waitingFor;
    private string? _lastReason;
    private string? _refusedVersion;
    private bool _started;

    public async Task<AutomaticUpdateDecision> TickAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await DecideAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<AutomaticUpdateDecision> DecideAsync()
    {
        if (!install.CanUpdate) return new AutomaticUpdateDecision(AutomaticUpdateStep.Off);

        using var scope = scopes.CreateScope();
        var settings = await scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>().GetSettingsAsync();
        if (!settings.AutomaticUpdatesEnabled)
        {
            ForgetWindow();
            return new AutomaticUpdateDecision(AutomaticUpdateStep.Off);
        }

        var window = new AutomaticUpdateWindow(settings.AutomaticUpdateWindowStart, settings.AutomaticUpdateWindowEnd);
        var utcNow = clock.GetUtcNow().UtcDateTime;
        var localNow = settings.NowFor(ServerSchedules.AutomaticUpdates, utcNow);
        if (window.OpenedAt(localNow) is not { } opened || window.Remaining(localNow) is not { } remaining)
        {
            CloseWindow(window);
            return new AutomaticUpdateDecision(AutomaticUpdateStep.OutsideWindow);
        }

        if (_openWindow != opened)
        {
            ForgetWindow();
            _openWindow = opened;
            logger.LogInformation("The automatic update window ({Window}) is open.", window.Describe());
        }

        if (state.IsUpdating)
        {
            _waitingFor = null;
            return new AutomaticUpdateDecision(AutomaticUpdateStep.AlreadyUpdating, state.Progress?.Version);
        }

        if (state.LastCheck?.Found is not { } update)
        {
            _waitingFor = null;
            return new AutomaticUpdateDecision(AutomaticUpdateStep.NoUpdate);
        }

        if (AutomaticUpdateRecord.FailedBefore(install.UpdatesFolder, update.Version, running.Version))
        {
            if (_refusedVersion != update.Version)
            {
                _refusedVersion = update.Version;
                logger.LogInformation("Vora {Version} is not installed automatically: an earlier attempt to install it failed. Update on the Settings page still tries it.", update.Version);
            }
            _waitingFor = null;
            return new AutomaticUpdateDecision(AutomaticUpdateStep.FailedBefore, update.Version);
        }

        _waitingFor = update.Version;
        var activity = await scope.ServiceProvider.GetRequiredService<IServerActivity>().CountAsync(utcNow + remaining + RecordingMargin);
        if (activity.Busy)
        {
            var reason = activity.Describe();
            if (reason != _lastReason)
            {
                _lastReason = reason;
                logger.LogInformation("The automatic update to Vora {Version} is waiting: {Busy}.", update.Version, reason);
            }
            return new AutomaticUpdateDecision(AutomaticUpdateStep.Busy, update.Version, activity);
        }

        if (!runner.TryStart(update, automatic: true))
        {
            return new AutomaticUpdateDecision(AutomaticUpdateStep.AlreadyUpdating, state.Progress?.Version);
        }

        _started = true;
        logger.LogInformation("Installing Vora {Version} automatically (running {Running}, window {Window}).", update.Version, running.Version, window.Describe());
        return new AutomaticUpdateDecision(AutomaticUpdateStep.Started, update.Version);
    }

    private void CloseWindow(AutomaticUpdateWindow window)
    {
        if (_openWindow is not null && !_started && _waitingFor is { } version)
        {
            logger.LogInformation(
                "The automatic update window ({Window}) closed without installing Vora {Version}: {Reason}. It tries again in the next window.",
                window.Describe(), version, _lastReason ?? "it was not started");
        }
        ForgetWindow();
    }

    private void ForgetWindow()
    {
        _openWindow = null;
        _waitingFor = null;
        _lastReason = null;
        _started = false;
    }
}
