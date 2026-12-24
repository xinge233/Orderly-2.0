# 归序 Orderly 2.0

归序是一款本地优先的 Windows 个人工作流应用。旧版见 [Orderly](https://github.com/xinge233/Orderly)。

**P0.5** 已分离桌面壳、框架前后端和日程样例。空工作台可独立运行。完整构建附带两个版本的只读日程 MCP 服务，可运行时切换、卸载和重载。当前只加载随程序构建的可信样例，使用虚构数据。外部服务接入、模型调用转换、用户安装第三方包和主题联动在[后续计划](docs/roadmap/README.md)中。

![归序 2.0 WebView2 实测截图](docs/testing/p0.5/workbench.png)

## 在 Windows x64 运行

拿到便携包后完整解压，双击 `Orderly.exe`。需要 WebView2 Runtime，便携包包含 .NET 10 桌面运行时，尚未签名。首次运行会在当前用户的本地应用数据目录 Orderly2 创建 WebView2 配置。

源码构建需要 PowerShell 7.4+、.NET 10 SDK、Node.js 24、pnpm 11 和 WebView2。仓库根目录可双击「构建归序.cmd」与「启动归序.cmd」，也可执行以下命令。启动脚本使用独立的开发数据。

```powershell
pwsh -File scripts/build/Build.ps1 -Portable -Test
pwsh -File scripts/start/Start.ps1
```

程序位于 `output/app`，分发包位于 `output/release`。在「模块管理」切到 v2.0，返回「我的日程」可看到新增的晚间复盘。测试不兼容版本后，原版本应继续响应。选择「运行记录」查看本次操作和耗时。

[独立构建与预览](docs/development/README.md) · [P0.5 验收与性能](docs/testing/p0.5/README.md) · [P0 基线](docs/testing/p0/README.md)

## 项目手册

[文档索引](docs/README.md) · [需求](docs/product/README.md) · [进度与验收](docs/roadmap/README.md) · [决策](docs/decisions/README.md)

## 架构设计

- [总体方案、技术栈比较与实施顺序](docs/architecture/README.md)
- [旧版架构审计与源码依据](docs/architecture/01-audit.md)
- [AI 调用格式转换与双向 MCP](docs/architecture/02-mcp.md)
- [插件权限、热加载与失败恢复](docs/architecture/03-runtime.md)
- [前后端并行开发、可切换布局与桌面悬浮球](docs/architecture/04-ui.md)

## 设计目标

| 方向 | 希望达到的效果 |
| --- | --- |
| 模块通信 | 将 AI 动作与查询统一为模型上下文协议（MCP）工具。优先接入外部服务，并按授权向其他客户端开放选定工具。 |
| 热加载 | 新增模块无需重启宿主。进一步支持在线替换和卸载，更新失败时保留可用的旧版本。 |
| 前后端分离 | 宿主和各模块都明确划分界面与后端的职责。双方通过版本化接口和示例数据并行开发、独立测试。 |
| 外观与布局 | 支持切换主题包，布局、插槽和动效随主题包交付。模块视图独立适配，支持自动联动与组合记忆。 |
