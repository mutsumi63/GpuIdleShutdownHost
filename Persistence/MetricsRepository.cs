using GpuIdleShutdownHost.Config;
using GpuIdleShutdownHost.Models;
using Microsoft.Data.Sqlite;

namespace GpuIdleShutdownHost.Persistence;

public sealed class MetricsRepository
{
    private readonly string _connectionString;
    private readonly AppConfig _config;

    public MetricsRepository(AppConfig config)
    {
        _config = config;
        var fullPath = Path.GetFullPath(config.Storage.SqlitePath, AppContext.BaseDirectory);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
        }.ToString();

        Initialize();
    }

    public async Task InsertSnapshotAsync(MonitoringSnapshot snapshot, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        var insertMetric = connection.CreateCommand();
        insertMetric.Transaction = transaction;
        insertMetric.CommandText =
            """
            INSERT INTO metric_samples(captured_at_utc, cpu_usage_percent, memory_usage_percent, monitor_state)
            VALUES ($capturedAtUtc, $cpuUsagePercent, $memoryUsagePercent, $monitorState);
            SELECT last_insert_rowid();
            """;
        insertMetric.Parameters.AddWithValue("$capturedAtUtc", snapshot.CapturedAtUtc.UtcDateTime);
        insertMetric.Parameters.AddWithValue("$cpuUsagePercent", (object?)snapshot.CpuUsagePercent ?? DBNull.Value);
        insertMetric.Parameters.AddWithValue("$memoryUsagePercent", (object?)snapshot.MemoryUsagePercent ?? DBNull.Value);
        insertMetric.Parameters.AddWithValue("$monitorState", snapshot.MonitorState);
        var sampleId = (long)(await insertMetric.ExecuteScalarAsync(cancellationToken) ?? 0L);

        foreach (var gpu in snapshot.Gpus)
        {
            var insertGpu = connection.CreateCommand();
            insertGpu.Transaction = transaction;
            insertGpu.CommandText =
                """
                INSERT INTO gpu_samples(
                    metric_sample_id,
                    gpu_key,
                    gpu_label,
                    gpu_index,
                    gpu_uuid,
                    gpu_utilization_percent,
                    memory_utilization_percent,
                    memory_used_mb,
                    memory_total_mb,
                    is_below_threshold)
                VALUES (
                    $metricSampleId,
                    $gpuKey,
                    $gpuLabel,
                    $gpuIndex,
                    $gpuUuid,
                    $gpuUtilizationPercent,
                    $memoryUtilizationPercent,
                    $memoryUsedMb,
                    $memoryTotalMb,
                    $isBelowThreshold
                );
                """;
            insertGpu.Parameters.AddWithValue("$metricSampleId", sampleId);
            insertGpu.Parameters.AddWithValue("$gpuKey", gpu.Key);
            insertGpu.Parameters.AddWithValue("$gpuLabel", gpu.Label);
            insertGpu.Parameters.AddWithValue("$gpuIndex", (object?)gpu.Index ?? DBNull.Value);
            insertGpu.Parameters.AddWithValue("$gpuUuid", (object?)gpu.Uuid ?? DBNull.Value);
            insertGpu.Parameters.AddWithValue("$gpuUtilizationPercent", gpu.GpuUtilizationPercent);
            insertGpu.Parameters.AddWithValue("$memoryUtilizationPercent", gpu.MemoryUtilizationPercent);
            insertGpu.Parameters.AddWithValue("$memoryUsedMb", gpu.MemoryUsedMb);
            insertGpu.Parameters.AddWithValue("$memoryTotalMb", gpu.MemoryTotalMb);
            insertGpu.Parameters.AddWithValue("$isBelowThreshold", gpu.IsBelowThreshold ? 1 : 0);
            await insertGpu.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task WriteLogAsync(AuditLogEntry entry, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO audit_logs(created_at_utc, level, event_type, source, message, details_json)
            VALUES ($createdAtUtc, $level, $eventType, $source, $message, $detailsJson);
            """;
        command.Parameters.AddWithValue("$createdAtUtc", entry.CreatedAtUtc.UtcDateTime);
        command.Parameters.AddWithValue("$level", entry.Level);
        command.Parameters.AddWithValue("$eventType", entry.EventType);
        command.Parameters.AddWithValue("$source", entry.Source);
        command.Parameters.AddWithValue("$message", entry.Message);
        command.Parameters.AddWithValue("$detailsJson", (object?)entry.DetailsJson ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<MetricsResponse> GetMetricsAsync(TimeSpan range, CancellationToken cancellationToken)
    {
        var from = DateTimeOffset.UtcNow - range;
        var system = new List<SystemMetricPoint>();
        var gpuMap = new Dictionary<string, GpuMetricSeries>(StringComparer.OrdinalIgnoreCase);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT
                ms.id,
                ms.captured_at_utc,
                ms.cpu_usage_percent,
                ms.memory_usage_percent,
                ms.monitor_state,
                gs.gpu_key,
                gs.gpu_label,
                gs.gpu_utilization_percent,
                gs.memory_utilization_percent,
                gs.memory_used_mb,
                gs.memory_total_mb
            FROM metric_samples ms
            LEFT JOIN gpu_samples gs ON gs.metric_sample_id = ms.id
            WHERE ms.captured_at_utc >= $from
            ORDER BY ms.captured_at_utc ASC, gs.gpu_key ASC;
            """;
        command.Parameters.AddWithValue("$from", from.UtcDateTime);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var currentSampleId = -1L;
        while (await reader.ReadAsync(cancellationToken))
        {
            var sampleId = reader.GetInt64(0);
            var capturedAt = new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc));
            if (sampleId != currentSampleId)
            {
                currentSampleId = sampleId;
                system.Add(new SystemMetricPoint(
                    capturedAt,
                    reader.IsDBNull(2) ? null : reader.GetDouble(2),
                    reader.IsDBNull(3) ? null : reader.GetDouble(3),
                    reader.GetString(4)));
            }

            if (reader.IsDBNull(5))
            {
                continue;
            }

            var key = reader.GetString(5);
            if (!gpuMap.TryGetValue(key, out var series))
            {
                series = new GpuMetricSeries(key, reader.GetString(6), []);
                gpuMap.Add(key, series);
            }

            series.Points.Add(new GpuMetricPoint(
                capturedAt,
                reader.GetDouble(7),
                reader.GetDouble(8),
                reader.GetDouble(9),
                reader.GetDouble(10)));
        }

        return new MetricsResponse(DateTimeOffset.UtcNow, (int)range.TotalMinutes, system, [.. gpuMap.Values]);
    }

    public async Task<LogListResponse> GetLogsAsync(LogQuery query, CancellationToken cancellationToken)
    {
        var items = new List<AuditLogEntry>();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var countCommand = connection.CreateCommand();
        countCommand.CommandText =
            """
            SELECT COUNT(1)
            FROM audit_logs
            WHERE ($level IS NULL OR level = $level)
              AND ($eventType IS NULL OR event_type = $eventType);
            """;
        countCommand.Parameters.AddWithValue("$level", (object?)Normalize(query.Level) ?? DBNull.Value);
        countCommand.Parameters.AddWithValue("$eventType", (object?)Normalize(query.EventType) ?? DBNull.Value);
        var total = Convert.ToInt32(await countCommand.ExecuteScalarAsync(cancellationToken));

        var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, created_at_utc, level, event_type, source, message, details_json
            FROM audit_logs
            WHERE ($level IS NULL OR level = $level)
              AND ($eventType IS NULL OR event_type = $eventType)
            ORDER BY id DESC
            LIMIT $take OFFSET $skip;
            """;
        command.Parameters.AddWithValue("$level", (object?)Normalize(query.Level) ?? DBNull.Value);
        command.Parameters.AddWithValue("$eventType", (object?)Normalize(query.EventType) ?? DBNull.Value);
        command.Parameters.AddWithValue("$take", query.Take);
        command.Parameters.AddWithValue("$skip", query.Skip);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(new AuditLogEntry(
                reader.GetInt64(0),
                new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc)),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6)));
        }

        return new LogListResponse(total, items);
    }

    public async Task PruneAsync(CancellationToken cancellationToken)
    {
        var retentionDays = Math.Clamp(_config.Storage.RetentionDays, 1, 30);
        var cutoff = DateTimeOffset.UtcNow.AddDays(-retentionDays);
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand();
        command.CommandText =
            """
            DELETE FROM gpu_samples
            WHERE metric_sample_id IN (
                SELECT id FROM metric_samples WHERE captured_at_utc < $cutoff
            );
            DELETE FROM metric_samples WHERE captured_at_utc < $cutoff;
            DELETE FROM audit_logs WHERE created_at_utc < $cutoff;
            """;
        command.Parameters.AddWithValue("$cutoff", cutoff.UtcDateTime);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private void Initialize()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        var command = connection.CreateCommand();
        command.CommandText =
            """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS metric_samples(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                captured_at_utc TEXT NOT NULL,
                cpu_usage_percent REAL NULL,
                memory_usage_percent REAL NULL,
                monitor_state TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS gpu_samples(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                metric_sample_id INTEGER NOT NULL,
                gpu_key TEXT NOT NULL,
                gpu_label TEXT NOT NULL,
                gpu_index INTEGER NULL,
                gpu_uuid TEXT NULL,
                gpu_utilization_percent REAL NOT NULL,
                memory_utilization_percent REAL NOT NULL,
                memory_used_mb REAL NOT NULL,
                memory_total_mb REAL NOT NULL,
                is_below_threshold INTEGER NOT NULL,
                FOREIGN KEY(metric_sample_id) REFERENCES metric_samples(id)
            );
            CREATE TABLE IF NOT EXISTS audit_logs(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                created_at_utc TEXT NOT NULL,
                level TEXT NOT NULL,
                event_type TEXT NOT NULL,
                source TEXT NOT NULL,
                message TEXT NOT NULL,
                details_json TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_metric_samples_captured_at ON metric_samples(captured_at_utc);
            CREATE INDEX IF NOT EXISTS idx_gpu_samples_metric_sample_id ON gpu_samples(metric_sample_id);
            CREATE INDEX IF NOT EXISTS idx_audit_logs_created_at ON audit_logs(created_at_utc);
            """;
        command.ExecuteNonQuery();
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
