using System.Text.Json.Serialization;
using GpuIdleShutdownHost.Config;

namespace GpuIdleShutdownHost.Models;

public sealed record ErrorResponse(string Error, string Message);
public sealed record CommandResponse(string Status, string Message);
public sealed record ActionExecutionItem(string ActionId, string Name, string Type, string Status, string Message, int Attempts);
public sealed record ExecutionResponse(string Status, string Trigger, DateTimeOffset StartedAtUtc, DateTimeOffset CompletedAtUtc, List<ActionExecutionItem> Actions, string Message);
public sealed record GpuStatusItem(string Key, string Label, int? Index, string? Uuid, double GpuUtilizationPercent, double MemoryUtilizationPercent, double MemoryUsedMb, double MemoryTotalMb, bool IsBelowThreshold);
public sealed record StatusResponse(string MonitorState, bool IsPaused, bool ExecutionInProgress, DateTimeOffset? LowUtilizationSinceUtc, double LowUtilizationElapsedSeconds, double PreIdleDelaySeconds, double EffectiveCountingElapsedSeconds, double ThresholdSeconds, DateTimeOffset? CooldownUntilUtc, double CooldownRemainingSeconds, DateTimeOffset? LastSampleAtUtc, SystemMetricPoint? LastSystemSample, List<GpuStatusItem> Gpus, string? LastActionSummary, string DisplayTimeZoneId);
public sealed record SystemMetricPoint(DateTimeOffset CapturedAtUtc, double? CpuUsagePercent, double? MemoryUsagePercent, string MonitorState);
public sealed record GpuMetricPoint(DateTimeOffset CapturedAtUtc, double GpuUtilizationPercent, double MemoryUtilizationPercent, double MemoryUsedMb, double MemoryTotalMb);
public sealed record GpuMetricSeries(string Key, string Label, List<GpuMetricPoint> Points);
public sealed record MetricsResponse(DateTimeOffset GeneratedAtUtc, int RangeMinutes, List<SystemMetricPoint> System, List<GpuMetricSeries> Gpus);
public sealed record AuditLogEntry(long Id, DateTimeOffset CreatedAtUtc, string Level, string EventType, string Source, string Message, string? DetailsJson);
public sealed record LogListResponse(int Total, List<AuditLogEntry> Items);
public sealed record LogQuery(int Skip, int Take, string? Level, string? EventType);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(AppConfig))]
[JsonSerializable(typeof(ErrorResponse))]
[JsonSerializable(typeof(CommandResponse))]
[JsonSerializable(typeof(ActionExecutionItem))]
[JsonSerializable(typeof(List<ActionExecutionItem>))]
[JsonSerializable(typeof(ExecutionResponse))]
[JsonSerializable(typeof(GpuStatusItem))]
[JsonSerializable(typeof(List<GpuStatusItem>))]
[JsonSerializable(typeof(StatusResponse))]
[JsonSerializable(typeof(SystemMetricPoint))]
[JsonSerializable(typeof(List<SystemMetricPoint>))]
[JsonSerializable(typeof(GpuMetricPoint))]
[JsonSerializable(typeof(List<GpuMetricPoint>))]
[JsonSerializable(typeof(GpuMetricSeries))]
[JsonSerializable(typeof(List<GpuMetricSeries>))]
[JsonSerializable(typeof(MetricsResponse))]
[JsonSerializable(typeof(AuditLogEntry))]
[JsonSerializable(typeof(List<AuditLogEntry>))]
[JsonSerializable(typeof(LogListResponse))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class ApiJsonContext : JsonSerializerContext
{
}
