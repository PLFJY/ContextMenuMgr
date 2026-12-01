# 架构与模块职责

本文负责进程组合、源码入口与数据流。具体机制各有唯一主文档，任务导航见[文档索引](README.md)。

## 模块地图

[ContextMenuMgr.slnx](../ContextMenuMgr.slnx) 包含以下六个生产项目和 Tests。版本集中在 [Directory.Build.props](../Directory.Build.props)，构建以项目声明的 TFM、依赖和复制目标为准。

| 模块 | 入口与输出 | 职责 |
| --- | --- | --- |
| Frontend | [App.xaml.cs](../ContextMenuMgr.Frontend/App.xaml.cs)、[App.Services.xaml.cs](../ContextMenuMgr.Frontend/App.Services.xaml.cs)；`ContextMenuManagerPlus.exe` | WPF/WPF-UI、DI/MVVM、导航、搜索、设置、Pipe 客户端；服务维护时启动 bootstrapper，深入分析时启动 ProbeHost |
| Backend | [Program.cs](../ContextMenuMgr.Backend/Program.cs)、[BackendRuntime](../ContextMenuMgr.Backend/Hosting/BackendRuntime.cs)；`ContextMenuManagerPlus.Service.exe` | LocalSystem、SCM、WTS、Pipe server 和持续监控宿主。`--service-bootstrap` 是同一 EXE 的一次性提升入口 |
| Core | [BackendCore](../ContextMenuMgr.Core/Execution/BackendCore.cs)、[BackendRequestDispatcher](../ContextMenuMgr.Core/Execution/BackendRequestDispatcher.cs)、`ContextMenuMgr.Core.dll` | 复用菜单分发、catalog、SpecialMenu、Win11、状态、备份及单轮 OpenWith 协调；内部拥有 CsWinRT Embedded package interop |
| TrayHost | [Program.cs](../ContextMenuMgr.TrayHost/Program.cs)、[TrayHostRunner](../ContextMenuMgr.TrayHost/TrayHostRunner.cs)；`ContextMenuManagerPlus.TrayHost.exe` | 用户桌面中的 Win32 托盘、通知与前端激活，不拥有注册表业务 |
| ProbeHost | [main.cpp](../ContextMenuMgr.ProbeHost/src/main.cpp)；`ProbeHost/<arch>/ContextMenuMgr.ProbeHost.exe` | 原生 C++、短生命周期 COM 探测；隔离第三方代码，不提权 |
| Contracts | [PipeEnvelope](../ContextMenuMgr.Contracts/PipeEnvelope.cs)、[ContextMenuEntry](../ContextMenuMgr.Contracts/ContextMenuEntry.cs) | DTO、IPC、路径、轻量控制客户端及共享日志基础设施；不承载注册表/WTS/UI 业务 |
| Tests | [项目](../ContextMenuMgr.Tests/ContextMenuMgr.Tests.csproj) | xUnit、真实临时注册表/状态文件与隔离子进程测试；不等于部署验收 |

当前只有两种公开分发：Installer 是多文件 Frontend + LocalSystem Service + TrayHost；Portable 是要求管理员权限的单文件 In-process Frontend/Core，不包含 Service、TrayHost 或持续监控。`ContextMenuManagerPlus.exe` 是 assembly/默认输出名，不作为 Portable 的运行时身份；用户可任意重命名。

Registry Write Protection 是按需的物理 ACL 管理能力，不依赖 Service monitor：Installer 和 Portable 都通过自己的 BackendCore 设置读取/收敛同一批 HKLM 与当前已认证用户 HKU Classes ACL。两种包的数据目录和提交记录仍相互独立；设置页和写入 preflight 以物理 ACL 为准。Portable 关闭后 ACL 保留，持续监控、运行时隔离/审批、TrayHost 和后台通知仍只属于 Service 宿主。

## 组合与数据流

```mermaid
flowchart LR
  UI[Frontend / Workspace / ViewModel] --> Client[BackendClient]
  Client --> Transport[NamedPipeBackendTransport]
  Transport -->|请求| Pipe[NamedPipeBackendServer]
  Pipe --> Dispatcher[Core / BackendRequestDispatcher]
  Dispatcher --> Catalog[ContextMenuRegistryCatalog]
  Dispatcher --> Special[SpecialMenuService]
  Catalog --> Registry[物理 HKLM / HKU]
  Catalog <--> Store[ContextMenuStateStore]
  Monitor[ContextMenuRegistryMonitor] --> Catalog
  Monitor --> OpenWith[OpenWithMonitoringService]
  OpenWith <--> Store
  OpenWith --> Special
  Pipe -->|通知| Tray[用户 Session TrayHost]
  Tray -->|控制 Pipe| UI
  UI -->|Deep Analysis| Probe[原生 ProbeHost]
```

Core 只引用 Contracts 和所需 Windows 依赖。Backend 和 Frontend 均引用 Core 与 Contracts，TrayHost 引用 Contracts。Installer 前端在当前桌面用户进程中通过 Core 读取应用展示信息，菜单管理仍经 Pipe 由服务执行。Frontend 保留 Backend 和 TrayHost 的 build-only 引用以组装多文件布局。ProbeHost 仍独立运行。

`BackendRuntime.CreateDefault` 先迁移旧数据、修复数据 ACL，再创建 logger、host identity、state/protection stores 和备份。`BackendCore` 在这些实例上建立 catalog、SpecialMenu、OpenWith、Win11、文件类型和 dispatcher。Pipe 与 monitor 使用同一套实例及其事务门。宿主提供备用 SID、登录用户枚举和 ShellNew merged Classes 打开方法，并负责启动、停止、通知及激活。详见[运行时生命周期](runtime-lifecycle.md)。

Frontend 取得单实例所有权后建立日志会话和 DI，启动控制 Pipe，创建主窗口并初始化 workspace。workspace 将连接可达性、主快照与 WPS 审核刷新分开：Ping 成功但快照失败属于数据加载错误，不自动升级为服务重装。分类页从 workspace 本地投影；scene-only 项不属于全局集合。详见[前端](frontend-wpf-ui.md)。

G2 验证布局通过 `BackendHostingMode=InProcess` 编译期开关进入另一条宿主组合：要求提升的 Frontend 在最早启动阶段解析原桌面用户 token，再建立唯一 `InProcessBackendRuntime`，经现有 `BackendClient`、`InProcessBackendTransport` 和同一 `BackendCore.Dispatcher` 处理普通请求。它仍用 `RuntimePackageKind.Portable` 和应用目录 `Data`，但不重解释历史 ZIP 的 Service 托管模式。Installer 与既有 Portable ZIP 缺省保持 Service/Pipe；新本地宿主不构造 Service Runtime、monitor、SCM 或 TrayHost。命令能力及关闭边界记录在[Portable 重构基线](portable-refactoring-baseline.md#G2-实现与验证)。

## 职责与持久化边界

| 责任 | 权威说明 | 关键所有者 |
| --- | --- | --- |
| 身份、权限、IPC 兼容 | [进程与权限](process-and-privilege-flows.md) | server、resolver、Contracts |
| baseline、审核、外部变化、schema/恢复 | [状态与监控](state-and-monitoring.md) | catalog、monitor、state store |
| 传统物理注册与恢复、写保护 | [注册表模型](registry-model.md) | catalog、mutation/ACL helpers、backup service |
| Packaged COM / SystemCommandStore | [Win11](windows11-context-menu.md) | Win11 catalog、blocks、impact index |
| 特殊入口 | [SpecialMenu](special-menus.md)、[ShellNew](shellnew.md)、[OpenWith](openwith.md) | SpecialMenuService 及专用 helper |
| 路径、数据 ACL、迁移、日志 | [运行时数据与日志](runtime-data-and-logging.md) | RuntimePaths、RollingLogFile、ACL repair |
| 发布与安装 | [构建发布](build-and-release.md)、[安装升级](installer-deployment.md)、[包管理器](package-managers.md) | PowerShell、Inno、Actions |

UI 显示状态、注册表物理状态、持久 desired/observed、认证 SID 和桌面 Session 是不同事实。任何“成功”说明都要指出验证到哪一层；Windows/外部平台未验收时不得由源码实现反推成功。

## 变更时维护

增加模块或调整入口更新本文；机制变化只更新上表对应主文档。未知故障从[排错](troubleshooting.md)收集证据，测试/兼容退休与完成清理遵循 [AGENTS](../AGENTS.md) 和[维护流程](maintainer-workflow.md)。
