namespace GpuIdleShutdownHost.Models;

public sealed record GpuSample(
    string Key,
    string Label,
    int? Index,
    string? Uuid,
    double GpuUtilizationPercent,
    double MemoryUtilizationPercent,
    double MemoryUsedMb,
    double MemoryTotalMb,
    bool IsBelowThreshold);

public sealed record MonitoringSnapshot(
    DateTimeOffset CapturedAtUtc,
    double? CpuUsagePercent,
    double? MemoryUsagePercent,
    string MonitorState,
    List<GpuSample> Gpus);
