# 发行、安装与更新（P5.7）

本文描述 `scripts/release/` 的打包、安装与更新契约。构建入口仍为先执行 `scripts/build/Build.ps1 -Portable` 等原有调用；以下脚本的原有调用方式保持不变。

## 版本与命名

- 语义版本与应用版本独立于构建号。当前 `ReleaseFeed.Version`、`Package.ps1 -Version` 默认值均为 `2.0.0-alpha.5`，写入包根 `version.txt`；`release/CompileSetup.ps1 -Target` 的安装程序清单版本与之对应。
- 构建号是独立的 UTC 时间戳 `yyyyMMdd-HHmmss`，`build.txt` 仍为 **14 位数字** `yyyyMMddHHmmss`（安装指针 `active` 同值）。界面与旧客户端读取它不需要改动。
- 新发行包：`Orderly-<semver>-win-x64-<yyyyMMdd>-<HHmmss>.zip`，ZIP 根目录为同名目录（不含 `.zip`）；安装程序 `Orderly-<semver>-win-x64-<stamp>-Setup.exe`。例如 `Orderly-2.0.0-alpha.5-win-x64-20261227-120000.zip` / `Orderly-2.0.0-alpha.5-win-x64-20261227-120000-Setup.exe`。新文件名不再含 `P4`。
- 升级优先级先比较 SemVer 2.0（预发布标识 `alpha < beta < rc < 正式版`，构建元数据 `+...` 不参与优先级比较），版本相同时再比较独立 UTC 构建号且必须严格更新；同版本同构建、旧构建或更低语义版本均视为重复/降级而拒绝。新更新源还忽略与本应用版本优先级相同但版本文本不同（如附带构建元数据）的资产，避免把无法安全排序的包当作本应用版本。安装器对缺少 `version.txt` 的 P4 已装版本按低于 `2.0.0-alpha.5` 处理。

## P4 已发布实例的过渡

- P4 只认识 `Orderly-2.0-P4-win-x64-<stamp>.zip` 文件名与同名根目录，且要求旧清单、旧文件预算。`Package.ps1` 因此在普通新包之外，用**完全相同的内容**（仅根目录名不同）再生成 `Orderly-2.0-P4-win-x64-<stamp>.zip` 过渡包和对应 `.sha256`。过渡包保留旧 `Orderly.Launcher.exe`、`Orderly.Manager.exe` 路径与 `v<14位构建号>/` 布局，同时包含新的 `version.txt` 与 `workers/`，旧安装器按原规则即可安装。
- 已经在 P4 上的实例：在发行页选择该 P4 命名 ZIP 手动更新一次。P4 安装器替换运行文件后，新版本以新格式运行；此后新更新源只发布/选择 `Orderly-<semver>-...` 包，不再把 P4 命名包当作更新候选。
- P4 新安装器/旧更新客户端不能理解新命名；不要把它们指向过渡包做新安装。过渡包仅用于已发布 P4 实例的一次性升级。新安装器同时接受新格式，以及带有效 `version.txt`（≥ 最低版本）的旧命名过渡包；没有 `version.txt` 的纯 P4 旧包会被新安装器拒绝，避免把旧版本重新装回。
- 过渡包须满足 P4 的 4096 项、512 MiB 未压缩、ASCII 路径段预算；超过时 `Package.ps1` 明确报错，不生成不能安装的过渡包。根 `build.txt` 依旧是 14 位 UTC 数字，故 UI 与 P4 可读。

## 发布包内容

`Package.ps1` 显式维护包含清单：`Orderly.exe`、`Orderly.Manager.exe`、`Orderly.McpBridge.exe`、`Orderly.dll` 等根级运行文件、`build.txt`、`version.txt`、`builtin.json`、`builtins/`、**完整 `features/` 目录（含依赖与资源）**、`runtime/`、`ui/`、`modules/`、`notices/`、`workers/` 以及 `runtimes/`。

- 新 app 会在 `output/app/workers/` 生成后端工作进程及其依赖；该目录现在整体进入 ZIP。打包器检查 `workers/` 内至少有一个构建产物且必需入口文件齐全，缺失时明确报错，而不是生成残缺安装包。（测试用合成包只验证清单包含语义，不验证真实后端进程能否启动。）
- `workers/` 下的 `profile/`、`diagnostics/`、`webview/` 运行数据不打包；非 `features/` 下的 `.pdb/.log` 与任何 `.dev` 不打包；`features/` 全目录原样保留。
- 发行输出目录保留已有文件，不覆盖同名发行物；重复构建同一构建号会报错。`-Build`/`-App`/`-Release`/`-Version` 可选，省略时与原入口一致（`output/app`、`output/release`、当前 UTC 秒）。

## 安装器与更新器

- `scripts/release/setup/Installation.cs`：保留 `Installation(string root)`、`Apply(Stream,string digest)`、`Remove()`、`Active`、`ProgramPath`、`Inspect`/`InspectVersion`/`Digest` 等接口；`CompileSetup.ps1 -Target <exe>` 与 `-Payload <zip>`、`-Fixture` 调用不变。安装前对 ZIP 校验摘要、路径/大小/重复大小写、根目录约定、清单与关键文件；通过后在带标记的同级临时目录解包、验证，再一次性改名。`FIXTURE` 构建（测试同编）不含注册表操作，快捷方式写为根目录 `test.lnk`。
- 更新目录布局保持 `active` 指针文件、`v<构建号>/`、根 `Orderly.Launcher.exe`。**每次成功更新都会从新版本的 `Orderly.Manager.exe` 刷新根启动器**（先备份，失败回滚），解决 P4 只首次复制导致的维护程序陈旧；更新后注册表 `DisplayVersion` 刷新为语义版本。
- 提交前任一失败/占用都会回滚：恢复根启动器、删除新版本目录与本次指向临时文件、撤销新注册快捷方式，旧 `active` 与旧程序保持可用。提交是最后一步指针替换；**提交后的清理失败不回滚已成功更新**。
- 恢复与重试：开始新操作时只清理 `Root` 下严格符合 `.orderly-tmp-{stage|probe|pointer|launcher|backup}-<32位小写hex>` 的归序临时文件；首次安装若上次在提交前中断，仅删除带归序清单头的残留版本目录及**指向本安装的**旧快捷方式（外部程序快捷方式保留并拒绝安装，不覆盖）。升级遇到上次硬中断留下的同名新版本目录时，只有通过归序管理标记（`# orderly-managed <id>` 清单头 + 与目录名一致的 `build.txt` + 清单完整校验）才删除重做，否则拒绝以免覆盖用户文件。
- 卸载：仅删除 `active` 指向布局中由归序清单列出的版本内文件、清单文件、启动器、指针与归序自己的快捷方式，保留安装目录中的用户文件和安装目录外的用户资料（数据目录）。卸载先把自身复制到 `%TEMP%` 的归序标记临时程序再运行，解除运行中启动器占用。
- 过期清理：`CleanupOrphans()` 在每次操作开始时移除上述严格命名的临时条目；`CleanupExpired()` 仅删除 `Root` 中明确标记且超过 24 小时的过期临时条目，以及 `%TEMP%` 下归序自己命名的过时下载包/启动器副本（`Orderly-<32hex>.zip`、`Orderly-tmp-package-<32hex>.zip`、`Orderly-tmp-launcher-<32hex>.exe`）且同样超过 24 小时。普通用户文件、名称相似的文件、他人的 ZIP 一律不动。正常成功更新结束时移除带归序清单头的旧自管版本目录；P4 旧版本目录没有这种标记，出于保护用户文件会原样保留（可在确认无用户文件后手动删除），它不阻碍新格式更新。测试需确保临时目录下的同名真实文件均属测试自建虚构数据。

## 新更新源（C# 接口）

`ReleaseFeed(HttpClient)`、`CheckAsync(string build, CancellationToken)`、`ReleaseAsset(string Build,string Name,Uri Url,long Size,string Digest)`、`DownloadAsync` 与 `Limit` 接口保持。`CheckAsync` 只解析新格式文件名，提取语义版本和独立构建号并与 `ReleaseFeed.Version` 比较：忽略 P4 命名与无效命名；跳过低于当前语义版本或同版本不晚于当前构建的资产；更高的语义版本即使构建时间较早也优先（按 SemVer，随后版本号内按构建号取最大）；仍要求正式发布（非 draft/prerelease）、可信 GitHub 下载地址、大小上限、`sha256:<64hex>` 校验值。下载仍逐块校验大小与 SHA-256 并拒绝站外重定向。`tests/workspace/ReleaseCases.cs` 覆盖这些规则。

## 验证

- `pwsh -File scripts/test/Portable.ps1` 解压最新正式命名的便携包，检查执行器、视图、运行时、诊断泄漏和许可证，移除系统 .NET 路径后执行桌面冒烟测试。
- `pwsh -File tests/delivery/Test.ps1` 对安装器、过渡 ZIP 和安装副本执行升级、回退及故障测试。默认优先使用本地真实 P4 旧包，可传入 -P4Zip 指定。干净检出没有旧包时会明确报告并生成旧版布局。-Synthetic 用于构造小型测试包。
- 运行构建测试会以模拟 HTTP 响应检查新旧版资产选择、降级、摘要、重定向和限流。真实测试范围见 [P5 记录](../testing/p5/README.md)。
