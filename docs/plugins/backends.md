# 内置后端开发与 P4 迁移

## 选择扩展方式

外部 MCP 服务仍使用其自身语言和标准工具目录。受限内容包仍走扩展安装。只有维护者需要替换随附功能的本机执行逻辑时，才使用可信后端入口。此通道不会自动发现、下载或启动未批准的候选包。

## 独立构建和安装

在仓库根目录运行以下命令。输出目录默认是 output/backends，同名输出应另选版本。

```powershell
pwsh -File scripts/build/Backend.ps1 -Module calendar -Version 5.1.0 -Publisher Local
pwsh -File scripts/build/Backend.ps1 -Module files -Version 5.1.0 -Publisher Local
```

1. 在可信设备上记录生成的 SHA-256，另行传递给使用者。确认包和运行版本来自同一份动作契约。
2. 打开「扩展安装」，在对应的随附后端旁选择「导入可信后端」。对照本地路径、来源、版本、包摘要和 DLL 摘要。发布者名称由清单自述，未签名。任何一项不确定都应取消。即便再次导入同一包也需要本人确认。
3. 切换成功后重新检查授权，按需要重新生成预览。已经编辑的页面不会重载。若要返回随附版，在同一处选择「恢复随附版本」。上次成功选择会保留，重启后首次执行时再启动。启动参数 `--safe-mode` 暂时跳过导入后端。发现缓存缺失或摘要不符会移除选择并提示回退。
4. 本机执行器具有当前用户权限。离线开关约束归序提供的联网功能，无法限制自行联网的本机程序。不要将未审查的程序集作为受限插件导入。

## 契约和版本

文件扩展名为 `.orderly-backend`，ZIP 内恰有 backend.json 与 policy.dll。清单字段为 apiVersion、id、publisher、version、contract、dataVersion、sha256。当前 API 为 1。contract 为随附 features 下对应 JSON 原始字节的 SHA-256，sha256 为 DLL 字节的 SHA-256，均为大写十六进制。改动换行也会改变契约。包中不允许携带角色声明、依赖目录、界面或迁移脚本。需要共享依赖更新时使用整包升级。

[公开策略接口](../../framework/contracts/public/resources/Policy.cs)要求唯一具体实现。记录策略返回记录、列表或 RecordProposal，文件策略返回 FileIntent 或过滤后的 FileItem。不得在构造、探针及业务提案中产生副作用。空输入的 list 必须成功返回空列表。重复文件先按条件选出候选，宿主只为本次枚举内的普通文件计算摘要，再交回策略分组。

宿主与 [Worker](../../framework/worker/Program.cs) 使用标准 MCP 初始化、tools/list 和 tools/call。内层工具名是动作名，参数含 args 及宿主准备的 rows、fields 或 hashes，结果由 structuredContent.result 返回。内层参数包含私有数据，只用于宿主管理的进程，不对模型或第三方客户端开放。外层工具仍按来源和动作注册，使用者无法自行传入记录快照。

## 从 P4 升级

保留资料目录。历史、撤销、动作 API 1、模型适配、主题 API 1 和旧版双视图声明继续使用。旧进程内策略交付方式停止使用，自制替换请按上文重新打包。扩展只依赖公开接口，没有单独 SDK。新视图可声明任意数量的变体和可释放检查，参看[视图扩展](views.md)。安装器及 ZIP 的升级与过渡包见[交付说明](../development/release.md)。

数据库需要结构调整时，先[备份](../development/backups.md)并结束进行中的操作。热替换不会调整数据库。破坏性迁移需要另行安排维护窗口和恢复方案，当前版本会拒绝执行。
