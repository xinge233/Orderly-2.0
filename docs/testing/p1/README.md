# P1 验收记录

2026-12-26 · Windows 11 x64 · .NET SDK 10.0.405 · WebView2 159.0.4402.78 · MCP C# SDK 2.5.0 · pnpm 11.25.0

[体验步骤](../../roadmap/p1.md) · [代码提交](https://github.com/xinge233/Orderly-2.0/commit/6883ed2) · [测试输出摘录](verification.txt) · [上阶段对照](../p0.5/README.md)

![在归序工作台通过第二个模块执行求和](tools.png)

## 覆盖范围

| 验证对象 | 操作和结果 |
| --- | --- |
| 架构 | [隔离框架](../../../tests/architecture/FrameworkOnly.ps1)没有 modules 源码，构建后通过 4 步空工作台测试。[日程](../../../tests/architecture/ModuleOnly.ps1)从两个独立副本分别编译服务和视图 |
| 工具发现 | 同时加载日程与[基础工具](../../../modules/utility/backend/Program.cs)。3 个内置工具可用。额外接入同名 stdio 工具时，5 个别名互不覆盖。停用、移除与模块卸载后目录缩减 |
| 统一执行 | 以虚构日期 2026-12-24 比较界面入口、规则入口、函数和结构化文本适配及桥接客户端的日程结果。核对来源和审计字段。32 位整数边界求和、类型错误、冒充授权字段和取消均已测 |
| 模型适配 | [测试](../../../tests/adapters/ProviderCases.cs)覆盖声明、单个工具调用、结果回填、字段重复、未知工具、缺失 ID、聊天文本等。旧模型目录在换版后不能调用旧代次 |
| 外部服务 | [集成探针](../../../tests/integration/Program.cs)使用独立 stdio 子进程和动态端口的回环 ASP.NET Core MCP 服务。连接后默认拒绝，逐项授权后可读。覆盖重新连接、拒绝公网明文与 HTTP 凭据、调用中撤权和工具描述变化后冻结 |
| 只读导出 | 通过真实桥接进程和 Windows 命名管道发送原始 JSON-RPC。未配对、用户拒绝、工具过滤、越权调用、代次变化、撤销断开和凭据重放均有断言。授权回调使用测试预设，未自动点击用户的原生确认框 |
| 桌面 | 实际 WebView2 执行[22 步](../../../tests/desktop/calendar.json)，含主视图翻日、切换保留日期、候选失败、卸载重载、加载第二模块、目录求和、服务表单和记录页。在解压副本重复同一套测试 |
| 协议与回收 | [长测](interop.txt)验证 2025-11-25 和 2026-07-28 两版日程协议、异常启动、并发排空、100 次热替换及 100 次加载卸载，逐次确认旧 PID 退出。长测后继续加强了外部服务授权取消和 UI 绑定，最终构建重跑 4 轮及全部集成测试 |

## 性能记录

| 场景 | P0.5 | P1 |
| --- | ---: | ---: |
| 复用配置 30 次，中位数 / P95 | 1,089 / 1,131 ms | [1,366.5 / 1,644 ms](warm.json) |
| 新配置 30 次，中位数 / P95 | 1,122 / 1,317 ms | [1,379.5 / 1,482 ms](fresh.json) |
| 100 次热切换，中位数 / P95 | 306.4 / 354.7 ms | [405.5 / 448.3 ms](interop.txt) |
| 启动约 63 秒后、再过 60 秒的私有工作集 | 120.92 → 120.84 MiB | [118.00 → 116.55 MiB](idle.json) |
| 该 60 秒区间 CPU 占全机比例 | 0.0194% | 0.0242% |

启动计时从创建进程到真实日程查询成功并更新页面。两组都可能命中系统缓存，不能替代真正的冷启动测试。空闲与启动测试使用独立 WebView2 数据目录，测量时段有重叠。空闲包含工作台、日程和 WebView2 进程树，按需加载的基础工具、外部服务、桥接和模型没有运行。未做持续五分钟的全功能负载测试。热替换包括候选进程启动、发现、预检、排空、回收和新查询。

本次启动和热切换耗时高于 P0.5。两阶段在不同日期测试，未做同负载交替对照，不能把差值归因于单一功能。

## 复测命令

使用[开发环境](../../development/README.md)，关闭该输出目录正在运行的归序。长测通过 -Rounds 100 选择。

```powershell
pwsh -File tests/architecture/Check.ps1
pwsh -File tests/architecture/FrameworkOnly.ps1
pwsh -File tests/architecture/ModuleOnly.ps1
pwsh -File scripts/build/Build.ps1 -Portable -Test -Rounds 100
pwsh -File scripts/test/Portable.ps1
pwsh -File scripts/test/Measure-Startup.ps1 -Count 30
pwsh -File scripts/test/Measure-Idle.ps1 -Seconds 60
```

只复测 P1 集成时，在仓库根加载 `. ./scripts/build/Environment.ps1` 后运行 `dotnet run --project tests/integration -c Release -- "$PWD/output/app"`。测试 HTTP 服务只绑定本机回环，不访问用户账号或外部网络。

## 交付限制

便携包未签名，依赖 Windows 已有的 WebView2。实测包为 100,203,810 字节，SHA256 见[摘录末行](verification.txt)。首次解压启动单次观测为 4,740 ms，超过设计中的 4 秒参考值。未测试机器重启后的真正冷启动、生产公网 HTTPS 服务、实际令牌、第三方 AI 应用配置、真实云模型、跨账户或长时稳定性。示例只读工具不代表外部程序受沙箱保护。
