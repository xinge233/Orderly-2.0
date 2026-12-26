# 公共接口与运行时上下文

[ADR 0010](../decisions/0010.md) · [MCP 详细映射](../architecture/02-mcp.md) · [扩展指南](../plugins/README.md)

API 是可依赖的调用约定。SDK 是可以额外分发的封装。归序不另发专属 SDK。模块可以直接遵循 MCP 标准，或使用各语言官方协议库。前端从框架获得本次挂载专属的运行时上下文。无需导入宿主实现，也不能把公共接口理解为拥有全部权限。

| 提供者 | 扩展可依赖的内容 | 保持私有 |
| --- | --- | --- |
| 框架后端 | 版本化服务、工具发现、任务结果、受控资源和错误语义 | 数据库、密钥、批准记录、任意进程控制 |
| 框架前端 | 工具调用、导航、通知、对话框、设置、存储、主题、事件、任务、AI 和生命周期中已实现且授权的子集 | 原生桥、全局可写状态、其他视图对象 |
| 模块 | 具体工具 Schema、视图绑定、可调用行为和事件 | 私有数据结构、内部执行类、框架外的跨模块捷径 |
| 主题 | 公共令牌、语义角色、声明式绑定与允许的动效 | 操作批准、任意文件和联网能力 |

以上是接口规划，不表示当前原型已提供整张表。公开契约归 framework/contracts/public，框架内部桥归 internal，业务专属定义归模块 contracts。只维护一份权威定义，说明文档解释行为和错误，不手工复制生成类型。

## 调用生命周期

宿主将模块、调用者、能力和代次绑定到挂载上下文，实际执行时再次检查。视图卸载时取消订阅，迟到的结果不能更新新页面。未知工具、非法参数、权限拒绝、版本过期、超时和提交状态不明需要区分处理。读取可以按策略重试，写入结果不明时先核对。禁止以模型传入的 confirmed 参数替代用户授权。

MCP 日期版本、宿主公共接口、模块发行版本、视图契约和持久化格式分别管理。兼容新增字段时先部署能容忍它们的消费端。移除字段、改变必填性或副作用时发布新主版本，激活前检查兼容与新增权限，提供迁移说明与回退路径。

## P1 工具调用

- [公开上下文](../../framework/contracts/public/view.ts)接受 JSON 对象，支持布尔、数值、嵌套数组和对象。带视图模块只可调用清单中声明且通过发现的工具。主工具仍支持 P0.5 字符串探针和额外的业务结果约束。纯工具模块参考[基础工具](../../modules/utility/module.json)。
- [工具目录](../../framework/backend/mcp/Catalog.cs)从服务取得说明和输入输出 Schema。同一来源不接受重名。内部按来源 ID、工具原名和当前版本定位。模型使用长度受限的稳定别名，通过本次目录快照反查原始身份，热替换后旧请求失效。
- [执行核心](../../framework/backend/execution/ToolHub.cs)接收界面、显式规则、模型适配与授权桥接。执行前校验代次、授权、Schema，最多同时处理 8 个请求。单次执行预算 12 秒，内置读取另设 8 秒。外部连接串行调用，重连会更换授权版本。
- [格式转换](../../framework/backend/ai/ProviderAdapters.cs)从对调用方可见的目录生成声明。function 接受单个函数调用，arguments 为编码后的 JSON 对象字符串，响应通过 tool_call_id 关联。text 接受带 id、name、arguments 的对象或严格编码的 JSON 文本。未知顶层字段、重复键、未知别名和普通聊天内容被拒绝。测试不向模型服务发送数据。
- 外部调用方只使用 MCP 发现与调用。原生授权、更新、用户确认、审计和连接管理没有注册为工具。操作方式见[接入说明](../roadmap/p1.md)。

### 支持的契约

最外层为对象。[校验器](../../framework/backend/tools/ToolContract.cs)支持单一基本类型、properties、required、布尔 additionalProperties、items、enum、const、数值上下限、字符串长度和数组长度。未声明的输入字段默认拒绝。暂不支持引用、组合分支、格式和正则约束，遇到不支持的关键字拒绝加载该目录，不向网络解析 Schema。工具名限 128 个 ASCII 字母、数字、点、下划线或连字符。每个来源最多 128 个工具、16 页，单个 Schema 文本不超过 32,768 字符。输入上限 32 KiB，结构化返回按声明校验。无输出 Schema 的纯文本服务只返回展示数据。

当前只支持一个可视模块入口和多个工具来源。服务与工具授权按运行会话和连接管理，不提供多租户隔离。安全边界见[运行时设计](../architecture/03-runtime.md)。

## P0.5 历史子集

- [公开视图契约](../../framework/contracts/public/view.ts)提供版本、预览标记、受限工具调用和跳转模块管理。挂载后支持刷新、更新上下文和释放。调用代次由工作台绑定，在运行时取得读取资格时再次检查。
- [工作台桥](../../framework/contracts/internal/desktop.ts)仅用于桌面内部通信。管理指令不会进入模型工具清单。业务调用由后端转换为 MCP tools/call，参数为字符串字段对象，结构化结果按受信任清单中的约束检查。当前只支持单个只读工具，不实现任意 JSON Schema 解释器。
- [日程视图绑定](../../modules/calendar/contracts/view.ts)向默认主题提供日期、条目、筛选和操作。主题只接收这些绑定。后端类型、TS 类型和清单目前分别维护，通过探针及桌面测试核对。签名、沙箱、动态安装与权限策略暂未实现。

## P3 内置业务和外观

[Policy](../../framework/contracts/public/resources/Policy.cs) 定义内置业务策略和宿主之间的查询与提案。[Controller](../../framework/contracts/public/resource.ts) 接受 ResourceContext 并持有业务绑定，视图只接收 model。完整视图可以替换，控制器状态跨视图保留。[主题契约](../../framework/contracts/public/theme.ts) 规定包、用户偏好与预留桌面入口。[开发指南](../plugins/themes.md)列出受支持的安装字段和独立构建方式。

## P2 内置资源视图 v1（历史）

[ResourceContext](../../framework/contracts/public/resource.ts) 由宿主按来源注入。视图挂载返回释放函数。业务前端持有可变状态，再向默认主题传递 [日程绑定](../../modules/calendar/contracts/schedule.ts) 或 [文件绑定](../../modules/files/contracts/explorer.ts)。上下文只提供本模块动作、当前目录和打开原生目录选择的入口。未授权第三方脚本不能使用这一内置路径。

[日程](../../modules/calendar/actions.json)和[文件](../../modules/files/actions.json)给出操作清单，问号表示可选，工具名为来源 ID、下划线和操作名。写入返回 change，包含 id、state、detail、caller、source、tool、version 与 at。宿主确认后返回最终状态。其他 MCP 客户端没有私有变更接口。详见[决策](../decisions/0011.md)。

## P4 本机入口

[离线命令契约](../../framework/contracts/public/local.ts)由[内置规则模块](../../modules/assistant/frontend/index.ts)实现。框架向它提供规则调用，返回文字或导航目标。权限和写入审批由宿主决定。只读导出与写入试点分会话配对。新增写入的 requestId 幂等约定与参数见[P4 本机写入说明](../roadmap/p4.md)。
