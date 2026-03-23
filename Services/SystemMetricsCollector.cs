using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace GpuIdleShutdownHost.Services;

public sealed partial class SystemMetricsCollector
{
    private readonly object _cpuLock = new();
    private CpuTimes? _lastCpuTimes;

    public async Task<double?> GetCpuUsagePercentAsync(CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsLinux())
        {
            return await GetLinuxCpuUsageAsync(cancellationToken);
        }

        if (OperatingSystem.IsWindows())
        {
            return await GetWindowsCpuUsageAsync(cancellationToken);
        }

        return null;
    }

    public double? GetMemoryUsagePercent()
    {
        if (OperatingSystem.IsLinux())
        {
            return GetLinuxMemoryUsage();
        }

        if (OperatingSystem.IsWindows())
        {
            return GetWindowsMemoryUsage();
        }

        return null;
    }

    private async Task<double?> GetLinuxCpuUsageAsync(CancellationToken cancellationToken)
    {
        var lines = await File.ReadAllLinesAsync("/proc/stat", cancellationToken);
        var cpuLine = lines.FirstOrDefault(static line => line.StartsWith("cpu ", StringComparison.Ordinal));
        if (cpuLine is null)
        {
            return null;
        }

        var parts = cpuLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var values = parts.Skip(1).Select(static part => long.Parse(part, CultureInfo.InvariantCulture)).ToArray();
        if (values.Length < 4)
        {
            return null;
        }

        var idle = values[3] + (values.Length > 4 ? values[4] : 0);
        var total = values.Sum();

        lock (_cpuLock)
        {
            var current = new CpuTimes(total, idle);
            if (_lastCpuTimes is null)
            {
                _lastCpuTimes = current;
                return null;
            }

            var totalDiff = current.Total - _lastCpuTimes.Total;
            var idleDiff = current.Idle - _lastCpuTimes.Idle;
            _lastCpuTimes = current;
            if (totalDiff <= 0)
            {
                return null;
            }

            return Math.Clamp((1 - (idleDiff / (double)totalDiff)) * 100, 0, 100);
        }
    }

    private static async Task<double?> GetWindowsCpuUsageAsync(CancellationToken cancellationToken)
    {
        using var process = new Process();
        process.StartInfo.FileName = "typeperf";
        process.StartInfo.Arguments = "\"\\Processor(_Total)\\% Processor Time\" -sc 1";
        process.StartInfo.CreateNoWindow = true;
        process.StartInfo.UseShellExecute = false;
        process.StartInfo.RedirectStandardOutput = true;
        process.StartInfo.RedirectStandardError = true;
        process.Start();
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
        {
            return null;
        }

        var lines = output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        var dataLine = lines.LastOrDefault(static line => line.Contains("\",\"", StringComparison.Ordinal));
        if (dataLine is null)
        {
            return null;
        }

        var lastComma = dataLine.LastIndexOf(',');
        if (lastComma < 0)
        {
            return null;
        }

        var value = dataLine[(lastComma + 1)..].Trim().Trim('"');
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, 0, 100)
            : null;
    }

    private static double? GetLinuxMemoryUsage()
    {
        if (!File.Exists("/proc/meminfo"))
        {
            return null;
        }

        long? totalKb = null;
        long? availableKb = null;
        foreach (var line in File.ReadLines("/proc/meminfo"))
        {
            if (line.StartsWith("MemTotal:", StringComparison.Ordinal))
            {
                totalKb = ParseMeminfoValue(line);
            }
            else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal))
            {
                availableKb = ParseMeminfoValue(line);
            }
        }

        if (totalKb is null or <= 0 || availableKb is null)
        {
            return null;
        }

        return Math.Clamp((1 - (availableKb.Value / (double)totalKb.Value)) * 100, 0, 100);
    }

    private static long ParseMeminfoValue(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return long.Parse(parts[1], CultureInfo.InvariantCulture);
    }

    private static double? GetWindowsMemoryUsage()
    {
        var memoryStatus = new MemoryStatusEx();
        if (!GlobalMemoryStatusEx(ref memoryStatus))
        {
            return null;
        }

        var total = memoryStatus.ullTotalPhys;
        var available = memoryStatus.ullAvailPhys;
        return total <= 0 ? null : Math.Clamp((1 - (available / (double)total)) * 100, 0, 100);
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    private sealed record CpuTimes(long Total, long Idle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public MemoryStatusEx()
        {
            dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>();
        }

        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }
}
