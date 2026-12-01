# 架构与模块职责

## 宿主与能力

宿主由 `BackendHostingMode` 编译选择，默认 `Service`；不能根据设置、EXE 名称或 Service 文件是否存在切换。公开分发只有以下两种，构建契约见[构建发布](build-and-release.md)。

| 能力 | Installer | Portable |
| --- | --- | --- |
| 菜单业务 | Frontend → Named Pipe → LocalSystem Service/Core | 提升的 Frontend → InProcess transport → Core |
| 普通菜单、SpecialMenu、Win11、删除恢复、图标修复 | 支持，受各机制能力约束 | 共享实现，受管理员 token 实际权限约束 |
| Registry Write Protection | 独立 ACL 管理 | 同一 ACL 实现；退出后保护仍存在 |
| 持续监控、运行时隔离、审核、OpenWith 自动保护 | Service 调度 | 不启动、不提供审批入口 |
| TrayHost、通知与随 Windows 启动 | Service/WTS 与用户会话进程 | 不提供 |
| 分发形式 | Inno Setup、多文件 | 官方 .NET RID-specific 单文件 |

## 模块与依赖

| 模块 | 入口 | 职责 |
| --- | --- | --- |
| Frontend | [App](../ContextMenuMgr.Frontend/App.xaml.cs)、[DI](../ContextMenuMgr.Frontend/App.Services.xaml.cs) | WPF/WPF-UI、MVVM、导航、缓存/请求；Portable 本地宿主 |
| Backend | [Program](../ContextMenuMgr.Backend/Program.cs)、[BackendRuntime](../ContextMenuMgr.Backend/Hosting/BackendRuntime.cs) | SCM、Pipe server、持续监控、WTS 启动；同 EXE 的一次性 bootstrap |
| Core | [BackendCore](../ContextMenuMgr.Core/Execution/BackendCore.cs)、[Dispatcher](../ContextMenuMgr.Core/Execution/BackendRequestDispatcher.cs) | catalog、SpecialMenu、Win11、状态/备份、单轮 OpenWith 协调；内部 WinRT 投影 |
| Contracts | [PipeRequest](../ContextMenuMgr.Contracts/PipeRequest.cs)、[PipeResponse](../ContextMenuMgr.Contracts/PipeResponse.cs) | DTO、协议、路径/指纹、轻量控制客户端、共享文件/日志基础设施 |
| TrayHost | [TrayHostRunner](../ContextMenuMgr.TrayHost/TrayHostRunner.cs) | 用户 Session 中的 Win32 托盘、气泡与前端激活 |
| ProbeHost | [main.cpp](../ContextMenuMgr.ProbeHost/src/main.cpp) | 按架构隔离第三方 Shell Extension COM |

Core → Contracts；Backend → Core/Contracts；Frontend → Core/Contracts；TrayHost → Contracts。Service 构建的 Frontend 另有 Backend/TrayHost build-only 引用以组装部署，不能当进程内业务调用。Core 的命名空间仍为 `ContextMenuMgr.Backend.Services`，源码目录已归 Core。

Contracts 不承载注册表业务、WTS 或 WPF。CsWinRT 类型及 runtime helpers 只在 Core 内使用，不穿过 DTO/ViewModel 边界。Frontend 也通过 Core 读取当前用户的应用展示信息，不改变 Installer 菜单 mutation 的 Pipe 路径。

## 组合与交互

```mermaid
flowchart LR
  UI[Frontend / Workspace] --> Client[BackendClient]
  Client --> Pipe[NamedPipeBackendTransport / Service]
  Client --> Local[InProcessBackendTransport / Portable]
  Pipe --> Core[BackendCore / Dispatcher]
  Local --> Core
  Core --> Catalog[Catalog / SpecialMenu / Win11]
  Catalog --> Registry[物理注册表及用户目录]
  Catalog <--> State[状态及恢复记录]
  Monitor[Service Monitor] --> Catalog
  Pipe --> Tray[用户 Session TrayHost]
  UI --> Probe[原用户 token / ProbeHost]
```

两条 transport 互斥。`BackendClient` 统一负责操作 ID、结构化错误、缓存版本与通知去重；transport 负责连接/投递。Dispatcher 接收宿主提供的惰性可信 `BackendRequestContext`，业务仍须校验物理目标与覆盖率，不能信任 DTO 路径。

Service 在数据迁移/ACL 修复后创建一套 logger、host identity、state/protection stores、backup 和 Core；monitor 与 Pipe 共用实例。宿主注入用户解析及 merged Classes 打开方法，先启动 Pipe 再启动 monitor。Portable 的 [InProcessBackendRuntime](../ContextMenuMgr.Frontend/Services/InProcessBackendRuntime.cs) 在启动校验完成后创建本地实例，关闭 background workflows，保留普通交易和请求驱动恢复。

catalog、store、OpenWith、保护转换和 ShellNew 各有自己的门。文件原子替换防止截断，不能解决跨进程基于旧状态的并发提交；设置 mutex/日志 lease 也不替代状态库单 writer。[生命周期](runtime-lifecycle.md)负责共存与关停，[状态](state-and-monitoring.md)负责提交语义。

Frontend workspace 持有常规列表与操作；Scene/FileTypes、Win11、SpecialMenu 有独立范围数据源。连接就绪、快照加载、呈现缓存及物理结果是不同事实，见[前端](frontend-wpf-ui.md)。身份沿[进程契约](process-and-privilege-flows.md)传递，路径和迁移归[运行时数据](runtime-data-and-logging.md)。
