using System.Diagnostics;
using GpuIdleShutdownHost.Config;
using GpuIdleShutdownHost.Models;

namespace GpuIdleShutdownHost.Services;

public sealed class ShutdownOrchestrator
{
    private readonly AppConfig _config;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly AuditLogService _audit;
    private readonly MonitoringStateStore _stateStore;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ShutdownOrchestrator(AppConfig config, IHttpClientFactory httpClientFactory, AuditLogService audit, MonitoringStateStore stateStore)
    {
        _config = config;
        _httpClientFactory = httpClientFactory;
        _audit = audit;
        _stateStore = stateStore;
    }

    public async Task<ExecutionResponse> ExecuteConfiguredActionsAsync(string trigger, bool webhookOnly, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        _stateStore.SetExecutionInProgress(true);
        var startedAtUtc = DateTimeOffset.UtcNow;

        try
        {
            var items = new List<ActionExecutionItem>();
            foreach (var action in _config.Actions.Where(static x => x.Enabled))
            {
                if (webhookOnly && !string.Equals(action.Type, "webhook", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                items.Add(await ExecuteActionAsync(action, cancellationToken));
            }

            var hasFailure = items.Any(static x => !string.Equals(x.Status, "ok", StringComparison.OrdinalIgnoreCase));
            var message = hasFailure ? "One or more configured actions failed." : "All configured actions completed successfully.";
            await _audit.WriteAsync(hasFailure ? "error" : "warning", webhookOnly ? "action.test" : "action.execute", "orchestrator", message, new { trigger, webhookOnly, items }, cancellationToken);
            _stateStore.SetLastActionSummary($"{DateTimeOffset.UtcNow:u} {message}");
            return new ExecutionResponse(hasFailure ? "error" : "ok", trigger, startedAtUtc, DateTimeOffset.UtcNow, items, message);
        }
        finally
        {
            _stateStore.SetExecutionInProgress(false);
            _gate.Release();
        }
    }

    public async Task<ExecutionResponse> TestWebhookAsync(string actionId, CancellationToken cancellationToken)
    {
        var action = _config.Actions.FirstOrDefault(x =>
            x.Enabled &&
            string.Equals(x.Id, actionId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.Type, "webhook", StringComparison.OrdinalIgnoreCase));

        if (action is null)
        {
            return new ExecutionResponse("error", "manual:test-webhook", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, [], $"Webhook action '{actionId}' was not found.");
        }

        await _gate.WaitAsync(cancellationToken);
        _stateStore.SetExecutionInProgress(true);
        var started = DateTimeOffset.UtcNow;
        try
        {
            var item = await ExecuteActionAsync(action, cancellationToken);
            return new ExecutionResponse(string.Equals(item.Status, "ok", StringComparison.OrdinalIgnoreCase) ? "ok" : "error", "manual:test-webhook", started, DateTimeOffset.UtcNow, [item], item.Message);
        }
        finally
        {
            _stateStore.SetExecutionInProgress(false);
            _gate.Release();
        }
    }

    private async Task<ActionExecutionItem> ExecuteActionAsync(ShutdownActionConfig action, CancellationToken cancellationToken)
    {
        return string.Equals(action.Type, "webhook", StringComparison.OrdinalIgnoreCase)
            ? await ExecuteWebhookAsync(action, cancellationToken)
            : await ExecuteLocalAsync(action, cancellationToken);
    }

    private async Task<ActionExecutionItem> ExecuteWebhookAsync(ShutdownActionConfig action, CancellationToken cancellationToken)
    {
        var config = action.Webhook!;
        var attempts = Math.Max(1, config.MaxAttempts);
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(new HttpMethod(config.Method), config.Url);
                foreach (var header in config.Headers)
                {
                    request.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }

                if (!string.IsNullOrWhiteSpace(config.Body))
                {
                    request.Content = new StringContent(config.Body, System.Text.Encoding.UTF8, config.ContentType ?? "application/json");
                }

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, config.TimeoutSeconds)));
                var client = _httpClientFactory.CreateClient();
                var response = await client.SendAsync(request, timeoutCts.Token);
                var body = await response.Content.ReadAsStringAsync(timeoutCts.Token);

                if (response.IsSuccessStatusCode)
                {
                    return new ActionExecutionItem(action.Id, action.Name, action.Type, "ok", $"HTTP {(int)response.StatusCode}", attempt);
                }

                if (attempt == attempts)
                {
                    return new ActionExecutionItem(action.Id, action.Name, action.Type, "error", $"HTTP {(int)response.StatusCode}: {body}", attempt);
                }
            }
            catch (Exception ex) when (attempt < attempts)
            {
                await _audit.WriteAsync("warning", "action.retry", action.Id, $"Retrying webhook action '{action.Id}'.", new { attempt, ex.Message }, cancellationToken);
            }
            catch (Exception ex)
            {
                return new ActionExecutionItem(action.Id, action.Name, action.Type, "error", ex.Message, attempt);
            }
        }

        return new ActionExecutionItem(action.Id, action.Name, action.Type, "error", "Webhook execution failed.", attempts);
    }

    private static async Task<ActionExecutionItem> ExecuteLocalAsync(ShutdownActionConfig action, CancellationToken cancellationToken)
    {
        var config = action.Local!;
        var fileName = OperatingSystem.IsWindows() ? config.WindowsCommand : config.LinuxCommand;
        var arguments = OperatingSystem.IsWindows() ? config.WindowsArguments : config.LinuxArguments;

        using var process = new Process();
        process.StartInfo.FileName = fileName;
        process.StartInfo.Arguments = arguments;
        process.StartInfo.CreateNoWindow = true;
        process.StartInfo.UseShellExecute = false;
        process.StartInfo.RedirectStandardOutput = true;
        process.StartInfo.RedirectStandardError = true;
        process.Start();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, config.TimeoutSeconds)));
        var stdOut = await process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stdErr = await process.StandardError.ReadToEndAsync(timeoutCts.Token);
        await process.WaitForExitAsync(timeoutCts.Token);

        var combined = string.Join(" | ", new[] { stdOut.Trim(), stdErr.Trim() }.Where(static x => !string.IsNullOrWhiteSpace(x)));
        return process.ExitCode == 0
            ? new ActionExecutionItem(action.Id, action.Name, action.Type, "ok", string.IsNullOrWhiteSpace(combined) ? "Command executed." : combined, 1)
            : new ActionExecutionItem(action.Id, action.Name, action.Type, "error", $"ExitCode={process.ExitCode} {combined}".Trim(), 1);
    }
}
