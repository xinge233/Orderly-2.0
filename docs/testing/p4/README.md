# P4 验收与复测

[安装和使用](../../roadmap/p4.md) · [架构决策](../../decisions/0013.md) · [运行摘要与 SHA-256](verification.txt) · [诊断样本](support.json)

本机 Windows x64。记录来自临时资料、虚构文件和独立测试进程。没有使用个人工作数据、在线模型或真实发布令牌。安装版与 ZIP 使用同一批次的应用文件。安装器 100,619,776 字节，ZIP 100,601,800 字节。

| [系统设置](settings.png) | [离线助手](local.png) |
| --- | --- |
| ![设置页](settings.png) | ![本机查询](local.png) |

## 验证结果

- [交付测试](../../../tests/delivery/Fixture.cs)读取本次 Setup.exe 内嵌资源，核对与 ZIP 的 SHA-256 一致。安装核心实际解压、生成临时快捷方式并启动带测试资料的桌面程序。拒绝不递增版本、越界路径、大小写冲突、摘要错误和损坏的内置清单。候选启动失败仍保留原版本指针。用同一应用重新打包并递增构建号，验证切换、卸载、测试资料和无关文件保留。
- [更新源测试](../../../tests/workspace/ReleaseCases.cs)以模拟的 GitHub 响应检验版本选择、预发行、跳转、下载大小、摘要、限流和空发行列表。实机匿名请求返回 403，剩余额度为零。没有公开上传或下载实际新版。完整互联网升级、签名以及跨数据格式升级未验证。
- [离线规则](../../../tests/assistant/rules.mjs) 60 条通过。另在 [WebView2 场景](../../../tests/delivery/Desktop.ps1)中跑通 6 步设置、跨重启 14 步本机操作。检查离线状态下隐藏云端入口及禁用在线更新，断言本地查询的实际标题与文件名、新建预览、放弃和页面跳转。诊断样本按字段白名单和合成敏感字符串检查。未做全系统断网抓包。
- [原生快捷面板](../../../tests/entry/Program.cs)链接正式入口代码，实际创建 WPF 悬浮球、菜单和通知区域图标。验证默认关闭、单独启用、组合启用、助手按钮回调、锁屏与解锁处理函数、驻留与显式退出，共 9 项。下图由 WPF 控件直接渲染。未模拟物理拖拽、真实锁屏、混合 DPI 多屏或系统注销。
- [MCP 进程测试](../../../tests/integration/Program.cs)通过独立桥程序与虚构工作区验证请求标识、拒绝、超时、迟到批准、撤权、断开、重复和并发请求、撤销及重启后的持久回执。普通审批不能接管外部待审请求。使用模拟批准回调，未自动点击用户桌面上的审批按钮。不要依赖客户端取消通知单独阻止已发送的写入。拒绝本机确认或撤销连接，并核对操作记录。
- 独立框架、业务模块、主题预览、构建目录和解压目录的桌面测试、工作区恢复、MCP 热替换、100 次外观切换、8 组搭配以及 4 类故障注入均已通过。

![桌面快捷面板](entry.png)

## 边界与复测

安装测试编译同一安装核心，使用临时目录替换真实安装位置和快捷方式，跳过真实用户注册表登记。没有在个人系统安装或卸载应用。未测试安装中途断电、磁盘写满和防病毒软件占用。安全模式与故障回退不能替代资料备份。安装器使用 Windows .NET Framework 的传统路径处理，请避免将工程或安装目录嵌套过深。

在仓库根目录通过 PowerShell 7.4+ 执行。环境准备见[项目入口](../../../README.md)。不同构建的文件名与摘要可能不同。

```powershell
pwsh -File tests/architecture/Check.ps1
pwsh -File tests/architecture/FrameworkOnly.ps1
pwsh -File tests/architecture/ModuleOnly.ps1
pwsh -File scripts/build/Build.ps1 -Portable -Test
pwsh -File scripts/test/Portable.ps1
pwsh -File tests/delivery/Desktop.ps1
pwsh -File tests/delivery/Test.ps1
pwsh -File tests/entry/Test.ps1
pwsh -File tests/appearance/Test.ps1
pwsh -File tests/appearance/Faults.ps1
pwsh -File scripts/build/PreviewThemes.ps1 -BuildOnly
```
