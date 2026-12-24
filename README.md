# 归序 Orderly 2.0

归序是一款本地优先的个人文件与事务工作流应用。2.0 希望让用户在应用运行时安装、更新和切换模块，同时保留对文件操作的审查、确认和回滚能力。

**项目状态**　P0 Windows 技术原型已可运行。桌面工作台通过 MCP stdio 查询独立的示例日程服务，支持运行时切换版本、拒绝不兼容包、卸载和重载。旧版见 [Orderly](https://github.com/xinge233/Orderly)。

![归序 2.0 日程工作台的 WebView2 实测截图](docs/p0/workbench.png)

## 运行 P0

如已有 Windows x64 便携包，将整个目录解压到可写位置，双击 `Orderly.exe`。需要 WebView2 Runtime。程序仅展示虚构的只读日程，不连接真实账户或云端模型。

从源码构建需 Windows x64、PowerShell 7.4+、.NET 10 SDK、Node.js 24 和 pnpm 11。在仓库根目录执行以下命令。

```powershell
pwsh -File scripts/Build.ps1 -Portable -Test
.\artifacts\Orderly-P0\Orderly.exe
```

选择「模块管理 → 切换至 v2.0」，返回「我的日程」可看到新增的晚间复盘。测试不兼容版本后，原进程应继续提供服务。在「运行记录」查看本次启动的操作与耗时。

纯前端开发可在 `apps/workbench` 下执行 `pnpm install --frozen-lockfile` 和 `pnpm dev`。浏览器使用模拟数据，原生工作台使用真实 MCP 子进程。[查看实测证据、复测方法与范围限制](docs/p0/README.md)。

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

## P0 验证场景

旧版的 [ModuleRefreshService](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/host/src/main/java/com/orderly/host/modulecontrol/ModuleRefreshService.java) 已能追加构建好的新模块。已加载模块的源码或 JAR 发生变化时，宿主会返回 `RESTART_REQUIRED`。

原型通过只读工具 `calendar_agenda` 验证从发现到替换的流程。

1. 启动归序后接入一个 MCP 服务。界面能列出工具，调用后能显示结果。
2. 保持宿主进程运行，替换模块版本。正在执行的调用正常完成，后续调用返回新版结果。
3. 尝试加载一个无法启动的版本。界面显示失败原因，上一可用版本仍能响应。

## 待评估

- **运行时**　首选 C# / .NET 10 与 WebView2 作为 Windows 宿主，TypeScript 开发界面。验证资源占用、MCP 互通和插件替换后再定案。
- **本地推理**　用同一组常见指令对比本地规则、小模型和云端模型的准确率、延迟与资源占用。文件操作的授权和确认由宿主统一执行。
