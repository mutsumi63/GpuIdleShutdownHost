using System.Text.Json;
using GpuIdleShutdownHost.Config;
using GpuIdleShutdownHost.Models;
using GpuIdleShutdownHost.Persistence;
using GpuIdleShutdownHost.Services;
using GpuIdleShutdownHost.Web;

var configPath = Startup.ResolveConfigPath(args);
var appConfig = await AppConfigLoader.LoadAsync(configPath);

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseUrls(appConfig.Server.ListenUrl);
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(options =>
{
    options.SingleLine = true;
    options.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
});

builder.Services.AddSingleton(appConfig);
builder.Services.AddSingleton<MetricsRepository>();
builder.Services.AddSingleton<AuditLogService>();
builder.Services.AddSingleton<MonitoringStateStore>();
builder.Services.AddSingleton<SystemMetricsCollector>();
builder.Services.AddSingleton<NvidiaSmiCollector>();
builder.Services.AddSingleton<ShutdownOrchestrator>();
builder.Services.AddHostedService<MonitoringService>();
builder.Services.AddHttpClient();

var app = builder.Build();
var json = ApiJsonContext.Default;

app.Use(async (context, next) =>
{
    if (AuthHelpers.IsPublicPath(context.Request.Path, appConfig))
    {
        await next();
        return;
    }

    if (AuthHelpers.IsAuthorized(context.Request, appConfig.Auth))
    {
        await next();
        return;
    }

    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
    context.Response.ContentType = "application/json; charset=utf-8";
    await JsonSerializer.SerializeAsync(
        context.Response.Body,
        new ErrorResponse("unauthorized", "Missing or invalid secret."),
        json.ErrorResponse);
});

app.MapGet("/", () => appConfig.Server.EnableUi
    ? Results.Redirect(appConfig.Server.DashboardPath)
    : Results.Json(new CommandResponse("ok", "GpuIdleShutdownHost is running."), json.CommandResponse));
app.MapGet("/healthz", () => Results.Text("ok"));
app.MapGet(
    appConfig.Server.DashboardPath,
    () => appConfig.Server.EnableUi
        ? Results.Content(PageRenderer.RenderDashboardPage(appConfig), "text/html; charset=utf-8")
        : Results.NotFound());
app.MapGet(
    appConfig.Server.LogPagePath,
    () => appConfig.Server.EnableUi
        ? Results.Content(PageRenderer.RenderLogsPage(appConfig), "text/html; charset=utf-8")
        : Results.NotFound());

app.MapGet("/api/status", (MonitoringStateStore stateStore) => Results.Json(stateStore.GetStatusResponse(appConfig), json.StatusResponse));

app.MapGet(
    "/api/metrics",
    async Task<IResult> (int? rangeMinutes, MetricsRepository repository, CancellationToken cancellationToken) =>
    {
        var minutes = Math.Clamp(rangeMinutes ?? appConfig.Monitoring.DefaultMetricsRangeMinutes, 5, 60 * 24 * 30);
        var response = await repository.GetMetricsAsync(TimeSpan.FromMinutes(minutes), cancellationToken);
        return Results.Json(response, json.MetricsResponse);
    });

app.MapGet(
    "/api/logs",
    async Task<IResult> (
        int? skip,
        int? take,
        string? level,
        string? eventType,
        MetricsRepository repository,
        CancellationToken cancellationToken) =>
    {
        var request = new LogQuery(Math.Max(0, skip ?? 0), Math.Clamp(take ?? 100, 1, 500), level, eventType);
        var response = await repository.GetLogsAsync(request, cancellationToken);
        return Results.Json(response, json.LogListResponse);
    });

app.MapPost(
    "/api/control/reset",
    async Task<IResult> (MonitoringStateStore stateStore, AuditLogService audit, CancellationToken cancellationToken) =>
    {
        if (!appConfig.Api.AllowResetWindow)
        {
            return Results.Json(new ErrorResponse("disabled", "Reset API is disabled."), json.ErrorResponse, statusCode: 403);
        }

        stateStore.ResetLowUtilizationWindow();
        await audit.WriteAsync("info", "control.reset", "api", "Low utilization window reset manually.", null, cancellationToken);
        return Results.Json(new CommandResponse("ok", "Low utilization window reset."), json.CommandResponse);
    });

app.MapPost(
    "/api/control/pause",
    async Task<IResult> (MonitoringStateStore stateStore, AuditLogService audit, CancellationToken cancellationToken) =>
    {
        if (!appConfig.Api.AllowPauseResume)
        {
            return Results.Json(new ErrorResponse("disabled", "Pause API is disabled."), json.ErrorResponse, statusCode: 403);
        }

        stateStore.SetPaused(true);
        await audit.WriteAsync("warning", "control.pause", "api", "Monitoring paused manually.", null, cancellationToken);
        return Results.Json(new CommandResponse("ok", "Monitoring paused."), json.CommandResponse);
    });

app.MapPost(
    "/api/control/resume",
    async Task<IResult> (MonitoringStateStore stateStore, AuditLogService audit, CancellationToken cancellationToken) =>
    {
        if (!appConfig.Api.AllowPauseResume)
        {
            return Results.Json(new ErrorResponse("disabled", "Resume API is disabled."), json.ErrorResponse, statusCode: 403);
        }

        stateStore.SetPaused(false);
        await audit.WriteAsync("info", "control.resume", "api", "Monitoring resumed manually.", null, cancellationToken);
        return Results.Json(new CommandResponse("ok", "Monitoring resumed."), json.CommandResponse);
    });

app.MapPost(
    "/api/control/execute-shutdown",
    async Task<IResult> (string? reason, ShutdownOrchestrator orchestrator, CancellationToken cancellationToken) =>
    {
        if (!appConfig.Api.AllowManualExecuteShutdown)
        {
            return Results.Json(new ErrorResponse("disabled", "Manual execute API is disabled."), json.ErrorResponse, statusCode: 403);
        }

        var result = await orchestrator.ExecuteConfiguredActionsAsync($"manual:{reason ?? "api"}", false, cancellationToken);
        return Results.Json(result, json.ExecutionResponse);
    });

app.MapPost(
    "/api/control/test-webhook",
    async Task<IResult> (string actionId, ShutdownOrchestrator orchestrator, CancellationToken cancellationToken) =>
    {
        if (!appConfig.Api.AllowTestWebhook)
        {
            return Results.Json(new ErrorResponse("disabled", "Webhook test API is disabled."), json.ErrorResponse, statusCode: 403);
        }

        var result = await orchestrator.TestWebhookAsync(actionId, cancellationToken);
        return Results.Json(result, json.ExecutionResponse);
    });

app.Run();
