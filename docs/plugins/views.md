# 模块视图扩展、独立构建与释放保护

[公共资源契约](../../framework/contracts/public/resource.ts) · [视图解析](../../framework/frontend/src/appearance/resolve.ts) · [独立视图构建器](../../scripts/build/Views.mjs) · [独立构建入口](../../scripts/build/Part.ps1) · [外观规则](../architecture/appearance.md)

本文说明 P5.3 起的模块视图目录约定。旧的 `default` / `alternate` 控制器声明与 `adaptTo` 匹配继续有效；新模块可以只提供一个默认视图，也可以登记任意数量命名唯一的变体。模块身份不是框架中的枚举：`initialize`、清单登记、打包和运行时资源加载都按模块自己的 id 工作。

## 1. 目录与清单

每个有前端视图的模块在 `modules/<module>/themes/` 下放置 `views.json`。清单里的 `entry` 是**相对于模块根目录**的 Vue 组件路径，必须落在本模块或公共的 `themes/modules/` 下：

```json
{
  "views": [
    { "variant": "default", "title": "日程列表", "entry": "themes/default/Schedule.vue" },
    {
      "variant": "alternate", "title": "时间轴", "match": "night",
      "entry": "../../themes/modules/calendar/river/Timeline.vue"
    },
    { "variant": "month", "title": "月历", "entry": "themes/month/MonthBoard.vue" }
  ]
}
```

- `variant`：`^[a-z][a-z0-9-]{0,31}$`，同一模块内唯一；必须包含 `default`。它同时是资源目录名、主题 id 的后缀（`<module>-<variant>`）和偏好记忆的键。
- `title`：仅用于外观界面和辅助名称（最长 80 字），不授予权限。
- `match`：可选全局主题 id（`^[a-z][a-z0-9-]{0,47}$`）。没有 `match` 的视图不会被自动选中，只能手动选择。同一全局主题有多个竞选视图时仍要求用户选择；自动匹配后仍遵守 P4 的锁定与记忆规则。
- `accent` / `radius`：可选六位十六进制色、0–28 整数圆角，只影响该视图。
- `entry`：相对模块根的组件路径；构建器会拒绝目录穿越、空值、重复变体、缺少默认视图。

控制器的 `manifest.views` 是浏览器侧的同一份目录（type-checked 为 `ViewManifest[]`，[参考](../../modules/calendar/themes/views.json)）。内置模块直接 `import viewCatalog from '../themes/views.json'` 并写为 `views: viewCatalog.views`；`controllers/.../view.js` 会把这份 JSON 内联进打包产物。

**兼容旧路径**：`manifest.views` 省略时，若 `alternateTitle` 非空，归一化为 `default` + `alternate`（`adaptTo` 变成 `alternate.match`）；只有 `defaultTitle` 时只有默认视图。旧的 `match`、`accent`、`radius` 和 `adaptTo` 字段语义不变。`Calendar` 与 `Files` 的清单已迁移为 JSON，`schedule-alternate` 在 `night` 下仍是原有唯一匹配项。

## 2. 增加一个结构不同的视图（以月历为例）

1. 在新目录写 Vue 组件，例如 [MonthBoard.vue](../../modules/calendar/themes/month/MonthBoard.vue)：接收唯一的 `model` 属性（`ScheduleBindings`），只通过绑定读取、筛选、载入和编辑，不导入框架内部桥或后端。
2. 在模块的 `themes/views.json` 和控制器 `manifest.views` 登记新变体。`calendar` 已登记 `month`（月历，无 `match`）；`files` 仍只有 `default` / `alternate`。
3. 构建对应前端控制器和视图，放到应用的 `ui/extensions/<id>/<variant>/`。无需修改 `framework/` 或 `scripts/build/Views.mjs`；这就是“新增第三视图”。
4. 启动经集成方重建的应用后，打开 **外观设置**：`Settings.vue` 从 `catalog` 渲染 `#select-<module>` 的所有选项，包括 `月历`。选择 `schedule-month` 后手动选择被记入偏好；给 `month` 写 `match: "night"` 前请先确认不会改变 P4 对现有两个夜间适配项的歧义处理。
5. 回退不变：候选资源缺失、样式/组件加载失败、契约不符或渲染异常时，`manager.ts` / `ViewHost.vue` 回退 `default`；默认也失败则保留原组合并显示告警（启动时显示安全默认）。失败不会清除已保存的手动选择。

信任边界没有变宽：视图是受信任的同源脚本，不是沙箱；模块视图只能使用公开绑定与主题变量。模块包（`.orderly-theme`）的 `base` 现在同样接受任意合规变体名，因此用户可以把模块主题指向手动视图；[ThemeStore.cs](../../framework/backend/appearance/ThemeStore.cs) 仍校验 `target`、`user-` id、摘要与批准流程。

## 3. 外部 / 工具提供的测试模块（无需内置 id）

工具可以按运行时扩展布局直接提供模块 `extensions/<id>/view.js`，没有内置白名单或框架改动。要让“只有默认视图”的模块也可用，最小文件集是：

| 文件（相对应用 `ui/`，或相对 `document.baseURI` 的 `./`） | 必需内容 |
| --- | --- |
| `extensions/<id>/view.js` | ES module，导出 `manifest`；可选导出 `bindings(context)`、`summary(context)`、`quick(model)`、`refresh(model)`、`canRelease(model)`，字段见 [Controller](../../framework/contracts/public/resource.ts) |
| `extensions/<id>/default/view.js` | ES module，默认导出 Vue 组件，具名导出 `contract = { source: "<id>", variant: "default", viewApi: 1 }`；`import ... from "vue"` 由宿主 import map 指向运行时 |
| `extensions/<id>/default/view.css` | 必须有可成功加载的样式 URL；没有样式就放一个空文件 |

宿主还会校验：后端功能项 `feature.id === manifest.id`、`feature.toolApi` 在 `manifest.tools` 的 `[最低, 最高]` 区间内、`manifest.viewApi === 1`、`manifest.operations` 每个操作都出现在 `feature.actions[].op`。工具创建的模块必须先由后端把它作为 legit 功能项暴露，宿主只加载运行时的 `extensions/<id>/view.js` 与所选变体的资源文件。

**只有一个默认视图时的 manifest**：推荐显式写 `"views": [{"variant":"default","title":"…"}]`；或沿用旧格式且不提供 `alternateTitle`。不要一边声明 `alternateTitle`（或额外 `views` 项）却只部署默认资源——目录会展示该变体，手动选中后加载失败并回退到默认。控制器也可用 `canRelease(model)` 告诉宿主自己的模型何时可释放；没有受控模型时回退到保守规则，见第 5 节。

外部扩展与内置模块享有同样的受信任级别，只能部署评审过的代码；不要从不可信包加载。工具侧不需要改 `Views.mjs` 或框架就能把资源放进 `extensions/`。`Views.mjs` 仅负责源码树中声明了 `themes/views.json` 的模块；外部模块只需要提供上述运行时文件。

## 4. 独立构建

所有命令在仓库根目录（`main/`）运行。构建产物不能直接用未合并的目录替换正在运行的应用；集成方在验收后合并到目标输出。下文的输出目录只是示例，可换成任意临时或正式输出目录。

```powershell
# 构建所有已发现的 <module>/<variant> 到 <out>/extensions/...；无需在脚本里登记 id
node scripts/build/Views.mjs <out>
# 只重建一个变体；未知过滤器会报错
node scripts/build/Views.mjs <out> schedule/month
```

每个视图产物为 `extensions/<id>/<variant>/view.js`（带 `export const contract` 来源/变体/API/版本声明，Vue 外置到 `/runtime.js`）和 `view.css`。构建器用模块清单自动发现源码路径，输出独立目录、独立缓存；`Part.ps1 -Module <id> -Part <variant>` 只构建该模块的匹配变体并把收据/产物放到部件输出目录。示例（均为独立构建，不编译整个应用）：

```powershell
. ./scripts/build/Environment.ps1
pwsh -File scripts/build/Part.ps1 -Module calendar -Part month
pwsh -File scripts/build/Part.ps1 -Module calendar -Part frontend
```

`-Part backend` 与 `-Part frontend` 仍分别执行后端/前端局部构建；新的 `-Part` 值不再是固定 ValidateSet，而是读取该模块的 `themes/views.json` 校验（未声明的名字会列出可用视图）。`-Module` 也不再写死 `calendar/files`：任意合规模块 id 只要存在 `modules/<id>/actions.json` 即可传入。`frontend`/`default` 仍会检查 `themes/modules`。前端控制器可由既有 Vite 模式构建（`schedule` / `files` 等）；若在受限 Windows 沙箱里 Vite 报 `spawn EPERM (net use)`，应在允许进程启动的普通 PowerShell 环境复跑。

## 5. `canReleaseViews()`：外观切换前的释放确认

`framework/frontend/src/appearance/manager.ts` 导出：

```ts
export function canReleaseViews(): boolean
```

`App.vue` 可以在确认切换/卸载前 `import { canReleaseViews } from './appearance/manager'` 并调用。它回答“**当前所有已挂载视图**是否没有未保存编辑且可以安全释放”，不是“当前外观是否可换”的策略判断。规则：

- `ViewHost.vue` 每次挂载计算 `model` 后通过 `trackView(check)` 登记一个检查函数，`onUnmounted` 注销；`keep-alive` 缓存期间仍算已挂载，所以编辑未保存时不能释放。
- 优先调用控制器的 `canRelease(model)`；返回值必须**严格等于** `true`。未提供该函数的模块走保守模型规则：只有完整匹配已知的内置绑定形状且处于空闲才通过——日程绑定 `editing === false && busy === false`（`edit/load` 为函数且含 `form`），文件绑定 `command === '' && busy === false`（`prepare/apply` 为函数且含 `rows`）；兼容 Vue `ref` 包装的布尔/字符串标志。未知模型、缺少字段、活动编辑、非空命令、异常或非布尔真值一律返回 `false`。
- 没有已挂载视图且没有挂起的外观提交时返回 `true`；外观 `pending` 提交中返回 `false`；任一 guard 抛错返回 `false`。`release()` 清空挂载登记（应用真正卸载时）。
- 该函数是同步快照。调用后到真正释放之间若用户还能继续编辑，调用方须自行禁止输入或再次确认；它不会替你保存草稿、替代 `model.load` 或允许强行丢弃未保存内容。

`resolve.ts` 同时导出可单测的 `canReleaseModel` 与 `releaseAll`。新增控制器若模型不属于上述已知形状，应导出自己的 `canRelease(model)`（或 `Controller.canRelease`），只在实际满足“无草稿、无进行中操作、无未提交删除”时返回 `true`。

## 6. 复测说明

在 `main/` 下、PowerShell 7.4+ 与 Node 24 环境执行（先 `. ./scripts/build/Environment.ps1` 可找到仓库内 dotnet；仅运行前端策略不需要 dotnet）：

```powershell
node tests/appearance/policy.mjs
node node_modules/vue-tsc/bin/vue-tsc.js --noEmit -p modules/calendar/frontend
node node_modules/vue-tsc/bin/vue-tsc.js --noEmit -p modules/files/frontend
node node_modules/vue-tsc/bin/vue-tsc.js --noEmit -p themes/modules
node scripts/build/Views.mjs .dev/tests/<独立目录>/ui
node scripts/build/Views.mjs .dev/tests/<独立目录>/ui schedule/month
```

`policy.mjs` 覆盖：旧 `default/alternate` 归一化、任意变体清单与非法清单拒绝、P4 锁定/记忆/多候选/回退与任意 `schedule/<variant>` 选择、保守释放规则（含 ref 标志、未知模型、异常）以及模块清单到构建器发现的对应关系（`schedule` 为 `default/alternate/month`，且 `month` 不带 `match`）。构建验证应确认 `ui/extensions/schedule/month/view.js`、`view.css` 存在，bundle 中 `contract.variant === "month"`，CSS 非空；`ui/extensions/files/alternate/`、`ui/extensions/schedule/alternate/` 仍产出。

隔离架构回归：`pwsh -File tests/architecture/ModuleOnly.ps1` 会在 `.dev/tests/module-<guid>/` 复制 calendar/files 的完整 `themes/`、`actions.json`、`themes/modules`、公共契约与 `Views.mjs`，用模块自身清单构建，不依赖其他模块源码；它还会断言 `extensions/schedule/month/view.js` 的变体契约。该脚本包含既有 .NET 隔离后端还原/构建与 pnpm 安装步骤，耗时较长；受限环境若无法联网或沙箱阻止 Vite 子进程，应记录失败位置并在普通 PowerShell 环境重跑，不要用完整应用构建替代它。`tests/architecture/Check.ps1` 检查源码边界、旧清单和 Markdown 本地链接，也应复跑。

已有完整桌面场景 `tests/appearance/Test.ps1` 继续验证 P4 的 100 次切换、草稿保留、焦点、手动覆盖持久化、矩阵与安全模式，但其默认针对 `output/app`，**P5.3 的新构建必须由集成方重新组装/发布后**再对新的 App 运行；也可用 `-App <新路径>` 指向独立验收产物。本轮受任务边界约束没有重建或覆盖 `output/app`、`output/release`。手工验收：在外观设置给日程选“月历”，确认出现月历网格、可切换月份/筛选/打开编辑表单并保存，保存后关闭表单；编辑表单打开或保存中调用释放判断应为 `false`，关闭且载入完成后为 `true`；切回列表/时间轴后 `schedule-alternate` 仍按 P4 自动匹配。

## 7. 已知边界与剩余风险

- 月历是第三个独立 Vue 组件，但它复用公开的日程绑定；首次载入全部日期、保存后重载全部日期的交互尚未在本任务的浏览器端到端环境中实测（完整桌面场景要等集成方重建）。请在合并前人工走查键盘导航、筛选、新建/编辑/删除和 200% 缩放。
- 月历刻意不设置 `match`；若未来给它设置自动匹配，可能让 `night` 出现多个候选，这是清单作者的配置决策，应在主题回归中验证。
- `canReleaseViews` 只认识通过 `ViewHost` 挂载并登记的视图；不挂载的模块摘要卡或未来自定义宿主窗口需要各自沿用同一 guard 约定。
- 控制器清单、外部 `extensions/<id>/…` 与用户主题包均来自受信任输入；不提供对恶意同源脚本的隔离。运行时动态模块仍要求后端暴露对应合法性已审核的功能项。
- `ThemeStore.cs` 只改了允许的视图 id 正则；任务禁止全库 .NET 编译，本轮未单编该库，合并时由集成方在正常后端构建/测试中复核。
