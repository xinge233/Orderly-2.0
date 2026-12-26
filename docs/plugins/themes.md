# 主题开发与 AI 协作指南

[体验与恢复](../roadmap/p3.md) · [公共类型](../../framework/contracts/public/theme.ts) · [主题解析规则](../architecture/appearance.md)

## 选择入口

| 目标 | 交付物 | 生效方式 |
| --- | --- | --- |
| 调整全局外观、挂点顺序和布局 | [声明式包](../../templates/global-theme/pine.orderly-theme) | 原生批准后应用 |
| 根据时间或屏幕宽度计算参数 | [可编程包](../../templates/global-theme/clock.orderly-theme) | 审查代码并批准，后台线程计算 |
| 为已有模块指定视图和匹配关系 | [模块主题包](../../templates/module-theme/pine.orderly-theme) | 选择相应全局主题或手动指定 |
| 新增完全不同的组件结构 | [时间轴示例](../../themes/modules/calendar/river/Timeline.vue)、[画廊示例](../../themes/modules/files/gallery/Gallery.vue) | 审查源码，独立构建可信视图 |
| 新的整体场景和外壳能力 | [全局主题注册表](../../themes/global/index.ts)与对应资源 | 可信工程构建 |

## 安装包格式 v1

单个不大于 32 KiB 的 UTF-8 JSON 文件，后缀为 `.orderly-theme`。字段区分大小写。禁止重复字段与未知字段。安装新版本时保持 id 不变。变更内容会显示新摘要，要求再次授权。

| 字段 | 约束 |
| --- | --- |
| api / version | API 为整数 1。发行版为三个点分整数，如 1.0.0 |
| id / title | id 以 user- 开头，最多 48 位小写字母、数字和连字符。标题最多 40 字 |
| base | 全局包使用 harbor 或 night。模块包使用 default 或 alternate |
| target / match | 模块包使用已部署来源 schedule 或 files。match 可选，填写目标全局主题 ID。无 match 时可以手选 |
| accent / radius | 可选六位十六进制色和 0–28 整数圆角。系统会核对强调色可读性 |
| layout | 全局包使用 side 或 top |
| slots | 全局包可以按数组顺序组合 banner、assistant、home。home 必须存在。toolbar 表示显示工具栏助手入口，floating 为后续桌面入口预留。不能重复 |
| program | 可选 JavaScript 函数体。读取只含 width、height 和 hour 的 screenInfo，返回由 accent、radius、layout、slots 组成的对象。模块包不能指定全局布局和挂点 |

程序在应用或更新视觉设置时运行，超时 1.2 秒即终止。程序不是持续运行的时钟。不要传递外部资源、网络地址、业务数据、原生对象、工具调用或 HTML。后台线程的隔离程度有限，只使用可信来源。只读预览图不会运行新程序。

## 开发一个完整视图

- 阅读模块契约。[日程](../../modules/calendar/contracts/schedule.ts)提供日期、安排、冲突、草稿、编辑和加载操作。[文件](../../modules/files/contracts/explorer.ts)提供路径、选中项、查询、预览操作和应用操作。
- Vue 组件接受一个 model 属性。编辑事件调用 model 提供的动作。不要导入宿主内部桥、数据库、模块后端和其他模块私有实现。不要在渲染、挂载和主题重载时写数据。
- 保持同类输入控件的稳定 ID，便于焦点恢复。保留键盘操作、取消、异常提示与禁用状态。使用 scoped 样式与公共变量 `--accent`、`--on-accent`、`--surface`、`--ground`、`--ink`、`--line`、`--muted`、`--wash`、`--radius` 和 `--speed`。不选择框架私有节点。
- 控制器声明 source、支持的工具 API 区间和必要操作。完整视图构建注册在 [Views.mjs](../../scripts/build/Views.mjs)，导出来源、视图变体、视图 API 与版本。缺少资源或版本不符会触发回退。现有发行固定为两种可信视图入口。增加新的入口需扩展目录及兼容检查。
- 可选摘要只允许读取列表。模块可以贡献首页卡片和快捷动作，控制器与全局主题同时声明 reveal 才触发联动反馈。辅助功能优先。

## 预览与独立构建

在仓库根目录使用 PowerShell 7.4+、Node 24 和 pnpm 11。预览使用模块内的合成数据，不启动桌面后端，不需要模型密钥。只读预览不提供原生操作。加 -BuildOnly 只构建，不启动本地服务器。

```powershell
pwsh -File scripts/build/PreviewThemes.ps1
```

以下各行分别构建一个单元。后端需要 .NET 10 SDK。可将 calendar 换成 files。输出为 output/parts 下的独立目录，receipt.json 保存来源、Git 修订号、构建 ID 和文件摘要。

```powershell
pwsh -File scripts/build/Part.ps1 -Module calendar -Part backend
pwsh -File scripts/build/Part.ps1 -Module calendar -Part frontend
pwsh -File scripts/build/Part.ps1 -Module calendar -Part default
pwsh -File scripts/build/Part.ps1 -Module calendar -Part alternate
```

收据反映构建时 HEAD。若工作树有未提交更改，以实际文件摘要为准。独立产物用于分离构建、比对与离线组装。请在新的暂存目录中合并并执行验收，不直接覆盖运行中的程序。独立产物不等同于主题安装文件。

## 给 AI 的任务示例

> 只修改文件画廊组件，先阅读 ExplorerBindings。将列表改成可键盘选择的网格。保留目录浏览、文件筛选、查重、单选和批量操作，以及异常与取消状态。只调用已有绑定，不增加宿主权限。保持与另一视图相同的焦点 ID。分别验证深浅配色、减少动画、200% 缩放、同一批选中文件切换后仍保留。交付源码、独立构建结果和可复测证据。

如果业务契约缺少所需动作，先提交契约变更和兼容样例，由业务模块实现。禁止用主题绕过审批。
