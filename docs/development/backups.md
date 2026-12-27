# 本机工作区备份、还原与迁移保护（P5.7）

本文说明 `framework/backend/workspace/Backup.cs` 与 `Store.cs` 提供的本机工作区数据库保护能力、接口调用约定和安全边界。实现不依赖业务模块，不修改旧版目录或真实资料。

## 保护范围与明确边界

**只保护本机工作区数据库 `workspace.db` 中归序自己保存的逻辑记录，不备份也不还原任何实际文件。**

- 不包含：用户授权目录里的文件与目录树、`.orderly-recovery` 恢复区、`packages/`、主题/模块的已安装文件及程序集、下载或解压后的归档、`features/`、日志、配置和 `origin.key` 本身。
- 还原只替换 `workspace.db`。包目录、恢复区、授权根目录等实际文件原样留在磁盘上；还原后的数据库不保证能继续使用这些文件。**文件恢复区（`.orderly-recovery`）、包目录和用户文件必须另行备份**，并保持与数据库备份大致同一时点的配套版本。
- 备份文件是经过完整性认证的存档，**不是加密文件**：其中的 SQLite 数据以明文保存，可能含历史、日程、布局、外观偏好等私人内容（创建备份时的快照也可能包含当时的接入记录）。应放在受保护的本地位置，不提交、不公开分享。
- 仅面向本机当前用户资料目录；不防止能读写该资料目录的本机恶意程序篡改数据库、密钥和备份。它防范的是损坏、截断、意外替换、误选其他资料目录的备份，以及还原旧库后旧权限“复活”。

## 磁盘布局

```
<home>/
  workspace.db                          SQLite 工作区数据库（P4 起沿用，winsqlite3）
  writer.lock                           工作区持有期间独占打开；还原也会独占取得
  backups/
    origin.key                          每个资料目录首次备份时生成的随机 256 位密钥（64 位十六进制）
    workspace-<UTC>-manual-<id>.orderly-backup       Workspace.Backup()
    workspace-<UTC>-auto-<id>.orderly-backup         Store.Backup()（迁移前自动保护）
    workspace-<UTC>-pre-restore-<id>.orderly-backup  还原前自动保留的上一版本
    raw-<UTC>-<id>/                     上一版本已损坏时按字节保留的原始文件（含当时的 -wal/-shm/-journal）
```

备份文件不会自动清理或轮转；需要时由使用者/界面自行按保留策略删除旧文件。删除 `backups/origin.key` 后旧备份无法通过还原校验；下次备份会生成新密钥，旧备份随之失效。换机或迁移资料目录时，若希望继续使用旧备份，必须把 `origin.key` 与备份一起带到新目录的 `backups/`；只带备份文件会被安全拒绝。

## 接口契约

### `public string Workspace.Backup()`

- 由持有打开的 `Workspace` 的界面层调用。在 `gate` 内执行，确保没有业务写入/事务在进行；对打开中的 SQLite 连接用 `VACUUM INTO` 取得一致快照（包含已提交、尚在 WAL 中的变更，不包含未提交事务）。
- 成功返回新备份文件的绝对路径；失败抛异常，不返回半成品路径。
- 首次调用会创建 `backups/origin.key`。仅新建文件，不覆盖已有密钥。
- 任何正式备份在发布前都必须通过数据库完整性校验；若当前库已损坏导致快照校验失败，调用会抛 `InvalidDataException`，不会生成看似成功的坏备份，也不改动原数据库。

### `internal string Store.Backup()`

- 给迁移接线用：`Records`/`Workspace.Migrate` 在发生**任何实际结构或数据变更之前**调用，保存一份 `kind = "auto"` 的一致备份并返回路径。文件名含 `-auto-`，可与手动备份区分。
- 必须在工作区已打开且当前不在 `Transaction` 内时调用；它使用该 `Store` 已持有的 SQLite 连接生成快照，不会与 `Workspace` 的 `gate` 互相等待。若在事务中调用会抛 `InvalidOperationException`，因为未提交状态不应进入“迁移前版本”。
- 备份只保护数据库。迁移若涉及实际文件（包、主题、归档等），迁移逻辑必须另行按自身边界处理文件，不属于本接口能力。

### `public static string Workspace.RestoreBackup(string home, string backupFile)`

- **调用前必须关闭并释放该资料目录的 `Workspace`/`Store`（含界面中的持有者）。** 方法自身会对 `<home>/writer.lock` 取得独占句柄并全程持有，因此仍被本进程或其他进程打开时会被拒绝（`IOException`），不会尝试热替换。调用方不得在仍持有 `Workspace` 的同一把 `gate` 内等待此方法：那是调用方的锁顺序错误，本方法不会解锁别人的对象。
- 返回本次自动保留的“还原前版本”路径：当前数据库健康时为签名备份文件；当前数据库已损坏、无法生成有效签名备份时为 `backups/raw-…/` 目录。若还原前没有 `workspace.db`（全新目录），返回空字符串 `""`。
- 成功时替换后的 `workspace.db` 已解除对旧 `-wal`/`-shm`/`-journal` 的依赖；工作区下次正常打开即可。调用方重新打开 `Workspace` 后会执行既有的启动逻辑（如 pending 过期处理），这属于正常使用，不是还原继续执行旧操作。
- 参数、来源、格式或数据校验失败时抛 `InvalidDataException`/`IOException` 等；原始 `workspace.db` 与旁路文件保持原样。还原前版本没有自动清理能力，需用户自行管理。

## 备份文件格式（版本 1）

一个自包含的二进制文件：

```
ASCII "ORDERLY-WORKSPACE-BACKUP/1\n"        27 字节魔数
小端 int32                                  头部 JSON 长度（1..8192）
UTF-8 JSON 头（camelCase）                   format, kind, createdAt, schemaVersion, origin, length, sha256
SQLite 单文件快照                             length 字节，来自 VACUUM INTO
HMAC-SHA256 标签（32 字节）                  对以上全部字节计算
```

- `format = 1`、`schemaVersion = 1` 与当前 `Store` 用户版本一致；`sha256` 为快照负载的 SHA-256 十六进制值；`origin = HEX(SHA256(origin.key))` 的前 16 字节，用来在验签前明确标记来源资料目录。
- 标签密钥是本目录 `backups/origin.key` 的随机 256 位值。还原只读取已存在的密钥，**绝不创建或替换密钥**；没有密钥、密钥损坏、`origin` 不符、魔数不符、长度/尾部数据异常、SHA-256 或 HMAC 不符一律拒绝。
- 这是按资料目录来源的认证，不是按路径认证：由同一资料目录签发、被复制到 U 盘或其他文件夹的备份文件，只要本目录密钥仍在，就会正常验证并还原；这支持“把本机备份拷出去再拿回来”。另一个资料目录签发的备份即使被复制进本目录 `backups/` 也会被拒绝，只有同时复制了对方的 `origin.key`（等价于主动迁移该资料目录身份）才可能通过，请勿把不同人的密钥混放。
- 负载上限 1 GiB；格式版本独立于 SQLite `user_version`，未来升级需要提供显式兼容或迁移，不会静默接受未知结构。

## 备份流程与失败语义

1. 在 `backups/` 下建立唯一的点开头临时文件（`.<id>.snapshot.tmp`）。
2. `VACUUM INTO` 生成一致的单文件快照（在 `Workspace.Backup()` 的 gate 内；`Store.Backup()` 在迁移写入前）。
3. 只读打开快照：`PRAGMA integrity_check` 必须唯一返回 `ok`，`user_version` 必须为 1，`sqlite_master` 只能有 `entries(scope,id,body)` 一张业务表；任何 SQLite 错误或结构异常统一转为 `InvalidDataException`。
4. 读取快照计算 SHA-256，写临时信封，`Flush(true)` 后用不覆盖的原子重命名发布为正式 `.orderly-backup`。
5. `finally` 删除快照临时文件；信封写入/重命名失败时删除信封临时文件。正式文件只会完整出现或不存在，已有备份不会被覆盖。磁盘不足等 IO 失败可能在 `backups/` 留下点开头临时文件或半成品，但它们不匹配正式文件名扩展/命名约定，也不会替换旧正式备份；下次同名清理不在本实现责任内。

## 还原流程（单次、先验证后触碰原库）

1. 规范化并验证 `home`、`backupFile`；`home` 必须存在。对 `home/writer.lock` 独占打开（`OpenOrCreate`，`FileShare.None`），拿不到直接 `IOException`。
2. 读取 `home/backups/origin.key`（不存在即拒绝）。创建 `home/.<id>.restore.tmp` 暂存文件：流式读取并同时校验长度必须精确、头部合法、`origin`、`format/schemaVersion/kind`、SHA-256、HMAC-SHA256；不把整个文件读入内存，负载上限 1 GiB。
3. 只读校验暂存快照的完整性、版本、唯一表和列清单；任何 SQLite 异常（包括“不是数据库”）统一转为 `InvalidDataException`。
4. 在暂存快照上做单事务净化（见下节），提交后重新做一次结构完整性校验。**到这一步为止只写暂存文件和内存/只读校验，未触碰原数据库。**
5. 保留还原前版本：对现有 `workspace.db` 用 `VACUUM INTO` 生成快照，校验后写成 `pre-restore` 签名信封；若当前库已损坏（SQLite 错误或校验失败），改为把现有 `workspace.db` 及其当时存在的 `-wal/-shm/-journal` 逐字节复制到 `backups/raw-…/` 目录。全新目录没有旧库则跳过并最终返回 `""`。若保留本身失败（例如磁盘不足），还原中止，原库原样保留。
6. 替换：把存在的 `-wal/-shm/-journal` 移开为同目录临时名，再将已验证暂存文件原子移动到 `workspace.db`（同一资料目录内）。若移动数据库失败，尽力把旁路文件移回原处并抛出；成功后清理移开的旧旁路文件和暂存文件。最终 `finally` 删除暂存文件。

失败/磁盘不足时：步骤 2–4 的任何异常都不会触碰原始 `workspace.db`；步骤 5 失败会留下原始数据库不变（可能留下未发布的临时文件或半截 `raw-…` 目录，需人工清理）；步骤 6 是短窗口，如果进程在此窗口被强制终止（而非普通异常），旁路文件可能暂时以点开头临时名留在资料目录，此时不要直接启动归序反复尝试写入，先用 `raw-…`/`pre-restore` 备份人工核对恢复。该流程没有跨进程日志或掉电原子保证，属于“常规失败不损原库”，不是断电级事务文件系统。

## 还原时保留、净化与不自动恢复的内容

净化在**暂存副本**上完成，只影响即将落盘的还原结果，不改动备份原文件，也不改磁盘上的实际文件。

| 数据 | 还原后 |
| --- | --- |
| `access`（授权根、目录身份、工具权限等） | 整个 scope 删除，必须由用户重新授权/确认 |
| `packages`、`archives`（已安装包与归档信任/来源） | 整个 scope 删除，不沿用旧安装信任 |
| `appearance:installed`（已安装主题/模块记录） | 整个 scope 删除，不自动启用旧可安装内容 |
| `appearance` 其他偏好、`layouts`、日程等业务记录 | 按备份恢复 |
| `history` 已完成（`State = "done"` 等非在途状态） | 按备份保留，供查看 |
| `plans`（快照）中已完成操作对应的记录 | 保留，供已有撤销/历史界面使用 |
| `history` 中 `State` 为 `pending` / `executing` / `uncertain` 的在途操作 | 标记为 `expired`；同时删除对应的 `plans` 与 `progress`，不自动重放、不自动撤销或改写实际文件 |
| `migration:<id>:<version>` 迁移前的旧数据快照 | 作为普通数据保留，供既有迁移/回滚逻辑使用，不恢复旧凭据 |
| `external-writes`（外部写入幂等凭据） | 保留（非权限记录），用于去重 |

在途历史被改成 `expired` 是本实现的安全选择：若保留 `executing/uncertain` 且缺失 `progress/plans`，现有启动逻辑无法取得真实文件证据，可能把操作直接记为 `rolledBack`；`expired` 使其既不被继续执行也不被误报为已回滚。**还原后的历史状态只说明自动恢复被阻止，不代表文件已经回到某个一致时点。** 用户应依据另行保留的文件恢复区/包备份手动核对受影响文件，必要时重新授权目录并重新发起操作。旧版 `appearance:installed` 等实际安装目录不随数据库还原而删除；它们只是不再被数据库信任，残留文件由用户在界面清理或另行处理。

## 验证与复测

- 产品代码只在 `framework/backend/workspace/Backup.cs`（新增）和 `Store.cs`（增加 `EnsureProvider`、`Backup`、`SnapshotTo`）中实现；不修改 `Workspace.cs`、`Records.cs`、`Packages.cs` 或其他脚本、`old/`、`output/`。
- 回归测试位于 `tests/backup/`，项目以 `AssemblyName=WorkspaceTests` 引用 `framework/backend/Runtime.csproj`（访问 `internal Store.Backup()`）。请在主任务集成并允许构建后端时运行：

```powershell
. ./scripts/build/Environment.ps1
dotnet run --project tests/backup/BackupTests.csproj -c Release
```

- 子任务限时内未编译完整应用；已用 `.dev/tests/backup-p57/` 独立项目复制真实 `Store.cs`/`Backup.cs`、加最小 `Workspace` 测试替身（仅持有 `gate` 和 `Store`）构建并运行同一份 `tests/backup/Program.cs`。覆盖：手动备份、打开状态下迁移备份、WAL 中已提交数据进入还原前版本、非法/截断/位翻转/尾部追加/头部篡改/外部资料目录/缺密钥/写锁占用/签名正确但数据库损坏/多余 schema 对象等拒绝路径与原库哈希不变、全新目录需自带密钥、损坏前一版本按字节保留、还原后权限类 scope 清空及在途操作标记 `expired`、实际文件字节不变、临时文件清理。当前全部通过；迁移另由工作区测试覆盖，未自动点击真实用户资料的还原确认。

## 未验证风险与后续注意

- 未在真实磁盘写满、掉电或进程被杀场景实测；失败处理和临时文件路径以代码审查与常规异常路径测试为准。
- 未覆盖多进程并发备份/还原竞争（依赖 `writer.lock` 的独占语义）和其他进程绕过归序直接写 `workspace.db` 的情况。
- 未加密备份内容；`origin.key` 只用于完整性和来源认证。丢失密钥=旧备份不可还原，密钥泄露=同机攻击者可伪造备份（但仍不能借此恢复旧权限，因为净化在还原落盘前执行）。
- Records.Migrate 在实际写变更前调用 store.Backup()。系统设置提供「创建备份」和「选择备份并还原」。还原先退出工作区，清除包括内置后端替换在内的执行授权。实际文件与回收区需要单独备份。
