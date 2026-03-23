using GpuIdleShutdownHost.Models;
using GpuIdleShutdownHost.Persistence;

namespace GpuIdleShutdownHost.Services;

public sealed class AuditLogService
{
    private readonly MetricsRepository _repository;

    public AuditLogService(MetricsRepository repository)
    {
        _repository = repository;
    }

    public Task WriteAsync(string level, string eventType, string source, string message, object? details, CancellationToken cancellationToken)
    {
        var detailsJson = FormatDetails(details);
        return _repository.WriteLogAsync(
            new AuditLogEntry(0, DateTimeOffset.UtcNow, level, eventType, source, message, detailsJson),
            cancellationToken);
    }

    private static string? FormatDetails(object? details)
    {
        if (details is null)
        {
            return null;
        }

        return details as string ?? details.ToString();
    }
}
