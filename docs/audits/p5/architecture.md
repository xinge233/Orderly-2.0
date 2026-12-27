# 架构审计

P4 的工具统一入口为 ToolHub。外部服务和只读样例已使用独立 MCP 会话，但日程及文件写入经 Workspace.Invoke 在同一进程调用程序集。程序集只在 Workspace.DisposeAsync 时卸载。原来的 Version 同时承担权限键、历史兼容和路由标识，更新二进制而保持清单不变无法区分两次激活。

P5 的调用路径为界面、规则、模型或配对请求 → ToolHub → Workspace → 按来源独立的 MCP Worker → 只读结果或提案 → 宿主核验、确认和事务。配对不能调用任意写工具。开发者通过 [公开契约](../../plugins/backends.md) 交付。后端热更新保持当前动作目录，新增模块与新增受信任视图仍走分发构建。
