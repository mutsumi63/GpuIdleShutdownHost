using System.Net;
using GpuIdleShutdownHost.Config;

namespace GpuIdleShutdownHost.Web;

internal static class PageRenderer
{
    public static string RenderDashboardPage(AppConfig config)
    {
        return $$"""
<!DOCTYPE html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>GPU Idle Shutdown Dashboard</title>
  <style>
    :root { --bg:#0f1317; --panel:#171d24; --line:#263241; --text:#e8eef5; --muted:#8e9bad; --accent:#ff7a18; --accent2:#1ac8a6; }
    * { box-sizing:border-box; }
    body { margin:0; color:var(--text); font-family:"Segoe UI",sans-serif; background:radial-gradient(circle at top,#1d2733 0,#0f1317 45%); }
    main { max-width:1320px; margin:0 auto; padding:24px; }
    h1 { margin:0 0 8px; font-size:30px; }
    .muted { color:var(--muted); }
    .topbar { display:flex; justify-content:space-between; gap:16px; flex-wrap:wrap; align-items:end; margin-bottom:24px; }
    .actions { display:flex; gap:10px; flex-wrap:wrap; }
    button { border:1px solid var(--line); background:#11161c; color:var(--text); border-radius:10px; padding:10px 14px; cursor:pointer; }
    button.primary { background:linear-gradient(135deg,#ff7a18,#ffb347); color:#111; border:none; font-weight:700; }
    .grid { display:grid; grid-template-columns:repeat(auto-fit,minmax(280px,1fr)); gap:16px; }
    .panel { background:rgba(23,29,36,.88); border:1px solid var(--line); border-radius:18px; padding:16px; box-shadow:0 12px 34px rgba(0,0,0,.22); }
    .kpi { font-size:36px; font-weight:700; margin:6px 0; }
    .label { color:var(--muted); font-size:13px; text-transform:uppercase; letter-spacing:.08em; }
    .chart-wrap { margin-top:18px; }
    canvas { width:100%; height:220px; background:#0b1015; border-radius:14px; border:1px solid #1d2630; }
    .gpu-list { display:grid; grid-template-columns:repeat(auto-fit,minmax(250px,1fr)); gap:14px; margin-top:16px; }
    .gpu-card { padding:14px; border-radius:14px; background:#0f141a; border:1px solid #202b36; }
    .pill { display:inline-flex; align-items:center; gap:8px; border-radius:999px; padding:6px 10px; background:#11161c; border:1px solid var(--line); font-size:12px; }
    a { color:#ffb347; text-decoration:none; }
    pre { white-space:pre-wrap; font-size:12px; color:var(--muted); }
  </style>
</head>
<body>
<main>
  <div class="topbar">
    <div>
      <h1>GPU Idle Shutdown Dashboard</h1>
      <div class="muted">日志页：<a href="{{WebUtility.HtmlEncode(config.Server.LogPagePath)}}?{{WebUtility.HtmlEncode(config.Auth.QueryParameterName)}}=" id="logsLink">{{WebUtility.HtmlEncode(config.Server.LogPagePath)}}</a></div>
    </div>
    <div class="actions">
      <button onclick="postAction('/api/control/reset')">重置计时</button>
      <button onclick="postAction('/api/control/pause')">暂停</button>
      <button onclick="postAction('/api/control/resume')">恢复</button>
      <button class="primary" onclick="postAction('/api/control/execute-shutdown?reason=dashboard')">立即执行关机流程</button>
    </div>
  </div>

  <div class="grid">
    <section class="panel"><div class="label">监控状态</div><div class="kpi" id="stateText">-</div><div class="muted" id="stateMeta"></div></section>
    <section class="panel"><div class="label">CPU</div><div class="kpi" id="cpuText">-</div><div class="muted">系统 CPU 总占用</div></section>
    <section class="panel"><div class="label">内存</div><div class="kpi" id="memoryText">-</div><div class="muted">系统物理内存占用</div></section>
    <section class="panel"><div class="label">最近动作</div><div class="kpi" id="actionText" style="font-size:22px;">-</div><div class="muted" id="sampleText"></div></section>
  </div>

  <section class="panel chart-wrap">
    <div class="label">System Metrics</div>
    <canvas id="systemChart" width="1200" height="220"></canvas>
  </section>

  <section class="panel chart-wrap">
    <div class="label">GPU Memory Metrics</div>
    <canvas id="gpuChart" width="1200" height="220"></canvas>
  </section>

  <section class="panel">
    <div class="label">GPU 状态</div>
    <div class="gpu-list" id="gpuList"></div>
  </section>

  <section class="panel">
    <div class="label">调试输出</div>
    <pre id="debugText">loading...</pre>
  </section>
</main>
<script>
const tokenKey = "{{EscapeJs(config.Auth.QueryParameterName)}}";
const token = new URLSearchParams(location.search).get(tokenKey) || '';
document.getElementById('logsLink').href = `{{config.Server.LogPagePath}}?${tokenKey}=${encodeURIComponent(token)}`;

async function api(path, options = {}) {
  const url = new URL(path, location.origin);
  if (token) url.searchParams.set(tokenKey, token);
  const response = await fetch(url, { ...options, headers: { ...(options.headers || {}), 'X-Requested-With': 'dashboard' } });
  if (!response.ok) throw new Error(await response.text());
  return response.headers.get('content-type')?.includes('application/json') ? response.json() : response.text();
}

function fmtPercent(value) { return value == null ? '-' : `${value.toFixed(1)}%`; }
function fmtDate(value) { return value ? new Date(value).toLocaleString() : '-'; }

function drawLineChart(canvas, seriesList, maxValue) {
  const ctx = canvas.getContext('2d');
  ctx.clearRect(0, 0, canvas.width, canvas.height);
  ctx.fillStyle = '#0b1015';
  ctx.fillRect(0, 0, canvas.width, canvas.height);
  ctx.strokeStyle = '#1f2833';
  for (let i = 0; i <= 4; i++) {
    const y = 20 + ((canvas.height - 40) / 4) * i;
    ctx.beginPath();
    ctx.moveTo(40, y);
    ctx.lineTo(canvas.width - 12, y);
    ctx.stroke();
  }

  const colors = ['#ff7a18','#1ac8a6','#ffd166','#6aa9ff','#ff5f56','#b892ff'];
  seriesList.forEach((series, index) => {
    if (!series.points.length) return;
    ctx.strokeStyle = colors[index % colors.length];
    ctx.lineWidth = 2;
    ctx.beginPath();
    series.points.forEach((point, pointIndex) => {
      const x = 40 + ((canvas.width - 60) * pointIndex / Math.max(1, series.points.length - 1));
      const y = (canvas.height - 20) - ((canvas.height - 40) * (point.value / maxValue));
      if (pointIndex === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
    });
    ctx.stroke();
    ctx.fillStyle = colors[index % colors.length];
    ctx.fillText(series.label, 46 + index * 140, 16);
  });
}

async function refresh() {
  const [status, metrics] = await Promise.all([api('/api/status'), api('/api/metrics?rangeMinutes=180')]);
  document.getElementById('stateText').textContent = status.monitorState;
  document.getElementById('stateMeta').textContent = `pre-delay: ${Math.round(status.preIdleDelaySeconds)}s | counted: ${Math.round(status.effectiveCountingElapsedSeconds)}s / ${Math.round(status.thresholdSeconds)}s | cooldown left: ${Math.round(status.cooldownRemainingSeconds)}s`;
  document.getElementById('cpuText').textContent = fmtPercent(status.lastSystemSample?.cpuUsagePercent);
  document.getElementById('memoryText').textContent = fmtPercent(status.lastSystemSample?.memoryUsagePercent);
  document.getElementById('actionText').textContent = status.lastActionSummary || '-';
  document.getElementById('sampleText').textContent = `最近采样: ${fmtDate(status.lastSampleAtUtc)}`;
  document.getElementById('debugText').textContent = JSON.stringify(status, null, 2);

  const gpuList = document.getElementById('gpuList');
  gpuList.innerHTML = '';
  (status.gpus || []).forEach(gpu => {
    const div = document.createElement('div');
    div.className = 'gpu-card';
    div.innerHTML = `
      <div style="display:flex;justify-content:space-between;gap:8px;align-items:center;">
        <strong>${gpu.label}</strong>
        <span class="pill">${gpu.isBelowThreshold ? 'Below threshold' : 'Active'}</span>
      </div>
      <div class="muted">index=${gpu.index ?? '-'} uuid=${gpu.uuid ?? '-'}</div>
      <div style="margin-top:10px;">GPU: ${fmtPercent(gpu.gpuUtilizationPercent)}</div>
      <div>VRAM: ${fmtPercent(gpu.memoryUtilizationPercent)} (${gpu.memoryUsedMb.toFixed(0)} / ${gpu.memoryTotalMb.toFixed(0)} MB)</div>`;
    gpuList.appendChild(div);
  });

  drawLineChart(document.getElementById('systemChart'), [
    { label: 'CPU', points: metrics.system.map(x => ({ value: x.cpuUsagePercent ?? 0 })) },
    { label: 'Memory', points: metrics.system.map(x => ({ value: x.memoryUsagePercent ?? 0 })) }
  ], 100);

  drawLineChart(document.getElementById('gpuChart'),
    (metrics.gpus || []).map(g => ({ label: `${g.label} VRAM`, points: (g.points || []).map(p => ({ value: p.memoryUtilizationPercent })) })),
    100);
}

async function postAction(path) {
  try {
    const result = await api(path, { method: 'POST' });
    alert(JSON.stringify(result, null, 2));
    await refresh();
  } catch (error) {
    alert(error.message);
  }
}

refresh().catch(error => { document.getElementById('debugText').textContent = error.message; });
setInterval(() => refresh().catch(error => { document.getElementById('debugText').textContent = error.message; }), 5000);
</script>
</body>
</html>
""";
    }

    public static string RenderLogsPage(AppConfig config)
    {
        return $$"""
<!DOCTYPE html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>GPU Idle Shutdown Logs</title>
  <style>
    body { margin:0; font-family:"Segoe UI",sans-serif; background:#0f1317; color:#e8eef5; }
    main { max-width:1180px; margin:0 auto; padding:24px; }
    h1 { margin:0 0 16px; }
    .toolbar { display:flex; gap:12px; flex-wrap:wrap; margin-bottom:18px; }
    input, select, button { background:#171d24; color:#e8eef5; border:1px solid #263241; border-radius:10px; padding:10px 12px; }
    table { width:100%; border-collapse:collapse; background:#171d24; border:1px solid #263241; }
    th, td { padding:12px; border-bottom:1px solid #263241; text-align:left; vertical-align:top; font-size:14px; }
    th { color:#8e9bad; font-weight:600; }
    code { white-space:pre-wrap; }
    a { color:#ffb347; text-decoration:none; }
  </style>
</head>
<body>
<main>
  <h1>GPU Idle Shutdown Logs</h1>
  <div class="toolbar">
    <a href="{{WebUtility.HtmlEncode(config.Server.DashboardPath)}}?{{WebUtility.HtmlEncode(config.Auth.QueryParameterName)}}=" id="dashboardLink">返回 dashboard</a>
    <select id="level"><option value="">全部级别</option><option value="info">info</option><option value="warning">warning</option><option value="error">error</option></select>
    <input id="eventType" placeholder="event type">
    <button onclick="refresh()">刷新</button>
  </div>
  <table>
    <thead><tr><th>ID</th><th>时间</th><th>级别</th><th>事件</th><th>来源</th><th>消息</th><th>详情</th></tr></thead>
    <tbody id="rows"></tbody>
  </table>
</main>
<script>
const tokenKey = "{{EscapeJs(config.Auth.QueryParameterName)}}";
const token = new URLSearchParams(location.search).get(tokenKey) || '';
document.getElementById('dashboardLink').href = `{{config.Server.DashboardPath}}?${tokenKey}=${encodeURIComponent(token)}`;

async function refresh() {
  const url = new URL('/api/logs', location.origin);
  if (token) url.searchParams.set(tokenKey, token);
  url.searchParams.set('take', '200');
  const level = document.getElementById('level').value;
  const eventType = document.getElementById('eventType').value.trim();
  if (level) url.searchParams.set('level', level);
  if (eventType) url.searchParams.set('eventType', eventType);
  const response = await fetch(url);
  const data = await response.json();
  const rows = document.getElementById('rows');
  rows.innerHTML = '';
  (data.items || []).forEach(item => {
    const tr = document.createElement('tr');
    tr.innerHTML = `<td>${item.id}</td><td>${new Date(item.createdAtUtc).toLocaleString()}</td><td>${item.level}</td><td>${item.eventType}</td><td>${item.source}</td><td>${item.message}</td><td><code>${item.detailsJson || ''}</code></td>`;
    rows.appendChild(tr);
  });
}

refresh();
</script>
</body>
</html>
""";
}

    private static string EscapeJs(string value)
    {
        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
    }
}
