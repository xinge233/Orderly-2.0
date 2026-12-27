# 归序 Orderly 2.0

归序是一款本地优先的 Windows 个人工作流应用。旧版见 [Orderly](https://github.com/xinge233/Orderly)。

**P5 · 2.0.0-alpha.5**　日程和文件后端可逐次批准后热替换，新增月历、数据库备份和托盘空闲回收。参看[使用与边界](docs/roadmap/p5.md)、[后端制作与迁移](docs/plugins/backends.md)和[实测记录](docs/testing/p5/README.md)。

**P4 · Windows 个人试用版**　支持当前用户安装与 ZIP、手动更新、离线助手和本机诊断。桌面悬浮球、托盘驻留和 MCP 新建日程试点均默认关闭。参看[安装与使用](docs/roadmap/p4.md)、[实测与限制](docs/testing/p4/README.md)。

**P3 · 工作台与两级主题**　切换晴川和星野时，日程和文件管理可以自动更换视图，也可以按模块锁定或记住每套搭配。参看[使用与恢复](docs/roadmap/p3.md)、[开发主题](docs/plugins/themes.md)和[桌面实测](docs/testing/p3/README.md)。

![晴川工作台](docs/testing/p3/day.png)

## 在 Windows x64 运行

选择可信来源的 Setup.exe 安装，或将便携包完整解压后双击 `Orderly.exe`。需要 WebView2 Runtime，便携包包含 .NET 10 桌面运行时，尚未签名。两种启动方式默认共享当前用户的 Orderly2 资料目录。安装器使用 Windows .NET Framework 4.8。

源码构建需要 PowerShell 7.4+、.NET 10 SDK、Node.js 24、pnpm 11 和 WebView2。仓库根目录可双击「构建归序.cmd」与「启动归序.cmd」，也可执行以下命令。启动脚本使用独立的开发数据。

```powershell
pwsh -File scripts/build/Build.ps1 -Portable -Test
pwsh -File scripts/start/Start.ps1
```

程序位于 `output/app`，分发包位于 `output/release`。打开「智能助手」，输入“今天有什么安排”，点击「本机处理」。在「系统设置」启用离线模式或悬浮球。

打开日程，输入未提交的标题，再点顶栏月亮图标体验[星野](docs/testing/p3/night.png)与[时间轴](docs/testing/p3/river.png)。

在「模块管理」切到 v2.0，返回「只读示例」可看到新增的晚间复盘。测试不兼容版本后，原版本应继续响应。选择「运行记录」查看本次操作和耗时。

[本地工作区与安全边界](docs/roadmap/p2.md)　先新建日程并尝试撤销。文件管理需要选择独立目录。智能助手读取进程环境变量 `DEEPSEEK_API_KEY`，首次调用前需要在「权限设置」中允许模型使用对应工具。

要体验 P1，在「模块管理」加载「基础工具」，进入「工具目录」运行 `utility_sum`。也可选择两种模拟模型入口。添加外部服务前请核验程序与目标，stdio 服务将以当前用户权限运行。

[接入服务与配对指南](docs/roadmap/p1.md) · [P1 验收](docs/testing/p1/README.md) · [独立构建与预览](docs/development/README.md) · [P0.5 验收与性能](docs/testing/p0.5/README.md) · [P0 基线](docs/testing/p0/README.md)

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
