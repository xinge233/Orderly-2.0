# 归序 1.x 架构审计

[返回总体方案](README.md) · 审计基线 [Orderly @ dc3d04e](https://github.com/xinge233/Orderly/tree/dc3d04e38b2eb40d318235530b9baa05df91269d/)

本次核对远端 main、本地旧仓库 HEAD 和已跟踪文件，提交均为 `dc3d04e38b2eb40d318235530b9baa05df91269d`。以下是静态审计，聚焦边界和生命周期。未运行旧程序、未执行旧测试、未读取用户工作区数据或模型凭据。源码能证明存在某条路径，无法单凭它推断实际内存、时延或漏洞。

## 1. 旧系统怎样完成一次任务

| 环节 | 源码事实 | 对 2.0 的影响 |
| --- | --- | --- |
| 启动与展示 | [启动脚本](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/scripts/start.ps1#L444-L549)编排 Java、后台构建、监听和 AI 服务。[父工程](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/pom.xml#L6-L27)使用 Java 21 与 Spring Boot 3.4.12。[桌面壳](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/desktop/webview2-host/src/MainForm.cs#L118-L178)处理 WebView2 消息、导航与新窗口。 | 保留原生桌面入口和导航控制。将开发构建移出用户启动链，AI 不应阻塞文件浏览。 |
| 发现模块 | [ContractCatalog](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/host/src/main/java/com/orderly/host/contract/ContractCatalog.java#L38-L153)用 URLClassLoader 和 ServiceLoader 把 JAR、描述、执行器和界面资源绑定。[OrderlyModule](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/kernel/src/main/java/com/orderly/kernel/OrderlyModule.java#L6-L95)定义查询、初始化、快照等 Java 接口。 | 已有插件化基础。Java 进程内接口同时承担通信与运行环境，换语言、独立回收和故障隔离都需要新边界。 |
| 意图与查询 | [Python 服务](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/ai/src/orderly_ai/service.py#L74-L140)协调模型。[AiInterpretService](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/host/src/main/java/com/orderly/host/ai/AiInterpretService.java#L312-L343)调用查询后组织回传数据。[AiQueryService](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/host/src/main/java/com/orderly/host/ai/AiQueryService.java#L33-L44)定义每批 4 项、单项 16 KiB、总计 64 KiB 的结果限制。 | 保留结果预算，增加按字段决定能否发往云端的规则。准许本地查看不自动授权上传。 |
| 执行与恢复 | [AiActionService](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/host/src/main/java/com/orderly/host/execution/AiActionService.java#L224-L248)检查最高风险与确认，控制类动作不能混批。[执行核心](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/host/src/main/java/com/orderly/host/execution/ActionExecutionCore.java#L159-L224)获取快照后调用模块，[失败路径](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/host/src/main/java/com/orderly/host/execution/AiActionService.java#L400-L455)逆序尝试补偿。 | 保留统一执行、审计和逆序补偿。把布尔确认升级为宿主保存的一次性授权，绑定参数和版本。 |
| 状态与文件 | [WorkspaceRuntime](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/host/src/main/java/com/orderly/host/runtime/WorkspaceRuntime.java#L188-L365)同时处理规则、文本检索、资源引用和文件根授权。[日程模块](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/Module/module_calendar/src/main/java/com/orderly/module/calendar/CalendarModule.java#L329-L390)内含具体逆操作。 | 业务逻辑与系统权限需要分开。更新后若直接让新模块解释旧快照，可能导致错误恢复。 |
| 渲染 | [app.js](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/frontend/src/app.js#L3020-L3062)动态导入模块脚本并要求默认挂载函数，[上下文](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/frontend/src/app.js#L3091-L3134)还含文件浏览、风险控制、AI 设置等专用入口。 | 具备动态挂载能力。共享页面环境不能隔离任意第三方脚本，继续扩充通用上下文会使宿主跟随每个模块变化。 |

## 2. 规模与文档偏差

以 [Module 目录](https://github.com/xinge233/Orderly/tree/dc3d04e38b2eb40d318235530b9baa05df91269d/Module) 下每个已跟踪的 `src/main/resources/orderly-modules/*.json` 为单位，分别统计顶层 actions、queries 数组长度，另核对各自的 orderly-ui/module.json。仅统计声明，未将 HTTP 端点、运行时开关或 UI 按钮算作工具。

| 模块 | 动作 | 查询 | 重做建议 |
| --- | ---: | ---: | --- |
| [calendar](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/Module/module_calendar/src/main/resources/orderly-modules/module_calendar.json) | 17 | 7 | 先用今日日程验证只读，改期验证写入。待办已在这里出现。 |
| [fs](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/Module/module_fs/src/main/resources/orderly-modules/module_fs.json) | 8 | 8 | 以授权根列目录验证真实文件边界，覆盖与回收后置。 |
| [materials](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/Module/module_materials/src/main/resources/orderly-modules/module_materials.json) | 13 | 6 | 资料检索与内容索引按需激活，避免默认启动索引器。 |
| [system_control](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/Module/module_system_control/src/main/resources/orderly-modules/module_system_control.json) | 2 | 3 | 管理视图可换，最终授权归宿主。 |
| [system_codegen](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/Module/module_system_codegen/src/main/resources/orderly-modules/module_system_codegen.json) | 0 | 0 | [生成器控制器](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/host/src/main/java/com/orderly/host/codegen/CodegenController.java#L136-L245)另有生成、构建、预览等端点，需独立设计开发者工具。 |
| **合计** | **40** | **24** | **5 份 UI 清单** |

- 已跟踪的 `contracts/*.schema.json` 共 52 份，包含 AI、执行和设置等多类协议，不能视作 52 个插件。[架构说明](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/docs/agents/architecture-baseline.md#L46-L64)仍列独立待办目录，但该提交没有对应的独立模块清单。
- [主题说明](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/themes/README.md#L1-L5)列出五个目录主题，实际 `themes/*/theme.json` 有六份，另有[众生行记](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/themes/living-chronicle/theme.json#L1-L17)。只统计清单文件，不保证六个包均能成功加载。
- 按包含注释与空行的文本行计，[app.js](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/frontend/src/app.js) 6,566 行、[app.css](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/frontend/styles/app.css) 5,455 行、WorkspaceRuntime 2,630 行、ContractCatalog 1,608 行。行数用于定位审查对象。判断耦合的依据是前面的职责交叉和下面的具体分支。

## 3. 为什么能新增却不能替换

[刷新入口](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/host/src/main/java/com/orderly/host/modulecontrol/ModuleRefreshService.java#L110-L159)经协调器拒绝执行期间的变更。它比较已加载源码与 JAR 摘要，遇到修改或移除返回 `RESTART_REQUIRED`。对于新增模块，[预检与提交](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/host/src/main/java/com/orderly/host/modulecontrol/ModuleRefreshService.java#L176-L204)会先准备候选，再登记偏好，登记失败可回滚。[集成测试](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/host/src/test/java/com/orderly/host/modulecontrol/ModuleRefreshIntegrationTest.java#L47-L138)明确覆盖追加、变更和删除场景。

**审计判断**　 这是明确的生命周期约束。去掉重启提示无法解决旧实例正处理调用、数据版本不兼容、旧页面仍持有句柄的问题。2.0 可复用候选预检和失败保旧的思路，补上版本路由、开放调用计数、写入屏障和回收。Java 改成进程外服务同样可做，热加载并不要求换成 TypeScript。

## 4. 主题与前端的实际边界

[ThemeCatalog](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/host/src/main/java/com/orderly/host/theme/ThemeCatalog.java#L72-L112)在构造时生成固定快照。前端[支持切换已登记主题](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/frontend/src/app.js#L2028-L2062)，同时[定义主题专用常量](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/app/frontend/src/app.js#L286-L297)，并在切换路径中判断特定主题。下面三项能力各有不同的实现条件。

1. 已安装主题即时切换，旧版已有基础。
2. 运行时安装、替换或删除包，需要目录重新发现、资源验证与回退。
3. 把主区、侧栏、卡片、动效换成另一套结构，需要宿主提供稳定的布局语义和生命周期，单纯替换 CSS 无法覆盖。

## 5. 重做优先级

| 优先级 | 风险或机会 | 如何检验新方案 |
| --- | --- | --- |
| P0 | 进程内插件拥有与宿主接近的执行环境。第三方程序不能仅靠清单限制。 | 受限包带入口时不执行。本地可执行服务必须明示权限。 |
| P0 | 更新与在途写入、历史补偿互相影响。 | 写入中更新、进程崩溃、旧快照恢复分别做故障注入。 |
| P0 | 查询结果从本地进入模型上下文。 | 本地可见但禁止外发的字段在模拟云端捕获中为零。 |
| P1 | 宿主大上下文、专属主题分支与生成器专用接口。 | 新增普通模块或布局无需改宿主源文件。生成器不能自行安装执行。 |
| P1 | 文档与清单分歧。 | 未来由持续集成从发布清单生成模块能力表并检查差异。 |

旧仓库保留为行为和测试设计参考。2.0 使用独立数据目录，不导入旧 JAR、旧授权、旧数据或旧密钥，亦不操作旧版安装与数据。
