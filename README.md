# GpuIdleShutdownHost

独立的 `C# + .NET 9 + NativeAOT` Web 服务，用于在 Windows / Linux 下监控 NVIDIA GPU 显存占用，并在持续低于阈值时执行可配置的关机流程。

## 功能

- JSON 配置
- Windows / Linux 跨平台运行
- 定时采集 CPU、内存、GPU、显存占用
- 低显存占用持续计时与冷却期控制
- 可配置动作链：`webhook`、`local`
- 受保护 API、Dashboard、Logs 页面
- SQLite 持久化日志和图表历史，最多保留 30 天

## 配置加载

默认读取程序目录下的 `appsettings.json`。

也支持：

- `--config=/path/to/appsettings.json`
- 环境变量 `GPU_IDLE_SHUTDOWN_CONFIG_PATH`

页面和 API 使用统一 secret，支持：

- Header: `X-Auth-Secret: <secret>`
- Query: `?token=<secret>`

低占用触发窗口包含两段：

- `preIdleDelayMinutes`：前置等待时间，默认 `0`，这段时间内不累计真正的触发计时
- `sustainMinutes`：前置等待结束后，仍持续低于阈值才执行动作

UI 开关：

- `server.enableUi`：默认 `true`
- 设为 `false` 时，`/dashboard` 和 `/logs` 不展示，根路径 `/` 只返回简单运行状态

`local` 动作配置示例：

Windows 关机：

```json
{
  "id": "local-shutdown",
  "name": "Local shutdown",
  "enabled": true,
  "type": "local",
  "local": {
    "windowsCommand": "shutdown",
    "windowsArguments": "/s /t 0",
    "linuxCommand": "systemctl",
    "linuxArguments": "poweroff",
    "timeoutSeconds": 20
  }
}
```

Linux 关机：

```json
{
  "id": "local-shutdown-linux",
  "name": "Linux local shutdown",
  "enabled": true,
  "type": "local",
  "local": {
    "windowsCommand": "shutdown",
    "windowsArguments": "/s /t 0",
    "linuxCommand": "systemctl",
    "linuxArguments": "poweroff",
    "timeoutSeconds": 20
  }
}
```

如果目标 Linux 机器没有 `systemctl`，也可以改成：

```json
{
  "linuxCommand": "shutdown",
  "linuxArguments": "-h now"
}
```

## 本地运行

```powershell
dotnet run -- --config=.\appsettings.json
```

## 发布

```powershell
dotnet publish .\GpuIdleShutdownHost.csproj -c Release -r win-x64
dotnet publish .\GpuIdleShutdownHost.csproj -c Release -r linux-x64
```

真正启用本机关机前，先把 `local` 动作配置成无害命令验证。
