namespace GpuIdleShutdownHost.Config;

public sealed class AppConfig
{
    public ServerConfig Server { get; init; } = new();
    public AuthConfig Auth { get; init; } = new();
    public MonitoringConfig Monitoring { get; init; } = new();
    public IdleRulesConfig IdleRules { get; init; } = new();
    public List<GpuTargetConfig> GpuTargets { get; init; } = [];
    public List<ShutdownActionConfig> Actions { get; init; } = [];
    public ApiConfig Api { get; init; } = new();
    public StorageConfig Storage { get; init; } = new();
}

public sealed class ServerConfig
{
    public string ListenUrl { get; init; } = "http://0.0.0.0:5099";
    public bool EnableUi { get; init; } = true;
    public string DashboardPath { get; init; } = "/dashboard";
    public string LogPagePath { get; init; } = "/logs";
}

public sealed class AuthConfig
{
    public string Secret { get; init; } = string.Empty;
    public string HeaderName { get; init; } = "X-Auth-Secret";
    public string QueryParameterName { get; init; } = "token";
}

public sealed class MonitoringConfig
{
    public int SampleIntervalSeconds { get; init; } = 15;
    public int DefaultMetricsRangeMinutes { get; init; } = 180;
    public string DisplayTimeZoneId { get; init; } = "UTC";
}

public sealed class IdleRulesConfig
{
    public string Mode { get; init; } = "all";
    public double MemoryUtilizationThresholdPercent { get; init; } = 10;
    public int PreIdleDelayMinutes { get; init; } = 0;
    public int SustainMinutes { get; init; } = 10;
    public int CooldownMinutes { get; init; } = 30;
}

public sealed class GpuTargetConfig
{
    public bool Enabled { get; init; } = true;
    public int? Index { get; init; }
    public string? Uuid { get; init; }
    public string? Name { get; init; }
}

public sealed class ShutdownActionConfig
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public bool Enabled { get; init; } = true;
    public string Type { get; init; } = string.Empty;
    public WebhookActionConfig? Webhook { get; init; }
    public LocalActionConfig? Local { get; init; }
}

public sealed class WebhookActionConfig
{
    public string Url { get; init; } = string.Empty;
    public string Method { get; init; } = "POST";
    public int TimeoutSeconds { get; init; } = 10;
    public int MaxAttempts { get; init; } = 1;
    public Dictionary<string, string> Headers { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string? Body { get; init; }
    public string? ContentType { get; init; } = "application/json";
}

public sealed class LocalActionConfig
{
    public string WindowsCommand { get; init; } = "shutdown";
    public string WindowsArguments { get; init; } = "/s /t 0";
    public string LinuxCommand { get; init; } = "systemctl";
    public string LinuxArguments { get; init; } = "poweroff";
    public int TimeoutSeconds { get; init; } = 20;
}

public sealed class ApiConfig
{
    public bool AllowManualExecuteShutdown { get; init; } = true;
    public bool AllowTestWebhook { get; init; } = true;
    public bool AllowPauseResume { get; init; } = true;
    public bool AllowResetWindow { get; init; } = true;
}

public sealed class StorageConfig
{
    public string SqlitePath { get; init; } = "data/monitor.db";
    public int RetentionDays { get; init; } = 30;
}
