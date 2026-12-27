# P5 本机验收

测试使用隔离的 Windows 资料和虚构文件。以下用例可在仓库根目录复跑。性能数据见[审计记录](../../audits/p5/performance.md)。

| 命令 | 本机结果 |
| --- | --- |
| `pwsh -File scripts/build/Build.ps1 -Portable -Test` | 通过。覆盖双向 MCP、幂等、重放、断连、授权、外部服务失效、文件与记录恢复、加字段迁移和 33 步桌面场景 |
| `pwsh -File tests/upgrade/Test.ps1 -Rounds 100` | 两个模块各 100 次。检查每次审批、进程退出、摘要变化、过期路由与预览、拒绝跨来源、契约变化、迁移、损坏、崩溃重启及安全模式。3,000 个文件并发枚举时另一模块可用，撤销根目录中止扫描 |
| `pwsh -File tests/architecture/Additional.ps1` | 仅在分发副本加入测试便笺，再移走。验证 3 → 2 个首页摘要、独立页面和 18 → 17 个工具。此处增删分发模块会启动新进程，与运行中替换已注册后端分开验证 |
| `pwsh -File tests/architecture/Check.ps1`、同目录 FrameworkOnly.ps1 与 ModuleOnly.ps1 | 边界反例、无业务模块启动、独立模块与视图构建通过 |
| `pwsh -File tests/appearance/Test.ps1` 与 Faults.ps1 | 100 次切换、第三视图、草稿、选择、缩放、安全模式、缺失、不兼容及异常回退通过 |
| `node tests/assistant/rules.mjs` | 70/70。含否定、撤回、多动作和歧义处理 |
| `dotnet run --project tests/backup -c Release` | 同资料还原、校验失败、保留还原前副本、权限清理、在途操作失效、实际文件内容不变通过 |
| `pwsh -File tests/entry/Test.ps1` 与 tests/delivery/Desktop.ps1 | 快捷目标替换、清除、退出清理，离线开关和诊断隐私标记通过 |
| `pwsh -File scripts/test/Portable.ps1` | 便携包解压、内容清单与不依赖系统 .NET 的桌面场景通过 |
| `pwsh -File tests/delivery/Test.ps1` | 63 项通过。真实 P4 ZIP 解包的安装布局、过渡包、后续升级、故障注入、断点恢复和卸载保留资料 |

## 第三模块异步加载回归

[首次 Windows CI](https://github.com/xinge233/Orderly-2.0/actions/runs/52054425624) 在便笺摘要文案检查失败。首页在数据到达前已经渲染加载提示，段落存在无法证明请求已完成。让测试控制器的首次响应至少耗时 1.2 秒后，本机复现了相同错误。测试现等待卡片计数渲染，再核对计数与原有摘要文案。保留慢响应场景，未延长测试超时。运行 `pwsh -File tests/architecture/Additional.ps1` 验证加入和移除模块两种状态。

## 范围和限制

首轮交付套件使用构建 20261227035241。修复缓存损坏回退后重新构建 20261227035825，再次运行完整构建测试及便携包验证。最终源代码将还原退出的异步调度显式标为无需等待，另验桌面项目零编译警告。测试用开发机本地工具链时，先在 PowerShell 运行 `. ./scripts/build/Environment.ps1`。

没有运行旧安装器对真实注册表或开始菜单的写入。部分磁盘和权限故障通过注入模拟，未实测物理断电。自动测试直接调用受信任后端导入、备份和还原接口，没有在用户资料上点击原生授权框。未测试任意第三方原生代码的恶意行为。未进行线上正式发布。
