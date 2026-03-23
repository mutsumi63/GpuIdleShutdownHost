using System.Text.Json;
using GpuIdleShutdownHost.Models;

namespace GpuIdleShutdownHost.Config;

internal static class AppConfigLoader
{
    public static async Task<AppConfig> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Config file was not found: {path}", path);
        }

        await using var stream = File.OpenRead(path);
        var config = await JsonSerializer.DeserializeAsync(stream, ApiJsonContext.Default.AppConfig, cancellationToken);
        if (config is null)
        {
            throw new InvalidOperationException($"Config file is empty or invalid JSON: {path}");
        }

        Validate(config);
        return config;
    }

    private static void Validate(AppConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.Server.ListenUrl))
        {
            throw new InvalidOperationException("Server.ListenUrl is required.");
        }

        _ = new Uri(config.Server.ListenUrl, UriKind.Absolute);

        if (string.IsNullOrWhiteSpace(config.Auth.Secret))
        {
            throw new InvalidOperationException("Auth.Secret is required.");
        }

        if (config.Monitoring.SampleIntervalSeconds < 2)
        {
            throw new InvalidOperationException("Monitoring.SampleIntervalSeconds must be >= 2.");
        }

        if (config.IdleRules.MemoryUtilizationThresholdPercent is < 0 or > 100)
        {
            throw new InvalidOperationException("IdleRules.MemoryUtilizationThresholdPercent must be between 0 and 100.");
        }

        if (config.IdleRules.PreIdleDelayMinutes < 0)
        {
            throw new InvalidOperationException("IdleRules.PreIdleDelayMinutes must be >= 0.");
        }

        if (config.IdleRules.SustainMinutes <= 0)
        {
            throw new InvalidOperationException("IdleRules.SustainMinutes must be > 0.");
        }

        var enabledTargets = config.GpuTargets.Where(static x => x.Enabled).ToList();
        if (enabledTargets.Count == 0)
        {
            throw new InvalidOperationException("At least one enabled GPU target is required.");
        }

        var mode = config.IdleRules.Mode.Trim().ToLowerInvariant();
        if (mode is not ("single" or "any" or "all"))
        {
            throw new InvalidOperationException("IdleRules.Mode must be one of: single, any, all.");
        }

        if (mode == "single" && enabledTargets.Count != 1)
        {
            throw new InvalidOperationException("IdleRules.Mode=single requires exactly one enabled GPU target.");
        }

        if (config.Actions.Count == 0 || config.Actions.All(static x => !x.Enabled))
        {
            throw new InvalidOperationException("At least one enabled action is required.");
        }

        foreach (var action in config.Actions.Where(static x => x.Enabled))
        {
            if (string.IsNullOrWhiteSpace(action.Id))
            {
                throw new InvalidOperationException("Enabled actions must have a non-empty Id.");
            }

            if (string.Equals(action.Type, "webhook", StringComparison.OrdinalIgnoreCase))
            {
                if (action.Webhook is null || string.IsNullOrWhiteSpace(action.Webhook.Url))
                {
                    throw new InvalidOperationException($"Action '{action.Id}' is missing webhook configuration.");
                }

                _ = new Uri(action.Webhook.Url, UriKind.Absolute);
                continue;
            }

            if (string.Equals(action.Type, "local", StringComparison.OrdinalIgnoreCase))
            {
                if (action.Local is null)
                {
                    throw new InvalidOperationException($"Action '{action.Id}' is missing local configuration.");
                }

                continue;
            }

            throw new InvalidOperationException($"Unsupported action type '{action.Type}' on action '{action.Id}'.");
        }

        if (string.IsNullOrWhiteSpace(config.Storage.SqlitePath))
        {
            throw new InvalidOperationException("Storage.SqlitePath is required.");
        }

        if (config.Storage.RetentionDays is <= 0 or > 30)
        {
            throw new InvalidOperationException("Storage.RetentionDays must be between 1 and 30.");
        }
    }
}
