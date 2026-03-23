using GpuIdleShutdownHost.Config;
using GpuIdleShutdownHost.Models;
using GpuIdleShutdownHost.Persistence;

namespace GpuIdleShutdownHost.Services;

public sealed class MonitoringService : BackgroundService
{
    private readonly AppConfig _config;
    private readonly SystemMetricsCollector _systemMetricsCollector;
    private readonly NvidiaSmiCollector _gpuCollector;
    private readonly MetricsRepository _repository;
    private readonly AuditLogService _audit;
    private readonly MonitoringStateStore _stateStore;
    private readonly ShutdownOrchestrator _orchestrator;
    private readonly ILogger<MonitoringService> _logger;

    public MonitoringService(
        AppConfig config,
        SystemMetricsCollector systemMetricsCollector,
        NvidiaSmiCollector gpuCollector,
        MetricsRepository repository,
        AuditLogService audit,
        MonitoringStateStore stateStore,
        ShutdownOrchestrator orchestrator,
        ILogger<MonitoringService> logger)
    {
        _config = config;
        _systemMetricsCollector = systemMetricsCollector;
        _gpuCollector = gpuCollector;
        _repository = repository;
        _audit = audit;
        _stateStore = stateStore;
        _orchestrator = orchestrator;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _audit.WriteAsync("info", "service.start", "monitor", "Monitoring service started.", new { _config.Monitoring.SampleIntervalSeconds }, stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_config.Monitoring.SampleIntervalSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await TickAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Monitoring tick failed.");
                await _audit.WriteAsync("error", "monitor.tick_failed", "monitor", ex.Message, new { exception = ex.ToString() }, stoppingToken);
            }

            if (!await timer.WaitForNextTickAsync(stoppingToken))
            {
                break;
            }
        }
    }

    private async Task TickAsync(CancellationToken cancellationToken)
    {
        var nowUtc = DateTimeOffset.UtcNow;
        var cpu = await _systemMetricsCollector.GetCpuUsagePercentAsync(cancellationToken);
        var memory = _systemMetricsCollector.GetMemoryUsagePercent();
        var gpus = await _gpuCollector.CollectAsync(_config, cancellationToken);
        if (gpus.Count == 0)
        {
            throw new InvalidOperationException("No configured GPUs matched the current nvidia-smi output.");
        }

        var paused = _stateStore.IsPaused();
        var aggregateLow = EvaluateAggregateLow(gpus);
        var state = paused ? "paused" : _stateStore.IsInCooldown(nowUtc) ? "cooldown" : aggregateLow ? "low-utilization" : "normal";
        var snapshot = new MonitoringSnapshot(nowUtc, cpu, memory, state, gpus);
        _stateStore.UpdateSnapshot(snapshot);

        await _repository.InsertSnapshotAsync(snapshot, cancellationToken);
        await _repository.PruneAsync(cancellationToken);

        if (paused)
        {
            _stateStore.ResetLowUtilizationWindow();
            return;
        }

        if (_stateStore.IsInCooldown(nowUtc))
        {
            return;
        }

        if (!aggregateLow)
        {
            _stateStore.ResetLowUtilizationWindow();
            return;
        }

        var status = _stateStore.GetStatusResponse(_config);
        if (status.LowUtilizationSinceUtc is null)
        {
            _stateStore.SetLowUtilizationSince(nowUtc);
            await _audit.WriteAsync("info", "monitor.low_window_started", "monitor", "Low memory utilization window started.", new { nowUtc }, cancellationToken);
            return;
        }

        var lowElapsed = nowUtc - status.LowUtilizationSinceUtc.Value;
        var effectiveElapsed = lowElapsed - TimeSpan.FromMinutes(Math.Max(0, _config.IdleRules.PreIdleDelayMinutes));
        if (effectiveElapsed < TimeSpan.FromMinutes(_config.IdleRules.SustainMinutes))
        {
            return;
        }

        _logger.LogWarning("Low utilization threshold sustained, executing configured actions.");
        var result = await _orchestrator.ExecuteConfiguredActionsAsync("automatic:gpu-idle", false, cancellationToken);
        _stateStore.SetCooldownUntil(nowUtc.AddMinutes(_config.IdleRules.CooldownMinutes));
        _stateStore.ResetLowUtilizationWindow();
        _stateStore.SetLastActionSummary($"{result.CompletedAtUtc:u} {result.Message}");
    }

    private bool EvaluateAggregateLow(List<GpuSample> gpus)
    {
        return _config.IdleRules.Mode.Trim().ToLowerInvariant() switch
        {
            "single" => gpus[0].IsBelowThreshold,
            "any" => gpus.Any(static gpu => gpu.IsBelowThreshold),
            _ => gpus.All(static gpu => gpu.IsBelowThreshold),
        };
    }
}
