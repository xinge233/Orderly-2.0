# 最小参考

[清单](module/module.json)描述一个只读回显服务。工具 example_echo 的输入为 message 字符串，返回同名字符串与当前服务版本 version。服务需要自己实现，并通过 MCP 声明输入、结构化输出和只读提示。框架预检会实际调用一次探针，禁止给有副作用的动作套用此例。

[挂载示例](module/view.ts)依赖[公开视图契约](../framework/contracts/public/view.ts)。在模块内使用时按位置修正相对导入。实际构建须输出 view.js 与 view.css。[样式片段](theme/styles.css)展示了公共颜色变量、回退值和动效偏好。完整视图分离见[日程绑定](../modules/calendar/contracts/view.ts)和[默认主题](../modules/calendar/themes/default/Agenda.vue)。

这些片段不包含可执行程序，不会被自动扫描。当前构建只登记受信任的日程样例。第三方运行入口仍待开发。
