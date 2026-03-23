using System.Diagnostics;
using System.Globalization;
using GpuIdleShutdownHost.Config;
using GpuIdleShutdownHost.Models;

namespace GpuIdleShutdownHost.Services;

public sealed class NvidiaSmiCollector
{
    private const string Query = "index,uuid,name,utilization.gpu,utilization.memory,memory.used,memory.total";

    public async Task<List<GpuSample>> CollectAsync(AppConfig config, CancellationToken cancellationToken)
    {
        using var process = new Process();
        process.StartInfo.FileName = "nvidia-smi";
        process.StartInfo.Arguments = $"--query-gpu={Query} --format=csv,noheader,nounits";
        process.StartInfo.CreateNoWindow = true;
        process.StartInfo.UseShellExecute = false;
        process.StartInfo.RedirectStandardOutput = true;
        process.StartInfo.RedirectStandardError = true;
        process.Start();
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = await process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"nvidia-smi exited with code {process.ExitCode}: {error}".Trim());
        }

        var rawGpus = output
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(ParseLine)
            .Where(static x => x is not null)
            .Cast<RawGpuSample>()
            .ToList();

        var result = new List<GpuSample>();
        foreach (var target in config.GpuTargets.Where(static x => x.Enabled))
        {
            var match = rawGpus.FirstOrDefault(raw =>
                (target.Index is not null && raw.Index == target.Index) ||
                (!string.IsNullOrWhiteSpace(target.Uuid) && string.Equals(raw.Uuid, target.Uuid, StringComparison.OrdinalIgnoreCase)));

            if (match is null)
            {
                continue;
            }

            var label = string.IsNullOrWhiteSpace(target.Name) ? match.Name : target.Name!;
            result.Add(new GpuSample(
                match.Uuid ?? $"index:{match.Index}",
                label,
                match.Index,
                match.Uuid,
                match.GpuUtilizationPercent,
                match.MemoryUtilizationPercent,
                match.MemoryUsedMb,
                match.MemoryTotalMb,
                match.MemoryUtilizationPercent <= config.IdleRules.MemoryUtilizationThresholdPercent));
        }

        return result;
    }

    private static RawGpuSample? ParseLine(string line)
    {
        var parts = line.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length < 7)
        {
            return null;
        }

        return new RawGpuSample(
            int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ? index : null,
            Normalize(parts[1]),
            Normalize(parts[2]) ?? "NVIDIA GPU",
            ParseDouble(parts[3]),
            ParseDouble(parts[4]),
            ParseDouble(parts[5]),
            ParseDouble(parts[6]));
    }

    private static double ParseDouble(string input)
    {
        return double.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    private static string? Normalize(string value)
    {
        var trimmed = value.Trim();
        return string.IsNullOrWhiteSpace(trimmed) || trimmed == "[N/A]" ? null : trimmed;
    }

    private sealed record RawGpuSample(
        int? Index,
        string? Uuid,
        string Name,
        double GpuUtilizationPercent,
        double MemoryUtilizationPercent,
        double MemoryUsedMb,
        double MemoryTotalMb);
}
