# 最小参考

[清单](module/module.json)描述一个只读回显服务。工具 example_echo 的输入为 message 字符串，返回同名字符串与当前服务版本 version。服务需要自己实现，并通过 MCP 声明输入、结构化输出和只读提示。框架预检会实际调用一次探针，禁止给有副作用的动作套用此例。

[挂载示例](module/view.ts)依赖[公开视图契约](../framework/contracts/public/view.ts)。在模块内使用时按位置修正相对导入。实际构建须输出 view.js 与 view.css。[样式片段](theme/styles.css)展示了公共颜色变量、回退值和动效偏好。完整视图分离见[日程绑定](../modules/calendar/contracts/view.ts)和[默认主题](../modules/calendar/themes/default/Agenda.vue)。

以上片段用于只读样例开发，安装机制见 [P2](../docs/roadmap/p2.md)。

## P3 可安装主题

[松林全局包](global-theme/pine.orderly-theme)与[松林文件视图](module-theme/pine.orderly-theme)可分别安装，后者负责自动适配。[晨昏](global-theme/clock.orderly-theme)包含程序，请先阅读源码。参见[字段表、可信视图开发与预览](../docs/plugins/themes.md)。
