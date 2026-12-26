# 归序 2.0 项目手册

从[当前进度](roadmap/README.md)开始。产品决定、设计目标和可复测行为分开记录。本文档不依赖聊天历史。

| 想了解什么 | 从哪里开始 |
| --- | --- |
| 做什么、明确放弃什么、还有哪些想法 | [产品范围与验收条件](product/README.md) |
| 为什么这样选、哪些条件会改变选择 | [决策索引](decisions/README.md) |
| 工程放哪里、如何并行修改 | [工程结构](architecture/structure.md) · [协作](development/README.md) |
| 为什么重做、技术栈与资源预算 | [旧版审计](architecture/01-audit.md) · [总体设计](architecture/README.md) |
| 模型调用、权限、热更新和数据恢复 | [双向 MCP](architecture/02-mcp.md) · [运行时](architecture/03-runtime.md) |
| 界面、主题、桌面入口 | [视图与布局](architecture/04-ui.md) · [两级主题](architecture/appearance.md) |
| 模块、主题怎么接入框架 | [公共接口](api/README.md) · [扩展开发](plugins/README.md) |
| 当前版本 | [P4 使用指南](roadmap/p4.md) · [选择与权衡](decisions/0013.md) · [P4 验收](testing/p4/README.md) |
| 桌面外观 | [P3 使用指南](roadmap/p3.md) · [主题开发](plugins/themes.md) · [P3 验收](testing/p3/README.md) |
| 本地日程、文件与助手 | [P2 使用指南](roadmap/p2.md) · [P2 验收](testing/p2/README.md) |
| MCP 互通 | [P1 使用指南](roadmap/p1.md) · [P1 验收](testing/p1/README.md) |
| 历史验证 | [P0.5 证据](testing/p0.5/README.md) · [P0.5 清单](roadmap/p0.5.md) · [P0 原型证据](testing/p0/README.md) |

发生冲突时先确认需求与最新采纳的 ADR，再检查机器契约和测试能证明什么。目标不能当成实现记录。修改设计时同步变更受影响的文档与验证，历史证据保留原始口径。
