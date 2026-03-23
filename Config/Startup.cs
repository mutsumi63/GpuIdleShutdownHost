namespace GpuIdleShutdownHost.Config;

internal static class Startup
{
    public static string ResolveConfigPath(string[] args)
    {
        const string prefix = "--config=";
        var configuredPath = args.FirstOrDefault(static arg => arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (configuredPath is not null)
        {
            return Path.GetFullPath(configuredPath[prefix.Length..]);
        }

        var envPath = Environment.GetEnvironmentVariable("GPU_IDLE_SHUTDOWN_CONFIG_PATH");
        if (!string.IsNullOrWhiteSpace(envPath))
        {
            return Path.GetFullPath(envPath);
        }

        return Path.Combine(AppContext.BaseDirectory, "appsettings.json");
    }
}
