# 仓库与部署结构

七个主要开发目录。下图是职责规划。小功能先用单文件，有真实代码和独立职责时再建子目录。工程配置留在其工具要求的位置。

```text
main/
  framework/
    backend/       API、执行、插件监管、MCP、AI、外观匹配、权限、存储、事件、通知、历史
    frontend/      工作台、上下文、视图、公共组件、导航、状态、挂载、预览
    desktop/       WPF 窗口、WebView2 消息桥、原生确认、托盘、快捷键、悬浮入口
    contracts/     public 对扩展开放，internal 用于框架内部通信
  modules/<id>/
    module.json    标识、版本、入口、工具、权限和兼容性
    backend/       MCP 工具、业务模型、服务、存储与补偿
    frontend/      数据请求、状态、操作和可供主题使用的绑定
    contracts/     工具、事件、设置、视图和样例
    themes/default/  默认视图、布局、组件、样式、动效、素材
    ai/            可选专属提示词、规则及样例
    resources/     非主题业务资源
    tests/         模块独立验证
  themes/
    global/<id>/                   全局主题
    modules/<moduleId>/<themeId>/  额外模块主题
  templates/       模块与主题脚手架、最小示例
  tests/           架构、MCP、热替换、契约、桌面、权限和性能等跨工程测试
  scripts/         构建、启动、验证、维护与发布
  docs/            需求、设计、决策、开发、接口、路线和证据
  .github/         持续集成
  .dev/            工具、依赖、编译中间产物、测试、日志、开发数据
  output/          app 当前开发产物，release 可分发包
```

仓库根的 AGENTS.md 概括边界并导航，README 面向使用者。框架、模块和主题目录只补充各自规则。构建归序与启动归序提供两个快捷入口。无独立 sdk、layouts、motions、presets 工程。模块自测在本模块内，跨工程验证在根 tests。

## 开发和运行数据

构建工具放 .dev/tools，NuGet 等缓存放 .dev/dependencies，编译输出放 .dev/build，临时文件、日志与测试环境按用途分开。允许包管理器所需的依赖链接。常规清理仅针对可再生产物，禁止借清理缓存删除模块源码、用户配置和恢复记录。

正式安装目标为当前用户本地应用数据目录 Orderly2，按 config、data、modules、themes、ai、snapshots、history、cache、logs、temp、webview 和 staging 分开。配置只留凭据引用。用户安装包和组合记忆独立于内置包，版本目录不可原地覆盖。文件回收按授权目录与磁盘卷管理。开发与测试均使用独立目录。

## 层次关系

前端通过受控桥请求框架服务。后端决定权限，注册工具、监督进程并记录结果。模块后端按 MCP 接收业务调用，模块界面只拿授权上下文。主题根据绑定渲染。框架不引用业务类型，模块不引用框架私有类，模块之间不共享内部代码或私有数据。部署形态与依赖方向不同，宿主可以在运行时发现模块而无需在编译时认识它。

## P4 新增入口

- [安装核心](../../scripts/release/setup/Installation.cs)与[更新源](../../framework/backend/delivery/ReleaseFeed.cs)分别负责本地安装事务与发行包筛选。
- [系统设置](../../framework/frontend/src/SystemPanel.vue)经过[原生宿主](../../framework/desktop/SystemPanel.cs)管理桌面选项、配对、诊断与手动更新。[桌面快捷入口](../../framework/desktop/DesktopEntry.cs)不持有业务数据。
- [离线助手](../../modules/assistant/frontend/index.ts)独立构建为受信任的命令模块，沿用模块调用与规则授权路径。外部新建通过[配对会话](../../framework/backend/mcp/ReadOnlyExport.cs)和[提交回执](../../framework/backend/workspace/ExternalWrites.cs)实现。

## P2.5 和 P3 新增入口

- [公共策略接口](../../framework/contracts/public/resources/Policy.cs)连接 modules 下各自的 backend/logic 与宿主执行器。内置日程和文件管理分别通过[独立 MCP 执行器](../../framework/worker/Program.cs)提供可信策略，支持[手动热替换](../plugins/backends.md)。外部工具仍通过 MCP 进程或网络接入。
- [主题存储](../../framework/backend/appearance/ThemeStore.cs)验证包与保存偏好。[外观管理](../../framework/frontend/src/appearance/manager.ts)组织切换，[解析规则](../../framework/frontend/src/appearance/resolve.ts)选择每个模块的视图。
- [全局主题](../../themes/global/index.ts)绑定布局与场景。默认模块视图在 modules 下的 themes/default。额外视图在 themes/modules 下。详见[开发指南](../plugins/themes.md)。

## P1 新增入口

- framework/backend 下的 tools、execution、ai 和 mcp 负责契约、执行、模型适配与协议连接。原有生命周期监管继续负责内置服务的切换与排空。
- [桥接程序](../../framework/bridge/Program.cs)单独发布到应用根目录，复用宿主的工具与授权。管理操作由[桌面原生窗口](../../framework/desktop/Management.cs)确认。
- [基础工具](../../modules/utility/module.json)是第二个内置模块。只有后端，按需启动。构建目标通过 builtins 目录登记附加模块，保留 builtin.json 作为首个工作台视图的入口。
- [集成探针](../../tests/integration/Program.cs)启动独立服务、真实回环 HTTP 和原始协议客户端。[六阶段说明](../roadmap/p1.md)列出使用步骤和对应代码。

## P0.5 历史入口

| 边界 | 当前实现 |
| --- | --- |
| 桌面 | [窗口与桥](../../framework/desktop/Program.cs)从可信部署目录读取可选的 builtin.json。没有清单时运行空工作台 |
| 框架后端 | [清单校验](../../framework/backend/plugins/ModuleDefinition.cs)、[代次和排空](../../framework/backend/plugins/ModuleRuntime.cs)、[进程和 MCP](../../framework/backend/mcp/ToolWorker.cs) |
| 框架前端 | [工作台](../../framework/frontend/src/App.vue)、[内部桥](../../framework/contracts/internal/desktop.ts)、[公开绑定](../../framework/contracts/public/view.ts) |
| 日程 | [声明](../../modules/calendar/module.json)、[服务](../../modules/calendar/backend/Program.cs)、[状态和请求](../../modules/calendar/frontend/calendar.ts)、[完整默认视图](../../modules/calendar/themes/default/Agenda.vue) |
| 外观 | [全局默认样式](../../themes/global/default/styles.css)提供公共变量和外壳样式。日程内部结构和局部样式一起放在模块默认主题中 |

根目录的 package.json、锁文件与 Vite 配置供两套前端构建复用。Vite 依照包管理器约定在根目录使用 node_modules 链接。本阶段宿主轻量集成一个只读样例，尚未建立多模块目录、安装器或主题选择器。
