# 维护文档索引

遵循 [AGENTS.md](../AGENTS.md)，按任务选一份主文档，再查当前源码；仅沿受影响契约追加阅读。用户说明见 [README](../README.md) / [English README](../README.en.md)。

| 任务 | 权威文档 |
| --- | --- |
| 模块、两种宿主、组合与依赖方向 | [架构](architecture-overview.md) |
| SID/hive、Session/token、UAC、IPC 与不确定请求 | [进程与权限](process-and-privilege-flows.md) |
| classic 注册、物理 mutation、ACL 写保护、删除恢复 | [注册表模型](registry-model.md) |
| baseline、外部变化、监控、审核、状态格式与恢复 | [状态与监控](state-and-monitoring.md) |
| Packaged COM、应用/CLSID、Blocked、全局经典菜单 | [Windows 11](windows11-context-menu.md) |
| 新建菜单发现、物理来源、排序与 ACL lock | [ShellNew](shellnew.md) |
| Applications、来源检查、可见性、授权与监控 | [OpenWith](openwith.md) |
| SendTo、WinX、DragDrop、GUID Block、WPS/Office | [SpecialMenu](special-menus.md) |
| WPF/DI、导航、主题、本地化、异步 UI、搜索与缓存合并 | [前端](frontend-wpf-ui.md) |
| SCM、启动关闭、宿主共存、TrayHost、桌面激活 | [生命周期](runtime-lifecycle.md) |
| 数据路径/归属、迁移、身份、文件权限与日志 | [运行时数据](runtime-data-and-logging.md) |
| Deep Analysis、原生隔离、协议、token 与架构选择 | [ProbeHost](deep-analysis-probehost.md) |
| 本地构建、版本、分发矩阵、Release 与 GitCode | [构建发布](build-and-release.md) |
| Inno 部署、文件归属、升级清理与恢复 | [安装器](installer-deployment.md) |
| Scoop/winget、manifest、dry-run、外部提交与接受 | [包管理器](package-managers.md) |
| 不明确故障、症状采证与调查路由 | [排错](troubleshooting.md) |
| 必要自动检查、Windows/硬件/外部验收与文档检查 | [维护流程](maintainer-workflow.md) |
