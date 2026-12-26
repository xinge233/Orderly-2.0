# P2 · Windows 本地验收

[体验步骤](../../roadmap/p2.md) · [决策记录](../../decisions/0011.md) · [脱敏输出](verification.txt) · [测试程序](../../../tests/workspace/Program.cs)

![归序真实日程入口](schedule.png)

## 可复测行为

- 55 条工作区断言输出含 1 条真实云端测试。其余使用合成日程、临时目录、测试包和本机服务。预览无副作用，拒绝、重复提交、越权、修改后确认、撤权、冲突与撤销均有覆盖。低风险界面授权不会使模型直接提交。
- 文件验证包括目录联接、硬链接、越界、同名覆盖与备份恢复、批量移动与撤销、中断补偿、外部冲突保留、恢复后重新开放写入。子进程在完成首个移动、保存进度前以 73 退出。重开原资料目录后检查原文件及过期预览。
- 安装测试静态拒绝越界、大小写重复及夹带程序的受限包。拒绝可信原生授权后没有注册记录。以基础工具生成有效包，注入服务名不匹配的候选后原工具仍能计算 17 + 25。再次热替换后代次变化，卸载后路由消失。
- 真实 DeepSeek 请求只提供虚构日期、工具定义和测试文本。验证转换后产生本机待确认记录，随即取消。不会在持续集成中调用计费接口。未保存密钥、原始响应或账单。
- 原有 P1 集成、MCP 协议、框架独立启动、模块独立编译和桌面检查继续执行。桌面与解压后的便携包各通过 [31 步场景](../../../tests/desktop/calendar.json)。自动化覆盖页面、表单开合与导航。原生授权弹窗的人工点击未自动化，核心以注入同意与拒绝回调验证。

## 复测

从仓库根运行。默认离线业务测试仍需要下载构建依赖。

```powershell
pwsh -File tests/architecture/Check.ps1
pwsh -File tests/architecture/FrameworkOnly.ps1
pwsh -File tests/architecture/ModuleOnly.ps1
pwsh -File scripts/build/Build.ps1 -Portable -Test -Rounds 4
pwsh -File scripts/test/Portable.ps1
```

可选真实请求需要 DEEPSEEK_API_KEY，会产生费用。

```powershell
. ./scripts/build/Environment.ps1
dotnet run --project tests/workspace -- output/app --live
```

## 尚未证明

没有模拟物理断电、磁盘写满、恶意并发替换路径、跨所有 Windows 文件系统的一致性或恶意原生程序隔离。当前只能保证测试覆盖的补偿路径。原生插件无系统沙箱，重要资料仍应另行备份。
