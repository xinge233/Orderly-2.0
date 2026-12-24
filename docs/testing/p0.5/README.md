# P0.5 工程验收

2026-12-24，在 [P0 基线](../p0/README.md) 的同一台 Windows 11 x64 电脑复测。.NET SDK 10.0.405，Windows Desktop 10.0.16，WebView2 159.0.4402.78，Node.js 24.21.0，pnpm 11.25.0。

## 复测

在源码根目录使用 PowerShell 7.4+。分别运行各项以避免并行编译影响测量。

```powershell
pwsh -File tests/architecture/Check.ps1
pwsh -File tests/architecture/FrameworkOnly.ps1
pwsh -File tests/architecture/ModuleOnly.ps1
pwsh -File scripts/build/Build.ps1 -Portable -Test -Rounds 100
pwsh -File scripts/test/Portable.ps1
pwsh -File scripts/test/Measure-Startup.ps1 -Count 30
pwsh -File scripts/test/Measure-Idle.ps1 -Seconds 60
```

本机先用 4 轮验证打包，再针对同一 output/app 单独运行 100 轮探针。复现长测也可以配置好 .NET 后直接在根目录运行 `dotnet run -c Release --project tests/mcp -- output/app 100`。测试数据在 .dev/tests，构建和开发入口见[开发手册](../../development/README.md)。

## 验收证据

| 场景 | 实测 |
| --- | --- |
| [空框架](../../../tests/architecture/FrameworkOnly.ps1) | 未复制 modules 源码。单独还原依赖并构建。安装目录无清单、模块或扩展视图，[4 步测试](../../../tests/desktop/empty.json)通过，首屏 Current 为 null。[截图](empty.png) |
| 样例桌面 | [11 步测试](../../../tests/desktop/calendar.json)通过。翻日、切换 v2 后保留日期、拒绝坏包且仍有五项、卸载清空内容、重载 v1 后四项、展开详情。[截图](workbench.png) |
| [协议与热切换](../../../tests/mcp/Program.cs) | 两个协议版本均完成发现、调用和无效日期拒绝。非法参数、非法时间、返回值不匹配、过期代次均被拒绝。缺失程序、不兼容候选保留旧服务。慢请求排空时新版本可用，取消生效。[输出](interop.txt) |
| 回收 | 100 次切换、100 次加载卸载均逐次确认旧 PID 退出。探针每十轮抽样，句柄有波动和回落。短测不能证明长时间无泄漏 |
| [解压启动](../../../scripts/test/Portable.ps1) | 解压独立副本，移除进程环境中的 SDK 路径和 DOTNET_ROOT，验证内容并重复 11 步。首次就绪 3,872 ms，单次结果。实测 ZIP 为 98,884,739 字节，SHA256 为 `910CBD804C77104A63C553B645B7C2AC389DACA21BB49F4804A32360B6766856` |

## 性能对照

| 口径 | P0 | P0.5 |
| --- | ---: | ---: |
| 复用配置 30 次，中位数 / P95 | 1,049.5 / 1,101 ms | [1,089 / 1,131 ms](warm.json) |
| 新配置 30 次，中位数 / P95 | 1,133.5 / 1,191 ms | [1,122 / 1,317 ms](fresh.json) |
| 服务切换 100 次，中位数 / P95 | 304.3 / 377.1 ms | [306.4 / 354.7 ms](interop.txt) |
| 空闲 63 秒后、再过 60 秒的私有工作集 | 117.77 → 116.68 MiB | [120.92 → 120.84 MiB](idle.json) |
| 该 60 秒内进程树占全机 CPU | 0.018% | 0.0194% |

主表启动数据取压力测试结束后单独复测的一轮。首轮与构建及其他测量重叠，复用配置 P95 [1,462 ms](warm-busy.json)，新配置 P95 [1,384 ms](fresh-busy.json)。两轮都从桌面进程创建计至完成一次真实 MCP 查询和页面更新。新建 WebView2 配置仍可能命中操作系统缓存，不能代表机器冷启动。服务切换时间包含候选探测、旧进程回收和新查询。

空闲测量使用独立数据目录，统计宿主、服务、控制台辅助和 WebView2 子进程，同一 PID 集合两次采样。区间 CPU 由累计 CPU 时间差除以墙钟时间和逻辑处理器数。其他任务在同机运行。本次只复现 P0 最终样本的 60 秒间隔，未验证五分钟长期预算。空闲末次增加 4.16 MiB，新配置启动 P95 增加 126 ms。数据来自单机小样本，不能将这些差异归因于某个组件。

## 范围和发现

- 首次桌面验收发现 Vite 库构建保留 Node 环境变量引用。修正为构建期替换，加入[日程独立构建检查](../../../tests/architecture/ModuleOnly.ps1)。空工作台测试曾把首页提示误用在管理页，现按页面分别验证。
- 两个版本使用同一套日程前端，实际替换的是后台进程。仅对可信构建目录成立。没有验证任意插件、签名、安全沙箱、版本迁移、崩溃恢复或真实数据写入。
- 便携包在本机测试，仍依赖已安装的 WebView2。未覆盖全新 Windows 安装、其他电脑、扩展商店、双向外部 MCP、模型和主题组合切换。
