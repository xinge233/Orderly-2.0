# 统一 AI 调用与双向 MCP

[返回总体方案](README.md) · [插件升级机制](03-runtime.md)

## 1. 一种工具定义，多个调用入口

目标是让归序里能被 AI 执行的每个业务动作和查询都能被标准 MCP 客户端发现和调用。**每个操作单独成为工具**，例如 `calendar_agenda` 和 `calendar_event_reschedule`。只提供一个要求调用方继续理解专有数组的 `orderly_execute` 会把原来的耦合保留下来。

模块只维护一份工具名称、说明、输入和输出 JSON Schema。宿主从它生成 MCP 工具目录、模型供应商的函数声明、UI 的类型和测试样例。模块私有的风险、补偿、权限和界面信息归宿主管理。普通 MCP 客户端无需安装归序 SDK，也不用读归序的模块清单。

| 入口 | 调用方提交什么 | 归序怎样处理 |
| --- | --- | --- |
| 支持原生工具调用的模型 | 供应商的函数名、调用 ID 与参数 | 只给模型授权工具的声明。将返回的调用转换为 MCP `tools/call` 参数，保留原始调用 ID 关联结果。 |
| 只能生成文本或结构化输出的模型 | 受限的工具名与参数，或可识别的旧动作格式 | 严格解析和校验，未知工具、歧义或多余字段拒绝。普通聊天文本永不作为指令直接执行。 |
| 本地规则、小模型、主窗口、悬浮球 | 用户意图或明确的工具调用 | 意图先转成候选。明确操作可以跳过模型，进入相同的调用处理器。 |
| 其他 MCP 客户端调用归序 | 标准发现与调用请求 | 本地桥接进程转交宿主，按该连接的授权独立筛选工具。 |
| 归序调用第三方服务 | 用户配置的外部 MCP 服务 | 归序担当客户端，获取工具目录并绑定来源，再经统一执行路径调用对端。 |

**协议边界**　 大模型的聊天请求、流式文本、令牌统计仍由供应商适配器处理。MCP 规范化的是工具交互。宿主内部采用同一 MCP 请求、结果类型和处理器，进程内可直接传对象，跨进程按标准传输。UI 的挂载、桌面窗体、授权确认和审计属于宿主控制流程，不能被模型伪造成普通可调用工具。

## 2. 从旧协议逐项转换

旧版 [AI 决策 Schema](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/contracts/ai-service-decision.schema.json#L1-L46)分五类，[参数对象](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/contracts/ai-service-decision.schema.json#L200-L224)包含 moduleId、actionId 或 queryId 和 arguments。[Python 校验](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/ai/src/orderly_ai/decisions.py#L46-L105)依据动作卡片匹配。[模型请求](https://github.com/xinge233/Orderly/blob/dc3d04e38b2eb40d318235530b9baa05df91269d/ai/src/orderly_ai/provider.py#L284-L351)另有供应商格式。迁移时要分开这两层。

| 旧版或输入 | 2.0 处理 | 外部客户端看见什么 |
| --- | --- | --- |
| QUERY 中的一项 | 用来源、模块、queryId 查明确映射，参数按 Schema 转成对象。查询按只读候选处理，仍核验权限。 | 一次 tools/call，结果含结构化数据与可读摘要。 |
| ACTIONS 中的一项 | 映射到具名工具，按实际副作用分类，敏感请求进入宿主确认。 | 普通工具调用或清楚的拒绝、待处理、失败结果。 |
| 多个动作、引用前一步结果 | 宿主生成有序步骤，逐步解析引用并重新校验。逐步产生 MCP 调用，保留工作流 ID 与独立调用 ID。 | 各步骤可单独使用。确有跨端编排需求时再提供受限的工作流工具。 |
| PLAN | 先生成待审查的步骤列表，尚未调用任何工具。 | 计划展示属产品能力，可另做只读预览。 |
| QUESTION / VIEW | 由会话层澄清或展示，若查看需要读取数据，则另调具名查询。 | 没有业务调用时不生成虚假的工具。 |
| 对话、模型配置、记忆保存 | 区分聊天文本与真实操作。允许 AI 请求的记忆变更也定义为独立工具，密钥、批准权限、取消安全限制永不开放。 | 只看得到显式公开的业务能力。 |

旧格式适配器用于验证映射或接入仍输出旧结构的模型，可选安装。无需长期保留原 Python 决策服务。对 40 个动作、24 个查询逐项记录“重建、合并、移除、宿主私有”及理由，未实现项不出现在可用目录。新模块无须编写旧格式。

## 3. 一次完整调用

以“把今天下午的例会改到三点”为例。以下是**设计样例**，使用虚构日程，展示字段语义，不是抓取的运行日志。

| 阶段 | 字段或动作 | 谁负责 |
| --- | --- | --- |
| 发现 | `tools/list` 返回 `calendar_agenda` 与 `calendar_event_reschedule` 的名称、用途、inputSchema、outputSchema。其中后者仅对获准写入的入口可见。 | 目录服务按调用者筛选，处理分页。 |
| 查询 | 旧 `module_calendar + calendar.agenda` 对应 `calendar_agenda`。方法 `tools/call`，请求 id 为 41，params.name 为工具名，params.arguments 含带时区的 from、to。 | 入口适配器负责生成标准请求，现代版元数据由 SDK 填充。 |
| 返回 | result.structuredContent 提供日程 ID、起止与版本，result.content 提供简短文本。两场同名会议时停下让用户选择。 | 结果校验后按场景投影，模型不自动得到备注。 |
| 提案 | 旧 `calendar.event.reschedule` 对应 `calendar_event_reschedule`。请求 id 为 42，参数为 eventId、newStartAt、newEndAt、expectedRevision。保持原时长，显示日期、时区和新旧时间。 | expectedRevision 是新设计，来自查询结果。未查到则补查，不能由模型猜测。 |
| 确认 | 原生窗口展示发起方、对象、改动、冲突和恢复方式。拒绝或超时则不写入。 | 宿主签发内部一次性许可，绑定调用方、工具版本、规范化参数、对象版本和期限。工具参数中不接收 confirmed。 |
| 提交 | 再核对权限、代次、日程版本。记录操作 ID 与快照，提交成功后返回新版本及执行记录 ID。 | 外部客户端只收必要结果，供应商适配器按其原调用 ID 回填。 |

**等待策略**　 首版外部只开放选定只读工具。后续开放写入时优先在一次请求期限内等待本机用户确认，超过期限且尚未提交即取消许可。客户端断开后不允许离线追认。若执行已经开始且结果不明，返回或记录“待核对”，禁止自动重试。确需异步再协商 Tasks 扩展，不能把普通的工具返回值冒充异步协议。

## 4. 协议兼容与传输

按 [MCP 版本页](https://modelcontextprotocol.io/specification/versioning)和 [C# SDK 版本策略](https://github.com/modelcontextprotocol/csharp-sdk/blob/main/docs/versioning.md)选定 **2026-07-28** 为设计基线，兼测 **2025-11-25**。首选[官方 C# SDK 2.x](https://www.nuget.org/packages/ModelContextProtocol/2.0.0)，实施时锁定经过互通测试的修订版。协议日期、SDK 版本、业务契约版本和插件发行版本分别管理。

| 能力 | 现代对端 | 旧版对端 |
| --- | --- | --- |
| 协商 | 每次请求带版本和能力元数据。服务端实现 `server/discover`。归序主动发现后再枚举。 | 使用 `initialize` 和 `notifications/initialized`，保留协商结果。 |
| 传输 | 本机子进程用 [stdio](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports/stdio)，标准输出只写协议，日志走标准错误。远程用 [Streamable HTTP](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports/streamable-http)，由 SDK 同步请求体与必需头。 | 同样先支持 stdio 和 Streamable HTTP。旧 HTTP+SSE 单独列为可选兼容项。 |
| 目录 | 发现与工具列表结果按规范提供 ttlMs、cacheScope。按用户、来源、权限版本分区，授权变化立即失效。有订阅能力时使用 `subscriptions/listen`，否则按有效期或手动刷新。 | 支持列表变更通知时重新拉取，否则主动刷新。 |
| 降级 | stdio 先探测发现接口。HTTP 按状态和响应体判断，交给 SDK 执行[兼容流程](https://modelcontextprotocol.io/specification/2026-07-28/basic/versioning)。 | 认证失败、断线与任意业务失败不能当成切换协议后重做写操作的理由。 |

首期覆盖标准 Tools。静态或只读上下文以后可映射为 Resources，可复用提示模板考虑 Prompts。模型采样、交互式索取输入、自动开放目录根、外部 HTML 界面和后台长任务均按需单独启用。没有实现的能力不对外宣告。参见[版本变化](https://modelcontextprotocol.io/specification/2026-07-28/changelog)和[工具规范](https://modelcontextprotocol.io/specification/2026-07-28/server/tools)。

## 5. 两个方向怎样落地

### 归序作为客户端

1. 用户添加本地程序或 HTTPS 地址。展示发布者、程序路径、参数、工作目录、网络目标和将传递的环境变量名。禁止从模型文本直接启动命令。只接受明确批准的可执行文件与参数数组。
2. 本地服务按需启动。远程服务验证目标、重定向、证书和认证作用域。本机开发服务单独批准。OAuth 走外部浏览器、PKCE、颁发者与资源校验。密钥按服务隔离，绝不传递其他服务的令牌。依据 [MCP 授权规范](https://modelcontextprotocol.io/specification/2026-07-28/basic/authorization)和[安全指南](https://modelcontextprotocol.io/specification/2026-07-28/basic/security_best_practices)。
3. 对工具分页去重、限制数量和描述长度。内部键为来源实例、原名和契约主版本。对仅接受有限字符的模型生成稳定别名，保留反向表。两个服务同名时显示来源，不按到达顺序覆盖。
4. 工具说明、注解与返回均视作外部数据。陌生工具自称只读也不能获得自动执行权。默认禁止自动调用，用户审核后再分配范围。远端更新输入、输出、说明或权限时生成差异并冻结受影响授权。
5. 按输入 Schema 验参，限制深度、体积、超时及并发。声明输出结构时校验 structuredContent。无结构的旧服务可保留文本，只做展示，不能直接充当后续写入参数。对无效结果隔离，不以成功写入继续编排。

### 归序作为服务端

首选本地 stdio 桥接器。用户在其他客户端登记归序随附的桥接程序。桥接器只翻译 MCP 和本地消息，不另开数据库或第二个执行核心。经[显式访问控制的 Windows 命名管道](https://learn.microsoft.com/en-us/windows/win32/ipc/named-pipe-security-and-access-rights)接入本机已运行的宿主。默认不监听 TCP，不自动启动隐藏的有权限实例。

- 管道仅允许本机当前登录会话，显式 ACL、校验连接方和桥接程序、一次性配对并可撤销。展示实际能验证的身份。客户端自报名称、相同用户或桥接器路径均不足以证明上游 AI 应用身份。无法可靠区分时每次连接让用户确认，默认拒绝敏感操作。
- 默认导出集合为空。用户按连接选择允许的工具、字段和数据范围。列表过滤与调用检查各做一次。第三方远端工具不自动转发，防止循环、泄露和权限放大。主程序退出或锁定策略生效时拒绝新调用。
- 若桥接授权、客户端超时或兼容成本过高，先交付归序调用外部服务和内置工具统一接口。保留独立的只读桥接验证，不为赶进度打开无认证 HTTP。

## 6. 失败语义与验收

| 情况 | 处理 |
| --- | --- |
| 协议请求损坏、方法不存在 | 使用 JSON-RPC / MCP 对应错误。工具执行失败遵循工具结果 `isError` 语义，不把异常堆栈发给模型。 |
| 权限撤销、对象过期、用户拒绝 | 在副作用之前终止并给出可理解的原因。旧授权不能复用。 |
| 外部写超时、取消后状态不详 | 记录操作 ID，尝试对账。没有可靠幂等保证和对账接口时交人工核对。 |
| 批次部分成功 | 仅对有可靠逆操作的步骤逆序补偿。非补偿操作从要求可恢复的批次中排除或单独确认，显示实际部分成功。 |

验收用同一组虚构日程，分别从规则、供应商函数调用、文本适配、界面和已授权的标准客户端进入。比较工具标识、规范化参数、风险判断和审计结果。未经授权的客户端应看不到且调不动该工具。**接入一个新模型只改供应商适配器，增加一个普通工具只改模块，增加一个标准调用方无需修改日程模块。**
