using GpuIdleShutdownHost.Config;
using GpuIdleShutdownHost.Models;

namespace GpuIdleShutdownHost.Services;

public sealed class MonitoringStateStore
{
    private readonly object _lock = new();
    private MonitoringSnapshot? _lastSnapshot;
    private DateTimeOffset? _lowUtilizationSinceUtc;
    private DateTimeOffset? _cooldownUntilUtc;
    private string? _lastActionSummary;
    private bool _isPaused;
    private bool _executionInProgress;

    public void UpdateSnapshot(MonitoringSnapshot snapshot)
    {
        lock (_lock)
        {
            _lastSnapshot = snapshot;
        }
    }

    public void SetLowUtilizationSince(DateTimeOffset? value)
    {
        lock (_lock)
        {
            _lowUtilizationSinceUtc = value;
        }
    }

    public void SetCooldownUntil(DateTimeOffset? value)
    {
        lock (_lock)
        {
            _cooldownUntilUtc = value;
        }
    }

    public void ResetLowUtilizationWindow()
    {
        lock (_lock)
        {
            _lowUtilizationSinceUtc = null;
        }
    }

    public void SetLastActionSummary(string? summary)
    {
        lock (_lock)
        {
            _lastActionSummary = summary;
        }
    }

    public void SetPaused(bool paused)
    {
        lock (_lock)
        {
            _isPaused = paused;
            if (paused)
            {
                _lowUtilizationSinceUtc = null;
            }
        }
    }

    public bool IsPaused()
    {
        lock (_lock)
        {
            return _isPaused;
        }
    }

    public void SetExecutionInProgress(bool value)
    {
        lock (_lock)
        {
            _executionInProgress = value;
        }
    }

    public bool IsInCooldown(DateTimeOffset nowUtc)
    {
        lock (_lock)
        {
            return _cooldownUntilUtc is not null && _cooldownUntilUtc > nowUtc;
        }
    }

    public StatusResponse GetStatusResponse(AppConfig config)
    {
        lock (_lock)
        {
            var nowUtc = DateTimeOffset.UtcNow;
            var state = _isPaused ? "paused" : _executionInProgress ? "executing" : ResolveState(nowUtc);
            var thresholdSeconds = Math.Max(1, config.IdleRules.SustainMinutes) * 60.0;
            var preIdleDelaySeconds = Math.Max(0, config.IdleRules.PreIdleDelayMinutes) * 60.0;
            var lowElapsed = _lowUtilizationSinceUtc is null ? 0 : Math.Max(0, (nowUtc - _lowUtilizationSinceUtc.Value).TotalSeconds);
            var effectiveElapsed = Math.Max(0, lowElapsed - preIdleDelaySeconds);
            var cooldownRemaining = _cooldownUntilUtc is null ? 0 : Math.Max(0, (_cooldownUntilUtc.Value - nowUtc).TotalSeconds);

            return new StatusResponse(
                state,
                _isPaused,
                _executionInProgress,
                _lowUtilizationSinceUtc,
                lowElapsed,
                preIdleDelaySeconds,
                effectiveElapsed,
                thresholdSeconds,
                _cooldownUntilUtc,
                cooldownRemaining,
                _lastSnapshot?.CapturedAtUtc,
                _lastSnapshot is null ? null : new SystemMetricPoint(_lastSnapshot.CapturedAtUtc, _lastSnapshot.CpuUsagePercent, _lastSnapshot.MemoryUsagePercent, _lastSnapshot.MonitorState),
                _lastSnapshot?.Gpus.Select(static gpu => new GpuStatusItem(gpu.Key, gpu.Label, gpu.Index, gpu.Uuid, gpu.GpuUtilizationPercent, gpu.MemoryUtilizationPercent, gpu.MemoryUsedMb, gpu.MemoryTotalMb, gpu.IsBelowThreshold)).ToList() ?? [],
                _lastActionSummary,
                config.Monitoring.DisplayTimeZoneId);
        }
    }

    private string ResolveState(DateTimeOffset nowUtc)
    {
        if (_cooldownUntilUtc is not null && _cooldownUntilUtc > nowUtc)
        {
            return "cooldown";
        }

        if (_lowUtilizationSinceUtc is not null)
        {
            return "low-utilization";
        }

        return _lastSnapshot?.MonitorState ?? "idle";
    }
}
