# 开发与协作

构建、启动与验证入口见[项目首页](../../README.md)。先读[当前状态](../roadmap/README.md)，按任务读取相关 ADR 和契约。旧版审计保留固定代码链接，旧仓库不参与新工程构建。

## 并行工作

- 修改同一功能的前后端时，先确定输入、输出、错误、权限和版本样例。共同契约指定一个维护者。模块后端、前端、主题和测试由不同任务各自负责，避免同时编辑入口、锁文件或同一清单。
- 适合委派的独立小任务可通过 MCP 交给 DSH，例如核对索引、按既定决策整理资料、补充明确的测试样例。交接写清允许改动的路径、输入、验收和禁止事项。主任务负责判断架构、检查改动和复测。模型档位估计仅用于分工，不代替项目测试。
- 不向扩展开发工具或公开仓库提供用户数据、凭据、机器路径、整段会话与无关背景。运行样例采用虚构数据。自动生成的资料也需核对代码事实。
- 文档与实现同一变更交付。接口变更查使用方与兼容矩阵，重大取舍新增或替代 ADR。新证据标明环境、样本与局限。修复问题时保留或加强已有断言。

## 验证层次

单元与模块测试验证本地逻辑。架构检查验证依赖、清单和文档。跨端探针验证协议。桌面测试覆盖 WebView2 与进程边界。发布前还要在独立目录解压后验证，包内剔除开发环境、测试配置、真实数据和诊断文件。

## 独立构建与预览

在仓库根目录运行。Windows 环境版本见[首页](../../README.md)。本地装有 .NET 10 SDK 时可直接使用，脚本也会识别 `.dev/tools/dotnet`。前端共用根目录锁文件与依赖，分别执行类型检查和打包。

| 目标 | 命令 | 验证方式 |
| --- | --- | --- |
| 前端准备 | `pnpm install --frozen-lockfile --ignore-scripts` | 后续前端命令只需此工具链 |
| 工作台 | `pnpm dev` 或 `pnpm run build` | 浏览器显示空工作台与管理、记录页，无原生桥 |
| 日程前端 | `pnpm run dev:calendar` 或 `pnpm run build:calendar` | 浏览器使用模拟数据，可切日期、筛选和展开。构建生成独立 JS 与 CSS |
| 后端准备 | `. ./scripts/build/Environment.ps1` | 当前 PowerShell 会话配置 SDK 与缓存路径 |
| 框架后端 | `dotnet build framework/backend -c Release` | 只编译运行时，无需日程 |
| 日程服务 | `dotnet build modules/calendar/backend -c Release` | 默认 v1，加 `-p:Edition=2` 编译 v2。工具定义见[模块清单](../../modules/calendar/module.json) |
| 无模块桌面 | `pwsh -File scripts/build/Build.ps1 -FrameworkOnly -Test` | 再运行 `pwsh -File scripts/start/Start.ps1 -FrameworkOnly`，输出在 output/framework |
| 隔离验证 | `pwsh -File tests/architecture/FrameworkOnly.ps1` | 在 .dev/tests 新建没有业务源码的副本构建，并验证界面 |
| 日程隔离验证 | `pwsh -File tests/architecture/ModuleOnly.ps1` | 分别在无界面、无后端的两个副本编译服务、视图与预览 |
| 依赖和文档 | `pwsh -File tests/architecture/Check.ps1` | 含故意越界和路径错误的反例，静态检查不能代替进程验证 |
| 空间检查 | `pwsh -File scripts/maintenance/Inspect.ps1` | 只读列出各开发目录体积 |

每次完整构建先在 .dev/build 暂存。成功后将同目标的旧产物移到 .dev/build/previous-*，不覆盖开发数据。重复测试的 WebView2 配置、解压副本和历史产物会占用空间。确认不再需要时可自行清理这些运行副本。常规启动脚本使用 .dev/data，测试使用 .dev/tests，正式包默认使用当前用户的本地应用数据目录。生产版完整数据分区仍属[设计](../architecture/structure.md)。

P1 构建脚本登记日程主视图与基础工具服务，按版本目录启动对应程序。使用 -Test 时也执行[跨进程测试](../../tests/integration/Program.cs)。构建清单和同页脚本都有本机代码执行风险，只能使用可信发行目录。请勿将他人提供的包、JS 或清单直接放入程序目录。

## P3 业务策略、前端与主题

[主题开发指南](../plugins/themes.md)包含独立构建、模板和离线预览命令。[桌面验收](../testing/p3/README.md)覆盖组合切换、故障与缩放。[架构决策](../decisions/0012.md)说明受信任的发行目录和本地安装包的边界。
