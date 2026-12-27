# 依赖与实际边界

- [桌面](../../../framework/desktop/Program.cs) 依赖运行时和 WebView2，后端没有反向引用桌面或 WebView2。宿主保管 SQLite、目录权限、记录提交及回滚。
- [执行器项目](../../../framework/worker/Orderly.Worker.csproj) 只引用公开资源和 ModelContextProtocol.Core 2.5.0。插件实现不引用桌面或 Runtime。程序集共享资源契约，打包只调整文件版本，避免连带升高引用的契约程序集版本。
- Vue 与 TypeScript 控制器通过同一 Vue 运行时共享状态，布局和动效跟随主题包。主题可选择已构建的视图，任意第三方脚本不能注入宿主页。
- [源码边界检查](../../../tests/architecture/Check.ps1) 刻意加入旧业务标识和工具名反例。独立构建和第三模块运行测试补充文本匹配无法覆盖的动态依赖。依赖版本来自各项目锁文件，当前检查不包含独立供应链安全审计。
