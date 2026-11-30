# Portable 重构基线

G0 源码锚点 `ef5e320a99f57db0587443cfd778b6c6e32f2fb3`，产品版本 `1.8.1`。下文保留 G0 的跨层契约、分发证据和 G1 入口，当前架构与差异见 [G1 实现与验证](#g1-实现与验证)。各机制由[维护文档索引](README.md)中的责任文档维护。

## 架构与 G1 切分位置

| 执行入口 | 现有依赖与边界 |
| --- | --- |
| Frontend | `App.OnStartup` 获取全局单实例所有权，次实例通过 Frontend Control Pipe 激活主实例。主实例创建 DI、载入设置/语言/主题，启动控制服务和 WPF 窗口。DI 将 `IBackendClient` 绑定到单例 `NamedPipeBackendClient`，并独立注册 `IBackendServiceManager`、缓存、工作区及页面服务。工作区负责服务就绪/Ping、通知连接、首轮快照与刷新；增强/详细编辑规则也有 Frontend 本地读取和编译。窗口实际关闭后按本次后台保留策略处理 Backend/TrayHost，`OnExit` 有界释放控制服务、视图模型、DI 和单实例锁。 [App](../ContextMenuMgr.Frontend/App.xaml.cs)、[DI](../ContextMenuMgr.Frontend/App.Services.xaml.cs)、[工作区](../ContextMenuMgr.Frontend/Services/ContextMenuWorkspaceService.cs) |
| 请求与回包 | `IBackendClient` 暴露异步业务 API、连接状态、缓存读取、通知和权威移除事件。当前实现同时承担缓存编排、operation ID 和 Pipe I/O。`NamedPipeBackendServer` 同时承担帧处理、连接身份、命令校验/分发、发现完整性、响应关联和通知。因此两端都需要保留 I/O 之外的契约。 [接口](../ContextMenuMgr.Frontend/Services/IBackendClient.cs)、[客户端](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Frontend/Services/NamedPipeBackendClient.cs)、[服务端](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Backend/Services/NamedPipeBackendServer.cs) |
| 普通管理 | `ContextMenuRegistryCatalog` 持有状态、备份、保护设置与快照/变更事务；`FileTypeSceneMenuService` 复用 catalog/state；`SpecialMenuService` 处理独立菜单、注册表与用户资料目录；`Windows11BlocksService`、Win11 catalog 和 `Win11ClassicContextMenuService` 负责不同 Win11 控制域。共享边界包括物理定位、权限受限的写入、回读、回滚、恢复和状态提交。当前 catalog 同时调用保护及监控相关逻辑，`SpecialMenuService.OpenWithMonitoring` 同时处理普通编辑观察和授权/隔离，提取时须沿调用点保留先后顺序。 [注册表模型](registry-model.md)、[SpecialMenu](special-menus.md)、[Win11](windows11-context-menu.md)、[OpenWith](openwith.md) |
| Service host | Backend `Program` 区分 bootstrapper、`--service` 与控制台。`BackendWindowsService` 在 SCM 回调下管理 `BackendRuntime`。`CreateDefault` 先尝试旧数据复制和数据 ACL 修复，再装配 logger、identity、store、backup、catalog、special/Win11/file-type/Explorer/AutoStart、monitor、Pipe、launcher。运行时先启动 Pipe 再启动 monitor，连接 monitor 检测、OpenWith 变化及 store 恢复到 Pipe 通知。控制台复用运行时，SCM/WTS 能力仍取决于实际 token。 [Program](../ContextMenuMgr.Backend/Program.cs)、[BackendRuntime](../ContextMenuMgr.Backend/Hosting/BackendRuntime.cs)、[Windows Service](../ContextMenuMgr.Backend/Hosting/BackendWindowsService.cs) |
| Bootstrapper 与 TrayHost | Frontend `BackendServiceManager` 使用 UAC `runas` 和结果 JSON 管理安装/修复/启动模式/停止等，Pipe 不可用时可回退到窄数据 ACL 修复。Service 用 WTS token 启动用户 Session TrayHost/Frontend。TrayHost 独立订阅 Backend Pipe，图标隐藏仍接收 Win32 通知；点击以 Frontend Control Pipe 或用户进程启动激活审批页。 [服务管理器](../ContextMenuMgr.Frontend/Services/BackendServiceManager.cs)、[Bootstrapper](../ContextMenuMgr.Backend/Hosting/BackendServiceBootstrapper.cs)、[Tray Pipe](../ContextMenuMgr.TrayHost/TrayBackendPipeClient.cs)、[生命周期](runtime-lifecycle.md) |
| Deep Analysis | Frontend 直接选择并启动独立 native ProbeHost。请求/结果走临时 JSON，使用重定向输出、超时与子进程终止机制；架构选择考虑 OS/服务器 PE/可用 probe，旧目录布局有发现兼容。普通扫描只读元数据，第三方 Shell Extension COM 的动态探测留在 ProbeHost。 [Frontend Probe 客户端](../ContextMenuMgr.Frontend/Services/ContextMenuDeepAnalysisService.cs)、[ProbeHost](deep-analysis-probehost.md) |

G1 的切分依据是 `Frontend → 异步客户端语义 → Pipe transport → 命令分发（显式身份及完整性）→ 普通操作`。Installer 继续在 `BackendRuntime` 装配 SCM/WTS/TrayHost、诊断、监控和保护；保留本地前端规则读取与独立 ProbeHost 两条路径。Dispatcher 的输入应保留命令、认证上下文、取消和 operation ID，输出保留结构化结果和提交后的通知语义。Transport 负责连接、身份捕获、帧与投递；业务侧仍需校验目标 hive、物理来源及权限。

## 命令与能力清单

以 [PipeCommand](../ContextMenuMgr.Contracts/PipeCommand.cs)、[PipeRequest](../ContextMenuMgr.Contracts/PipeRequest.cs)、[PipeResponse](../ContextMenuMgr.Contracts/PipeResponse.cs)、[分发](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Backend/Services/NamedPipeBackendServer.cs)和[客户端](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Frontend/Services/NamedPipeBackendClient.cs)为准。共 66 个命令。表中 `共享` 为 Portable 应提供的普通操作，`后台` 为 Installer-only，`宿主` 为当前生命周期或连接操作，`待核` 表示当前无可直接继承的 Portable 契约。默认共同返回 `Success/Message`，可附 `ErrorCode`、`RemovedItemIds`、`ClientOperationId`。`覆盖` 表示服务端填 `SnapshotIsComplete/ClassicSnapshotIsComplete`。`变更通知` 指成功响应带 `Item/SpecialItem` 时提交后广播，除明确的定点读回；`本地` 指调用端回填或刷新。并发、取消与接收范围适用下一节。实际方法默认是同名 `…Async`，例外在表中列出。

身份缩写 `U` 表示认证 Pipe SID，解析失败的扫描可返回机器级部分结果，用户写入受下游 hive/物理来源校验。`S` 表示实际分发按种类解析 SID（ShellNew、SendTo、WinX、OpenWith），ShellNew merged discovery 还需匹配 Session/token；其他种类按物理目标/现有写入权限处理。`M` 表示当前 handler 无 per-user resolver，依赖机器/本地资源权限；`D` 表示需认证用户桌面 Session。除标明的宿主/后台钩子，共享操作的目标无需 SCM 或 TrayHost 接口，当前仍经 Service 承载。机器注册表、保护的键与公共配置按各子系统所需权限处理。

| 命令 | 请求 → 结果 | 分发、权限与提交/缓存 | 消费者及 Portable |
| --- | --- | --- | --- |
| `Ping` | 无 → 状态 | Pipe 存活，M | 工作区/Main；宿主，保留就绪语义 |
| `EnsureTrayHost` | 无 → 接受状态 | Runtime 事件 → WTS launcher，宿主 Session | 工作区；宿主，Portable 无 |
| `SubscribeNotifications` | 无 → ACK、独立通知流 | 标记订阅连接并尝试捕获 U，限定部分用户广播 | 客户端 `ConnectAsync`；宿主，Portable 仍需业务通知 |
| `SubscribeTrayHost` | 无 → ACK、独立通知流 | 与前端共用广播，尝试捕获 U | `TrayBackendPipeClient`；宿主，Portable 无 |
| `RequestShutdown` | 无 → 接受状态 | Runtime 停机事件；处理前端结束，M | App Installer 关闭；宿主，Portable 无 |
| `RequestPortableExit` | 无 → 接受/拒绝 | Portable caller、目录、会话/消费者及 SCM 所有权关联，触发 stop/cleanup | App 旧 Portable 关闭；宿主，未来无 |
| `SetLogLevel` | `LogLevel` → 状态 | Pipe 设置 Backend logger 当前级别，M；偏好另存 Frontend | 工作区；宿主，Portable 对接本地日志 |
| `RepairRuntimeDataAcl` | 无 → 状态/错误码 | 数据根 ACL 修复，M，权限不足由维护入口处理 | `RuntimeDataAclRepairClient`；宿主，审查本地 Data 写入需求 |
| `SetAutoStartEnabled` | `AutoStartEnabled, ShowTrayIcon?` → `AutoStartEnabled` | `AutoStartService`，U，写用户 policy、清旧 Run；设置页主事务另走 bootstrapper/SCM | `FrontendStartupService`；宿主，Portable 无 |
| `GetAutoStartEnabled` | 无 → `AutoStartEnabled` | `AutoStartService`，U，读 policy 和旧 Run 兜底 | `FrontendStartupService`；宿主，Portable 无 |
| `SetTrayIconPolicy` | `ShowTrayIcon` → 状态 | `AutoStartService`，U，写用户 DWORD，TrayHost 仍运行 | 设置/FrontendStartup；宿主，Portable 无 |
| `RestartExplorer` | 无 → 状态/错误码 | `ExplorerRestartService`，D，只处理目标 Session；无数据库提交 | Shell/设置/条目动作；宿主，Portable 需原会话适配 |
| `GetSnapshot` | 无 → `Items`、覆盖 | catalog，U；合并 classic/Win11、baseline/持久状态和现有保护钩子；列表缓存分区 | 工作区/Main；共享 |
| `GetSceneSnapshot` | `SceneKind, ScopeValue?` → `Items`、覆盖 | catalog，U；场景读取并投影状态，按 scope 缓存 | `SceneContextMenuTabViewModel`；共享 |
| `SetEnhanceMenuItemEnabled` | `ScopeValue, DefinitionXml, Enable, CultureName?` → 状态 | catalog，U；编译并写规则、注册表和 `Programs`；本地复查 | `EnhanceMenuRuleService`；共享 |
| `SetDetailedEditRuleValue` | `RuleStorageKind, RulePath, RuleSection?, RuleKeyName, RuleValueKind, RuleValue?, RuleUserSid?` → 状态 | catalog 按 registry/INI 写入或清除；现有 handler 传 DTO SID，未调用 resolver；本地复查 | `DetailedEditRuleService`；待核，普通功能应保留，G1 核对 SID 与调用者绑定 |
| `AcknowledgeItemState` | `ItemId, Item?` → `Item` | catalog，U，定点核对并采纳状态，提交后变更通知 | 工作区/场景；共享，确认 Changed 独立于审批 |
| `SetEnabled` | `ItemId, Enable, Item?` → `Item` | catalog，U；经典/合成项及 Win11 分支，持久期望值/物理回读、恢复记录、变更通知 | 工作区/场景/应用分组等；共享 |
| `GetContextMenuItemState` | `ItemId, Item` → `Item` | catalog，U；权威定点读回，按缓存版本应用 | 工作区及 toggle/ack resolver；共享 |
| `SetShellAttribute` | `ItemId, ShellAttribute, Enable` → `Item` | catalog，U；物理存在验证、事务及读回、变更通知 | 工作区/场景；共享 |
| `SetDisplayText` | `ItemId, TextValue` → `Item` | catalog，U；物理存在验证、写显示名与读回、变更通知 | 工作区/场景；共享 |
| `SetCommandText` | `ItemId, TextValue` → `Item` | catalog，U；物理存在验证、写命令与读回、变更通知 | 工作区；共享 |
| `GetShellSubMenuItems` | `ParentItemId` → `ShellSubMenuItems`、覆盖 | catalog，U；验证父/子来源，按父缓存 | `ShellSubMenuWindowViewModel`；共享 |
| `SetShellSubMenuItemEnabled` | `ParentItemId, SubMenuItemId, Enable` → `ShellSubMenuItem` | catalog，U；直接项或父引用变更/状态持久化，本地回填子项 | 子菜单窗口；共享 |
| `GetRegistryProtectionSetting` | 无 → `RegistryProtectionEnabled` | catalog/store，M；读已保存策略 | 工作区/设置；后台，Portable 无 |
| `SetRegistryProtectionSetting` | `Enable` → `RegistryProtectionEnabled` | catalog，U；专用转换门，批量 ACL 收敛并提交策略；运行中发现可继续施加 | 工作区/设置；后台，Portable 无 |
| `ApplyDecision` | `ItemId, Decision` → `Item` | catalog，U；审批处置写物理状态和 baseline，变更通知 | Approvals/工作区；后台，底层 toggle/delete 仍共享 |
| `DeleteItem` | `ItemId, Item?` → `Item` | catalog，U；校验目标、导出备份、删除/回读、记录恢复与变更通知 | 工作区；共享 |
| `UndoDelete` | `ItemId` → `Item` | catalog，U；核验归属、恢复并回读、更新状态，变更通知 | 工作区；共享 |
| `PurgeDeletedItem` | `ItemId` → 状态 | catalog，M；移除旧单项恢复记录与备份，客户端发移除事件 | 工作区；共享，核对旧入口与新批量入口的作用域差异 |
| `PurgeDeletedItems` | `DeletedItemsPurge`（Id + 删除时间） → 同名结果（已清/跳过等） | catalog，U；验证当前删除代次，按已确认移除更新缓存并向同 SID 广播 | 工作区/类别/分组；共享 |
| `ResetStateDatabase` | 无 → 状态 | catalog/store，M；需通过文档图标恢复记录检查，重置 state/当前 host 备份/OpenWith；本地增加缓存代次 | 工作区/设置；共享，沿用恢复保护并核对后台 section 策略 |
| `GetSpecialMenuSnapshot` | `SpecialKind` → `SpecialItems`、覆盖 | SpecialMenu，S；套用各来源 discovery，按 kind 缓存；ShellNew classic/packaged 分区 | `SpecialMenuPageViewModel`；共享，可剥离后台状态投影 |
| `GetSpecialMenuItemState` | `SpecialItem` → `SpecialItem` | SpecialMenu，S；目标权威回读，本地按版本应用 | SpecialMenu 页面；共享 |
| `SetSpecialMenuItemEnabled` | `SpecialItem, Enable` → `SpecialItem` | SpecialMenu，S；值/键/文件移动或 OpenWith visibility，物理回读及变更通知 | SpecialMenu 页面；共享，OpenWith 有写入观察耦合 |
| `CreateSpecialMenuItem` | `ShellNewCreate/SendToCreate/WinXCreateGroup/WinXCreateEntry/OpenWithCreate/DragDropCreate/GuidBlockCreate/IeMenuCreate` → `SpecialItem?` | SpecialMenu，S；各分支写注册或文件，适用时变更通知/本地刷新；GUID Block 是排除值 | SpecialMenu 页面；共享 |
| `UpdateSpecialMenuItem` | `SpecialItem?` 和 `ShellNewUpdate/SendToUpdate/WinXUpdateEntry/OpenWithUpdate/IeMenuUpdate/DefaultDropEffect` → `SpecialItem?` | SpecialMenu，S；来源校验、编辑或设置默认拖动行为；读回/通知或本地刷新 | SpecialMenu 页面；共享 |
| `DeleteSpecialMenuItem` | `SpecialItem` → `SpecialItem?` | SpecialMenu，S；定点验证后备份/标记删除或 WinX 直接清理；变更通知或本地移除 | SpecialMenu 页面；共享 |
| `UndoSpecialMenuItem` | `SpecialItem` → `SpecialItem?` | SpecialMenu，S；按 kind 恢复物理状态与备份，变更通知 | `UndoDeleteSpecialMenuItemAsync`，SpecialMenu 页面；共享 |
| `PurgeSpecialMenuItem` | `SpecialItem` → 状态 | SpecialMenu，S；永久清理相应删除记录/备份，本地移除 | `PurgeDeletedSpecialMenuItemAsync`，SpecialMenu 页面；共享 |
| `MoveSpecialMenuItem` | `ShellNewSort/WinXMove` → 状态/`SpecialItem?` | SpecialMenu，S；ShellNew Order 写入/ACL 事务或 WinX 移动，刷新顺序 | SpecialMenu 页面；共享 |
| `RestoreSpecialMenuDefaults` | `SpecialKind, ScopeValue?` → 状态 | SpecialMenu，S；恢复已支持 kind 的实际配置/布局，本地刷新 | SpecialMenu 页面；共享 |
| `GetShellNewOrderLock` | 无 → `ShellNewOrderLocked` 或错误 | SpecialMenu，U；物理 ACL 读回，保留不一致/未知语义 | SpecialMenu 页面；共享 |
| `SetShellNewOrderLock` | `ShellNewLock` → `ShellNewOrderLocked` 或错误 | SpecialMenu，S；排序目标 ACL 一次性持久变更，走 ShellNew gate、验证与必要补偿；本地回填 | SpecialMenu 页面；共享，需 elevated token/用户 hive 验证 |
| `InspectOpenWithSources` | `ScopeValue` → `OpenWithInspection` | SpecialMenu，严格 U/native view；只读关联来源 | 无客户端方法；共享检查能力，当前无 UI 暴露 |
| `ReviewOpenWithRegistration` | `SpecialItem, OpenWithProtection?` → `SpecialItems`、覆盖 | OpenWith coordinator，严格 U；null 确认，true 显式授权，false 移除授权；读回、同 SID 通知及缓存合并 | SpecialMenu 页面；后台，普通可见性编辑仍共享 |
| `GetOpenWithPendingReviews` | 无 → `OpenWithReviews` | OpenWith coordinator，严格 U；只读该 SID 队列/版本 | `OpenWithReviewQueueService`/Debug；后台，Portable 无 |
| `DecideOpenWithReview` | `OpenWithReview` → `OpenWithReviews, SpecialItem?` | OpenWith coordinator，严格 U；确认代次和处置，按 scope 持久化，通知及前端回填 | 审核队列；后台，Portable 无 |
| `AnalyzeFileTypeContext` | `FileTypeAnalysis` → `FileTypeAnalysisResults` | `FileTypeSceneMenuService`，M；关联/路径元数据读取，本地消费 | `FileTypeMenuAnalysisPageViewModel`；共享，核对进程用户关联 |
| `CreateSceneMenuItem` | `CreateSceneMenuItem` → `Item` | `FileTypeSceneMenuService`，M；写机器场景，确认物理注册与数据库，变更通知 | Category/场景；共享 |
| `FindRelatedFileTypeMenuItems` | `FileTypeBatchQuery` → `Items`、覆盖 | catalog，U；物理注册查询，按条件缓存 | `FileTypeBatchManagementViewModel`；共享 |
| `DeleteFileTypeBatchItem` | `Item, FileTypeBatchOperationId?` → `Item` | catalog，U；验证实际去重目标，删除记录及备份，变更通知 | 批量页经工作区；共享 |
| `GetFileTypeBatchItemState` | `Item` → `Item` | catalog，U；定点读回；带 `Item` 成功时现有广播规则仍适用 | 批量页经工作区；共享，保留或显式决策该广播 |
| `SetWin11BlockedItem` | `ItemId, DisplayName?, BlockMachine?` → `Items` | catalog Win11 toggle，U；`DisplayName` 当前未被 handler 使用；CLSID 级 Blocked 写入/回读与原值来源，客户端更新关联项 | `Windows11ContextMenuService`；共享 |
| `RemoveWin11BlockedItem` | `ItemId, UnblockMachine?` → `Items` | 同上，U；移除指定 scope，必要时恢复记录，客户端更新关联项 | Windows11 服务；共享 |
| `SetWin11ApplicationEnabled` | `ItemId, Enable, BlockMachine?/UnblockMachine?` → `Items` | catalog，U；应用级多 CLSID 事务与回读，客户端更新关联项 | `SetWin11BlockedItemAsync`/`RemoveWin11BlockedItemAsync` 的 `applicationScope`；共享 |
| `GetWin11BlockedItems` | 无 → `Win11BlockedItems` | `Windows11BlocksService`，U，可含机器读；无列表缓存 | 同名客户端方法，当前无生产调用；共享兼容契约 |
| `GetWin11ContextMenuSnapshot` | 无 → `Items`、覆盖 | catalog，U；应用/CLSID、系统 CommandStore，按 Win11 scope 缓存 | Windows11 服务；共享 |
| `GetWin11ModernContextMenuDisabled` | 无 → `Win11ModernContextMenuDisabled/Status` | `Win11ClassicContextMenuService`，U；读物理用户开关/冲突 | 工作区/设置；共享 |
| `SetWin11ModernContextMenuDisabled` | `Enable`（含义为禁用 Modern） → 上述字段及 `Changed` | 同上，U；写入/回读用户切换键，客户端管理 Explorer 刷新提示 | 工作区/设置；共享 |
| `GetOfficeSuiteCoexistenceStatus` | 无 → `OfficeSuiteCoexistence` | catalog，U；读共存及图标修复状态，本地展示 | SpecialMenu 页面；共享 |
| `GetWpsOfficePendingApprovals` | 无 → `Items`、覆盖 | catalog，U；WPS 独立 baseline/审批路径，列表缓存 | 工作区审批轮询；后台，WPS 普通机制保留 |
| `SetDocumentIconRepair` | `DocumentIconRepairEnabled` → `OfficeSuiteCoexistence` | catalog，U；保存原值/类型、写入并验证，支持反向恢复；结构化错误，本地回填 | SpecialMenu 页面；共享 |
| `SetDocumentIconProvider` | 旧 `DocumentIconProvider` → 明确失败 | 旧名保留，提示更新前端，无写入/权限需求 | 无客户端方法；待核兼容保留，Portable 无功能 |
| `GetEnhanceMenuDefinitions` | 无处理 → 默认失败 | 只有 enum 与日志分类，无分发/变更 | 无客户端方法；待核兼容保留，定义由 Frontend 读取 |
| `GetEnhanceMenuState` | 无处理 → 默认失败 | 只有 enum 与日志分类，无分发/变更 | 无客户端方法；待核兼容保留，Portable 无独立请求 |

ShellNew 锁、GUID Block、Win11 `Blocked`、禁用后保持的菜单值和图标修复恢复记录均为持久管理。GUID Block 使用进程默认 view 的 `HKLM/SOFTWARE/Microsoft/Windows/CurrentVersion/Shell Extensions/Blocked`，需核对与 Win11 显式 native view 路径在不同架构上的效果。Registry Write Protection 改 ACL 并持续处理纳入保护的对象，普通/Office 新项隔离与 OpenWith 显式授权状态机也由 Installer 后台处理。未来清理应识别 ACL 的物理作用域和归属，保留 ShellNew 排序锁以及仍有效的菜单配置和恢复证据。 [GUID Block](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Backend/Services/GuidBlockMenuService.cs)

## 持久数据兼容

`ContextMenuMgr.package.json` 从应用目录读取，缺失/无效默认 Installer。Installer 根为 `%ProgramData%/ContextMenuMgr`，旧 Portable 使用 `<应用目录>/Data`。现有旧布局兼容为 copy-if-missing，涉及 LocalAppData、ProgramData 及旧 `ProgramData/Data` 的已知路径；目标存在优先，源保留。具体顺序、日志双 lease 和共享目录 ACL 参见[运行时数据](runtime-data-and-logging.md)及 [RuntimePaths](../ContextMenuMgr.Contracts/RuntimePaths.cs)。

| 数据 | 格式、默认值和保留要求 |
| --- | --- |
| `frontend-settings.json` | Web JSON、camelCase、缩进，枚举按数字保存。偏好有语言/主题 `System`、日志 `Warning`、列表 `Compact`、备注、筛选、打开行为、窗口位置/状态和 Win11 开关显示值。`autoStartOnLogin=false`、`showTrayIcon=true`、`keepBackgroundAfterClose=false`、`removePortableServiceOnExit=true`（损坏或不可读时保守禁用自动移除）是宿主偏好。`lockNewContextMenuItems` 默认 false，界面会同步 Backend 策略。共享 `FrontendSettingsFile` 用基于规范化路径的具名 mutex 和 flush/原子替换；升级须保留其余偏好及旧默认语义。 [设置模型](../ContextMenuMgr.Frontend/Services/FrontendSettings.cs)、[设置服务](../ContextMenuMgr.Frontend/Services/FrontendSettingsService.cs)、[文件写入](../ContextMenuMgr.Contracts/FrontendSettingsFile.cs) |
| `context-menu-state.json` | Web JSON、camelCase、缩进，枚举按数字保存。schema 3 envelope 含 `hostIdentity`、`states`、`openWith`，仍读取 schema 2 与无 envelope 字典；未知未来 schema 拒绝加载。`states` 保留物理路径/类型/Id、desired/observed、两个独立 baseline marker、删除时间/备份路径、子菜单引用、ShellVerb/RecycleBin/Win11 provenance 和按 SID 的图标修复原值。旧 `Reappeared` pending 仍可读。后台的 pending、suppression、缺失计数及 OpenWith reviews/rules/代次与隔离 journal 可与普通配置并存，保留记录与启用后台机制是独立决策。保存前验证临时文件，保留上一代 `.bak`，损坏源移入 `Quarantine`。 [状态存储](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Backend/Services/ContextMenuStateStore.cs)、[状态与监控](state-and-monitoring.md) |
| `host-identity.json` | `RuntimePaths.HostIdentityPath` 是声明路径，源码无读写消费者；当前实际保存的是 state envelope 中的 `hostIdentity`、备份主机目录及缓存 fingerprint。v1 对 UTF-8 `ContextMenuMgr:HostIdentity:v1\|<MachineGuid>\|<SID>` 做小写 SHA-256，12 字符前缀用于路径，完整指纹用于匹配。MachineGuid 优先 Registry64。Backend 使用首次可信的交互 fallback SID 并缓存，Frontend cache 使用进程 SID；不能由后端旧缓存推断每请求身份。Portable 外来 envelope/备份隔离，未知身份保守跳过保存，raw dictionary 只在可验证身份下迁移。 [指纹](../ContextMenuMgr.Contracts/RuntimeIdentityFingerprint.cs)、[后端身份](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Backend/Services/RuntimeHostIdentityProvider.cs) |
| `backend-protection-settings.json` | Web JSON，`lockNewContextMenuItems=false`；这是后台写保护提交设置。设置与实际 ACL 切换联合判定，删除 JSON 或停服不会还原 ACL。 [设置存储](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Backend/Services/BackendProtectionSettingsStore.cs)、[ACL 与保护](registry-model.md) |
| `DeletedBackups/`、`Quarantine/` | `.reg` 导出/导入经 `reg.exe`，保留记录与文件、物理路径、host 前缀的关联；Portable 核对当前 host 路径并隔离旧根/异机备份。SpecialMenu 同时有各自的删除布局和物理标记。Portable 目录移动与 Scoop 版本切换须专门验证记录中的绝对路径；保留隔离内容和原值依据。 [备份](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Backend/Services/RegistryBackupService.cs)、[SpecialMenu](special-menus.md) |
| `Programs/` | 增强菜单启用时生成并由注册表命令引用的实际脚本，须保留材料与引用关系；迁移后的路径仍需验收。 |
| `Cache/MenuLists/` | 可重建的 schema 1 DTO；以完整 host/user fingerprint 和范围读取，校验 kind/version/scope，未知身份只运行内缓存。最后完整结果可含零项，单文件 32 MiB、身份目录 128 MiB；拒绝损坏、未来格式与 reparse 文件。缓存覆盖永远不能充当物理读回或恢复依据。 [菜单缓存](../ContextMenuMgr.Frontend/Services/MenuListCacheService.cs) |
| `Logs/`、`Locks/` | 保留日志 rolling/retention 与状态证据；v1.7.10 起 `Locks/<log>.lock` 持久 lease 加旧 `Logs/<log>.lock` 双租约，固定顺序。已知历史日志按 lease 复制，锁文件不作为普通数据迁移；现有进程可能仍持有句柄。 |
| `*.marker` | `portable-startup-transaction.marker` 是未完成 SCM/用户 policy/JSON 事务的删除 veto；验证提交/补偿后才清除。`keep-frontend-on-service-stop.marker`、`service-stop-reason.marker` 是短暂的旧宿主协调证据。无权读取、残留或缺失的含义按原事务与 SCM 核验。 [启动事务](../ContextMenuMgr.Backend/Hosting/PortableStartupTransaction.cs)、[生命周期](runtime-lifecycle.md) |
| 用户注册表 | `HKU/<SID>/Software/ContextMenuMgr/Frontend` 的 `StartWithWindows`、`ShowTrayIcon` 及旧 `…/CurrentVersion/Run` 的 `ContextMenuManagerPlus.TrayHost` 为宿主策略。`HKU/<SID>/Software/Classes`、Win11 `Shell Extensions/Blocked`、经典模式键、ShellNew 排序/ACL、OpenWith visibility、Office 图标、增强/详细编辑规则写入均含普通配置或恢复依据；同时按真实 HKLM/HKU 和 view 保留物理来源。 [AutoStart](../ContextMenuMgr.Backend/Services/AutoStartService.cs)、[ShellNew](shellnew.md)、[Win11](windows11-context-menu.md) |

## 权限与原交互用户

| 路径 | 已有抽象与仍需 Windows 验收的边界 |
| --- | --- |
| Pipe 用户上下文 | `RunAsClient` 同步取得真实 SID 与已启用 `INTERACTIVE` 组，退出 callback 后解析名称、客户端 PID/SessionId、ProfileList。严格用户命令无其他用户 fallback，普通扫描可标不完整。后台 fallback 属于独立入口。Portable 跨账户 UAC 必须从可验证的原调用/桌面 token 获得原 SID、SessionId、profile 和已加载 hive，并拒绝证据矛盾；提升账户的 HKCU、用户名、SessionId 或 DTO SID 不能单独作为用户身份。 [Resolver](../ContextMenuMgr.Backend/Services/BackendUserContextResolver.cs)、[权限与 IPC](process-and-privilege-flows.md) |
| 物理 hive/view | 显式 HKU 访问与大部分 catalog/Win11/OpenWith 读写只需正确 hive、RegistryView 和 ACL；OpenWith、Win11 Blocked 及 ShellNew 使用原生视图，classic 及脚本还须按操作核对默认/WOW64 视图。`FileTypeSceneMenuService` 无认证参数的关联检查、Frontend 字典的直接 HKCU 读、注册表/目录打开及前端缓存 SID 都需要在跨账户提升下回查。 |
| 受保护写入 | `ScopedRegistryPrivileges` 临时退出 impersonation、复制私有 token 并启用 `SeTakeOwnershipPrivilege/SeRestorePrivilege`，跟踪 absent/denied/enable；机器 ShellVerb 窄路径只取得必要 rights，核验所有者、继承和 ACL 恢复。管理员组不能证明上述权限存在。ShellNew 独立 ACL/backup restore 路径还涉及 `SeBackupPrivilege`/`SeSecurityPrivilege`，需分别验证，保留取消、失败补偿和原 ACL。 [Privilege scope](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Backend/Services/ScopedRegistryPrivileges.cs)、[注册表模型](registry-model.md)、[ShellNew](shellnew.md) |
| ShellNew merged Classes | `FrontendUserClassesRoot` 依赖 Service 的 `WTSQueryUserToken`（LocalSystem/SeTcb），核验 token SID/Session、loaded profile，持 token 与 `RegOpenUserClassesRoot` handle。普通提升管理员不能沿用这条 WTS 路径；G2 需验证原交互 token 和物理双来源、部分扫描、锁和权限不足。 [Merged root](../ContextMenuMgr.Backend/Services/FrontendUserClassesRoot.cs) |
| 包与资料目录 | Packaged COM/ShellNew 以显式 SID 枚举用户包及 Package/AppX manifest；API 对其它用户的访问、稀疏包/更新和不完整发现须用原账户及跨账户分别验证。SendTo/WinX 用用户 context、用户 shell folder 与 profile/local app data；重定向目录、环境变量、`.lnk`/WinX hash 和文件写入权限需真实用户环境。 [Win11](windows11-context-menu.md)、[SpecialMenu](special-menus.md) |
| Explorer、COM 和 ProbeHost | Explorer restart 先验证 SID，再定位原 Session。现有实现只结束同 Session 的 Explorer，返回结束数量，Explorer 是否由系统重新启动须独立验证。普通元数据读取及快捷方式/系统 COM 要核对原用户环境、视图和 apartment；第三方 COM 只在独立 ProbeHost。现有 `Process.Start` 继承 Frontend 启动上下文，未来提升 Portable 须用原交互用户的适当非提升 token 启动 probe，验证临时文件 ACL、架构与回收。TrayHost/登录启动的 WTS/WTS-launch 权限留 Installer。 [Explorer](../ContextMenuMgr.Backend/Services/ExplorerRestartService.cs)、[ProbeHost](deep-analysis-probehost.md) |

## 请求、通知与并发

- **传输与预算。** Web JSON、UTF-8 换行分帧、`CorrelationId` 匹配。普通请求各自开一个 Pipe，连接上限 2 秒，客户端 `Task.Run` 后异步处理；同连接顺序消费，不同连接并行。无全局 FIFO。总体预算由调用者决定（例如快照 20/30 秒，WPS 5 秒，mutation 独立 budget）。客户端取消或断开停止等待，不等价于服务端取消或回滚；server token 主要随 Service 生命周期。异常/缺必填参数是失败响应，响应丢失或超时是结果不确定，需定点读回或显式刷新。订阅另有连接/ACK/断线重连。 [客户端](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Frontend/Services/NamedPipeBackendClient.cs)、[服务端](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Backend/Services/NamedPipeBackendServer.cs)
- **提交与同步。** Catalog 可重入的持久状态门包住整段 Load → Merge → Save；store 的实例门保护文件与 OpenWith section 合并，OpenWith coordinator 有独立门，Registry Write Protection 有转换门，ShellNew 有扫描/写入门及忙/不完整响应。该组合依赖同一宿主共享实例；前后两个进程分别打开同一状态文件会绕过实例门。设置 mutex 和日志 lease 也不能替代 state 数据库单 writer。文件原子替换防截断，不能解决两个提交基于同一旧状态。 [Catalog](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Backend/Services/ContextMenuRegistryCatalog.cs)、[状态存储](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Backend/Services/ContextMenuStateStore.cs)、[SpecialMenu](https://github.com/PLFJY/ContextMenuMgr/blob/ff0d025a199a22355e68d9bf2f0c7fd6f8b01d47/ContextMenuMgr.Backend/Services/SpecialMenuService.cs)
- **提交结果与广播。** 客户端在发送每个请求前生成或保留 `ClientOperationId` 并登记，服务端保持 handler 已设或继承的 ID。广播先于写直接响应，直接写失败仍可收到已提交结果。连接写有 semaphore，服务端逐个投递并清除断开的订阅；OpenWith 和清理广播按认证 SID 限定，客户端还按进程 SID 过滤。其余典型通知有 monitor 隔离成功后的 `ItemDetected`（去重窗口）、`OpenWithChanged`、恢复/foreign-host `ServiceMessage`、`ServiceStopping`。本地操作 ID 负责去重，不提供幂等重试；失败/取消后仍可接收晚到权威成功。外部删除/重建须靠观察及权威查询确认。
- **缓存与界面。** 客户端给查询捕获版本及代次，在途 mutation 覆盖旧扫描；不完整分区可回填最后完整结果，权威缺失 tombstone、清理结果或 reset 会阻止旧扫描重新引入项。按 ops 的 `ItemsRemoved` 与 `NotificationReceived` 驱动页面更新，工作区/页面切到 WPF Dispatcher，跟踪取消和导航代次。普通 mutation 的本地可见结果和跨页面失效必须保留；未来没有持续外部监控时，以用户刷新/主动权威读取观察外部变化。
- **关停。** App 有界等待控制 Pipe/DI，列表缓存有独立 flush；后台取消 service token、等待 monitor，停止 Pipe accept 并等待 ShellNew mutation gate，尚无统一 client task drain。未来直调须保留 UI 非阻塞、等待预算与实际完成的区分、事务门、异常与提交结果、跨页面失效、晚通知和在途关闭规则。 [生命周期](runtime-lifecycle.md)、[前端](frontend-wpf-ui.md)

## 既有覆盖与缺口

已按完整测试项目和 TRX 清单审查，重点范围如下。真实 Windows 临时注册表与隔离 token 测试保留其原覆盖。

| 契约 | 当前测试入口与待验证 |
| --- | --- |
| 状态/恢复/写入竞争 | `ContextMenuStateStoreTests`、`InternalToggleBaselineTests`、`ExternalChangeStateMachineTests`、`ContextMenuMonitoringRulesTests`、`DeletedItemsPurgeTests`、`OfficeSuiteCoexistenceApprovalTests`、`DocumentIconRepairMutationTests`。已有 schema/恢复、baseline、state merge；仍需 legacy Portable 真实 Data 的 same-host/foreign-host、切换账号和旧新进程 writer 排除。 |
| 注册表、ACL、物理来源 | `ProtectedRegistryMutationTests`、`ProtectedRegistryPrivilegeTests`、`RegistryProtectionTransitionTests`、`RegistryProtectionAclTests`、`ShellVerbMutationTransactionIntegrationTests`、`FileTypeBatchPhysicalRegistrationTests`、`ClassicShellExtensionRegistryMoveTests`、`ClassicMutationPackageIsolationTests`、`RecycleBinPinToStartTests`。待验证真实 LocalSystem 与提升管理员（含缺权限）的等价性、失败回滚和旧服务消失后的 ACL。 |
| 种类与 Win11 | `OpenWithRegistrationTests`、ShellNew discovery/physical/lock/order 系列、`PackagedContextMenuDiscoveryTests`、`PackagedShellNewDiscoveryTests`、`Windows11BlockedMutationTests`、Win11 经典菜单、关联安全、增强规则、Shell 子菜单 capabilities/references。覆盖模拟/临时来源、分支与事务；需实际 package user 枚举、原用户 token、Explorer refresh、x86 on x64/arm64 视图及非提升 COM probe 验证。 |
| IPC/UI/生命周期/日志 | `MutationOutcomeTests` 覆盖请求并行/晚通知/响应 write 失败/读回，`FrontendControlClientTests` 涵盖另一条真实激活 Pipe，`ServiceLifecycleTests` 涵盖所有权与事务策略，另有 workspace scope、`MenuListCacheTests`、`RollingLogFileTests` 和 UI 合并选择测试。待验证实际 Service 跨 SID/Session、关闭在途操作、Tray 通知及 WPF Dispatcher 响应性。 |

G0 新增两个永久特征测试。一个以合成 schema-2 非空 JSON 驱动 OpenWith 首次写入并重新打开，守住普通 desired/observed 与删除备份、时间和物理来源。另一个用独立固定 v1 指纹写缓存，再用生产身份计算重开，避免同一个更新后的算法在测试读写两端掩盖旧缓存不兼容。后端 Portable 身份选择与真实恢复仍需集成验证。

## G-1 发布资产与分发基线

G-1 将 `2cc7dc5` 的落盘清理替换为 [Directory.Build.targets](../Directory.Build.targets) 的 MSBuild 筛选。[Build.Common](../Scripts/Build.Common.psm1) 按目标清目录，依次发布 Frontend、Backend、TrayHost，然后仅暂存所需 ProbeHost EXE 与 nlohmann MIT license，`Assert-NoUnneededPublishFiles` 拒绝意外 PDB 和不允许的 satellite。`FilterUnsupportedPublishSatelliteMetadata` 仅 `_IsPublishing=true` 时过滤项目卫星元数据。`FilterDistributionPublishAssets` 在 `ComputeResolvedFilesToPublishList` 后剔除 PDB 与带非允许 culture 的 `.resources.dll`，先于 publish deps 和 SDK `PrepareForBundle`，后者据此生成 `FilesToBundle`。三个宿主 `CopyOutputSymbolsToPublishDirectory=false`、`IncludeSymbolsInSingleFile=false`，SDK 正常开发符号仍生成。允许中性主程序集资源和 `en/en-US/zh/zh-CN/zh-TW/zh-Hans/zh-Hant`，实际只分发源/依赖提供的文化。

**G-1 差异。** `SatelliteResourceLanguages` 对三个宿主是无条件属性，SDK 普通构建的资产解析也消费它。Debug x64 SC 的 `bin/debug_win-x64` 从空属性的 160 个 satellite 降到默认的 28 个，两次均生成 6 个独立 PDB；无 RID 的 Debug FD 两次均为 6 个 satellite、8 个独立 PDB。项目自身的卫星元数据筛选有 publish 条件。另有两个第三方 DLL 原已内嵌 Portable PDB，`CommunityToolkit.Mvvm.dll` 和 `WinRT.Runtime.dll`；七个当前布局均检出，产品程序集及 ProbeHost 无内嵌 Portable PDB。资产筛选保留第三方 DLL 字节，两者也在本次 SDK `FilesToBundle` 诊断集合中，G3 应把这一点纳入实际 bundle 验证。

| 现有目标 | 沿用的布局 |
| --- | --- |
| x86 SC/FD Installer，x86 SC ZIP | 主托管 apphost x86；ProbeHost x86 `0x014C` |
| x64 SC/FD Installer，x64 SC ZIP | 主托管 apphost x64；ProbeHost x64 `0x8664` + x86 |
| arm64 SC/FD Installer，arm64 SC ZIP | 主托管 apphost arm64；ProbeHost arm64 `0xAA64` + x64 + x86 |
| FD AnyCPU Portable ZIP | 使用 `UseAppHost=true`、`PlatformTarget=AnyCPU` 且无 RID。本机三入口 DLL 为 `ILOnly`，三 apphost 实测均为 x64；ProbeHost x86/x64/arm64，普通 Debug 默认 x86/x64 |

相对布局包含三个产品应用、Contracts、deps/runtimeconfig、第三方托管依赖、`Assets/`、`Resources/`、culture 子目录、`ProbeHost/<arch>/ContextMenuMgr.ProbeHost.exe`、`ThirdPartyNotices/nlohmann-json-LICENSE.MIT` 与 `ContextMenuMgr.package.json`。SC 另含 CoreCLR 和 Windows Desktop runtime，FD 依赖适用的已安装 .NET。六个 Setup EXE 外层均为 Inno x86 PE，目标架构由 Inno 配置及内部 payload 确定。Installer 按构建输出 inventory 将产品/运行时文件纳入 Inno，升级只按既定清单和部署模式边界清理，以 `deployment.ini` 记录状态，另有兼容旧布局的恢复路径。 [安装部署](installer-deployment.md)、[构建与发布](build-and-release.md)

[build](../build.ps1) 按目标并行，[Build-Target](../Scripts/Build-Target.ps1) 的 `installer` 处理 3 RID × SC/FD，SC 各追加 ZIP，`portable` 只接受 FD AnyCPU。[manual-release](../.github/workflows/manual-release.yml) pin 源提交与版本、验证 tag 和重复发布，收齐十资产、计算 SHA-256、创建并回读 draft。发布后 [package workflow](../.github/workflows/publish-package-managers.yml) 按 API 实际名称下载并计算 hash，按 prerelease 分渠道，Scoop 只选三种 SC ZIP，winget 只选三种 SC Setup，分别生成和校验。dry-run 仍有下载、校验、工作目录和 diff，真实写入才 push/fork/PR。[GitCode 同步](../Scripts/Sync-GitCodeRelease.ps1) 手动触发，先核验同 tag/commit，镜像已发布资产的名称、大小、可用 hash 及部分补传。详见[包管理器](package-managers.md)及[发布](build-and-release.md)。G5 目标是六个 Installer EXE、六个 RID-specific Portable EXE；G0 沿用十资产矩阵。

GitHub 已发布不可变 Release `v1.8.1`（ID `452588673`，目标 `36f2ac1db1dc08b7e73f00fa016f8682e730ab5b`）早于 G-1。以下是实际资产名称和字节数。四个远端 ZIP 均下载并按 API SHA-256 与长度核验；远端 Installer 数值来自 API。本地 Installer 对应的文件数/字节是 Inno 输入目录，ZIP 对应展开内容。 [GitHub Release](https://github.com/PLFJY/ContextMenuMgr/releases/tag/v1.8.1)

| 资产 | G0 本地字节 | 本地 payload 文件 / 字节 | 已发布字节 |
| --- | ---: | ---: | ---: |
| `ContextMenuMgrPlus-1.8.1-arm64-framework-dependent-Setup.exe` | 10,208,753 | 41 / 40,799,611 | 13,896,859 |
| `ContextMenuMgrPlus-1.8.1-arm64-self-contained-Setup.exe` | 47,770,735 | 297 / 188,727,784 | 52,555,832 |
| `ContextMenuMgrPlus-1.8.1-arm64-self-contained-portable.zip` | 69,351,543 | 297 / 188,727,783 | 79,269,634 |
| `ContextMenuMgrPlus-1.8.1-framework-dependent-portable.zip` | 13,075,451 | 44 / 40,976,473 | 13,552,263 |
| `ContextMenuMgrPlus-1.8.1-x64-framework-dependent-Setup.exe` | 10,051,078 | 40 / 40,299,375 | 12,641,006 |
| `ContextMenuMgrPlus-1.8.1-x64-self-contained-Setup.exe` | 53,095,055 | 297 / 176,240,138 | 56,645,131 |
| `ContextMenuMgrPlus-1.8.1-x64-self-contained-portable.zip` | 74,165,519 | 297 / 176,240,137 | 81,927,199 |
| `ContextMenuMgrPlus-1.8.1-x86-framework-dependent-Setup.exe` | 9,857,210 | 39 / 39,649,135 | 11,279,319 |
| `ContextMenuMgrPlus-1.8.1-x86-self-contained-Setup.exe` | 48,907,059 | 295 / 166,468,693 | 51,450,855 |
| `ContextMenuMgrPlus-1.8.1-x86-self-contained-portable.zip` | 69,033,862 | 295 / 166,468,692 | 74,686,654 |

迁移基准使用 Scoop 仓库 `841757330da9416375ab0e917aac07efb4dddc57` 的 stable manifest。其 x64 ZIP SHA-256 为 `36808b5a482a4ab9b04d9747375cee25b5a0e4b88173a8c45d942cd4ceac6176`。ZIP 含 435 文件及 x64/x86 ProbeHost，作为有服务的旧版本输入；固定 manifest 的三架构 URL/hash 可复现下载。 [固定 Scoop manifest](https://github.com/PLFJY/scoop-bucket/blob/841757330da9416375ab0e917aac07efb4dddc57/bucket/contextmenumgrplus.json)、[x64 ZIP](https://github.com/PLFJY/ContextMenuMgr/releases/download/v1.8.1/ContextMenuMgrPlus-1.8.1-x64-self-contained-portable.zip)

## 旧 Portable 迁移输入

当前 Portable ZIP 仍使用服务。固定 `ContextMenuManagerPlusService`（已有显式兼容清理旧名 `ContextMenuManagerService`）、注册账户/类型、`ImagePath` 与 `--service`、SCM status/PID/start mode/recovery、已解析实际 EXE/目录/包标识与产品版本，是不同的归属证据。旧启动/退出使用 lifecycle mutex、前端 caller SID/Session 与其它 Pipe/Tray/Frontend 消费者确认，清理还核验目录/文件 identity、reparse 与政策。SCM mark-delete 和最终 absent 分开；MMC/其它句柄可能延迟后者。Scoop stable `contextmenumgrplus`、beta `contextmenumgrplus-beta` 各自 `persist: Data`，互相排斥，`apps/<id>/<version>`、`current` junction 与 `persist/<id>/Data`/版本内 Data junction 应分别识别，数据可能比旧版本目录寿命长。Portable 的 `appId` 和服务名与 Installer 共用，服务名本身不证明归属。 [旧 Portable 启停](runtime-lifecycle.md)、[清理代码](../ContextMenuMgr.Backend/Hosting/PortableServiceCleanup.cs)、[包管理器](package-managers.md)

| G4 情形 | 当前可采集的证据与保留要求 |
| --- | --- |
| 旧服务运行 | SCM PID/实际映像、注册参数、固定路径、manifest、Pipe 和相关 Session 消费者。先确认原版本及归属，采集停止/持久写入终态，防止并发打开 Data；旧策略与 ACL 仍可能生效。 |
| 服务已停 | SCM 配置/账户/路径、文件和 manifest、Data markers、logs/policy 仍可读，PID/连接证据缺失；停止本身不能证明可卸载或 ACL 已恢复。 |
| 注册残留且 EXE 缺失 | 路径字符串、启动模式、Data/persist/日志、包管理器元数据可旁证，进程及文件身份不可复核；保留归属未知的分支。 |
| Installer 或不同副本拥有服务 | 对照注册与实际 EXE、包标识、目录及进程证据。Installer 与其它非相关注册/TrayHost 应保留；不按固定服务名或当前 Portable 目录删除。 |
| Portable 已搬动 | SCM 指向旧位置，现有 Data/指纹与备份记录可能仍有效，但路径不是归属凭据；核对旧绝对 `.reg`、脚本/快捷方式引用及当前主机。 |
| Scoop 已切换 `current` | 分别解析旧 `ImagePath`、版本目录和 junction 目标；持久 `Data` 可能正被两版本引用。不要把 `current` 解析结果当作已注册服务的历史目标。 |
| Scoop 已清理旧版本 | 版本目录/EXE 可能无法验证；保留 SCM 配置、persist、已知渠道 manifest/digest 与日志，处理证据不足。Data junction 不等于可删除源目录。 |
| 保护 ACL 残留 | 核实保存策略、受影响的物理 hive/view、当前 ACL 与原恢复依据。在无活跃服务和缺设置时也验证 ACL；不得套用递归解锁、删除普通 ShellNew lock 或改变 GUID Block 等菜单配置。 |

## G1 入口与后续验收

1. 以本表和数值 enum/DTO 为核对依据，逐命令保留现有成功/拒绝、完整性、确认删除、缓存失效、通知关联及提交顺序。为无处理/拒绝命令保留现有响应，旧 API 退出另作兼容决定。明示 `SetDetailedEditRuleValue` DTO SID 的现有边界和 `GetFileTypeBatchItemState` 广播特例。
2. 提取顺序以 Installer 的现有 Pipe 为验收路径。业务操作依赖显式上下文，SCM/WTS/通知订阅/监控/保护留在宿主 wiring；区分 OpenWith 普通编辑观察、显式授权与后台轮询。状态库使用单一协调 writer，维持 catalog/store/独立 section 的提交与恢复契约。复跑 G0 自动套件并解释每个新增失败/跳过变化。
3. G2/G4 集成矩阵覆盖同账户提升、标准用户输入不同管理员凭据、锁屏/切换/RDP/未加载 hive，LocalSystem 与管理员权限 present/enabled/denied，普通 registry views、Win11 包和 ShellNew discovery，定点复读、晚通知/并行/关停、所有权不确定、Scoop junction/版本切换及残留 ACL。以真实原用户非提升 token、三种 ProbeHost PE 和实际 COM 激活为探测验收。
4. G3/G5 对照实际十资产，三架构 SC/FD 与 Stable/Beta 分开，查 bundle 输入、嵌入调试目录、许可、资源与运行时，核验 clean/增量/并行 publish。PowerShell 5.1/pwsh 的参数绑定/含空格路径、`ConvertFrom-Json` 单对象及数组、实际文件名/digest、dry-run 与写入路径、token 权限、短 workspace/sparse checkout/长路径、临时输出隔离均独立核对。远端发布/CLA/审核与本地生成是独立验收点。

## G0 验证记录

Windows 11 x64（OS build `26300`）、.NET SDK `11.0.100`、测试项目 TFM `net10.0-windows10.0.17763.0`、PowerShell `7.6.9`、MSVC `14.52.37025`、Inno Setup `6.7.3`。输出位置为 Git 忽略的 `artifacts/g0-baseline/current/`，含 TRX、控制台/构建日志、Release API 快照、固定 Scoop manifest、ZIP 与 `inventory/*.csv` 的相对路径、字节、SHA-256、PE Machine/CorFlags 及嵌入 PDB 标记。产品没有启动，本次证据来自源码、专项测试和实际构建文件。

| 层次 | 执行结果 |
| --- | --- |
| 静态 | 对照 66 个 enum 与 66 个表行、源码链接、调用者及 host hooks；核对序列化、物理路径、SDK target 顺序、工作流渠道和升级脚本。 |
| Debug 全量测试 | 原始基线 550 通过、4 跳过、0 失败，共 554，50 个测试类。G0 加测试后 552 通过、相同 4 跳过、0 失败，共 556。跳过项为 `IsolatedTokenWorker`（由父测试在子 testhost 执行）、`ConcurrentAndFailedScopes_LeaveProcessAndCallerTokensUntouched`、`ProtectedFallback_PreservesSecurityAndRollbackProvenance` 和 `PendingReviews_UserAndMachineRegistrationsWithSameNameStaySeparate`（需隔离的管理员/LocalSystem testhost）。沙箱首次运行在 CLI telemetry registry 权限处失败；关闭 telemetry 并用本机 Windows 环境得到上述结果。 |
| 实际 Release | 七个 `Build-Target.ps1` 目标在各自干净 publish 目录、并行度 2 下均返回 0。七个 payload 及四个本地 ZIP 无独立 PDB、无不支持的 satellite；SC 有 CoreCLR/桌面运行时，FD 无 CoreCLR；三入口 apphost 与 ProbeHost 架构、必需产品文件及 license SHA-256 已检查。Frontend/TrayHost 的英语 `Strings.resx` 随中性资源进入主程序集，两种中文卫星保留。 |
| G-1 父版本比较 | 用同机工具链单独从 `2cc7dc5` 构建 Release x64 SC。两版筛后路径集合相同，均 297 文件、176,240,138 字节。六个重新构建的产品二进制哈希有差异（四个托管 DLL、两个 ProbeHost），其它 291 个文件哈希相同；此比较建立布局和依赖保留基线。 |
| 普通 build 与增量 | 分别构建 Debug FD 和 Debug win-x64 SC，每种跑默认和空 `SatelliteResourceLanguages`。另以 Windows PowerShell 5.1、原 x64 FD 中间目录重复 Release publish，仍生成同一 payload 路径集合，40 文件中仅 `ContextMenuMgr.package.json` 字节不同，5.1 的 `-Encoding UTF8` 加 BOM，解析值仍为 `Installer`。 |
| Bundle 输入 | 对 Release win-x64 SC Frontend 执行到 SDK `PrepareForBundle`。260 个条目无独立 PDB，26 个卫星只来自 `zh-CN/zh-TW/zh-Hans/zh-Hant`。此项覆盖现有过滤的 bundle 输入，尚未运行未来 Portable bundle。 |
| 包管理器与外部 | 两个 pwsh 离线 fixtures 通过，固定 Scoop stable manifest 通过 validator，三组 URL/hash 对上实际已下载 ZIP。Windows PowerShell 5.1 跑包管理器 fixture 在继承的 `New-WingetManifest.ps1` 中文 UTF-8 无 BOM 处解析失败，当前 workflow 使用 pwsh。未写入 Release、GitCode、Scoop 或 winget。 |

下列命令以仓库根为工作目录。Release 单目标命令按表替换参数，`anycpu` 对应 `portable`。实际对照使用分开的输出目录，`-LogPath` 保存每目标 transcript。

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$r = Join-Path (Get-Location) 'artifacts/g0-baseline/current'
dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug --logger 'trx;LogFileName=baseline-unmodified-debug.trx' --results-directory $r
dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug --logger 'trx;LogFileName=g0-debug.trx' --results-directory $r
pwsh -NoLogo -NoProfile -File .\Scripts\Build-Target.ps1 -Kind installer -Configuration Release -Platform win-x64 -DistributionMode self-contained -PublishRoot "$r/publish" -DistRoot "$r/dist" -LogPath "$r/installer-win-x64-self-contained.log"
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File .\Scripts\Build-Target.ps1 -Kind installer -Configuration Release -Platform win-x64 -DistributionMode framework-dependent -PublishRoot "$r/publish" -DistRoot "$r/incremental-dist" -LogPath "$r/incremental-x64-fd.log"
pwsh -NoProfile -File .\Scripts\PackageManagers\Test-PackageManagerScripts.ps1
pwsh -NoProfile -File .\Scripts\Test-Sync-GitCodeRelease.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Scripts\PackageManagers\Test-PackageManagerScripts.ps1
```

开发对照命令为 `dotnet build .\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj -c Debug --artifacts-path $d "-p:BaseOutputPath=$d\bin\"`，每种有/无 `-p:SatelliteResourceLanguages=`，SC 对照另加 `-r win-x64 --self-contained`。SDK 诊断为 `dotnet msbuild .\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj -restore '-t:Build;PrepareForPublish;ComputeResolvedFilesToPublishList;PrepareForBundle' -p:Configuration=Release -p:RuntimeIdentifier=win-x64 -p:SelfContained=true -p:PublishSingleFile=true -p:_IsPublishing=true -p:SkipProbeHostArchitectureBuild=true "-p:ArtifactsPath=$d" "-p:BaseOutputPath=$d\bin\" -getItem:FilesToBundle '-getProperty:IncludeSymbolsInSingleFile,CopyOutputSymbolsToPublishDirectory'`。

仍需按 G1 入口所列矩阵验证真实 SCM、跨账户 UAC、多 Session、Explorer、包发现、Tray/通知、ACL 恢复、旧新 Data 并发排除和 Scoop 切换。还需 on-device x86/arm64 与真实 Inno 安装/升级、实际 bundle、端到端 Stable/Beta 发布及包管理器流程。上述本地字节清单与测试结果不包含这些运行时或平台验收。

## G1 实现与验证

Core 是 `net10.0-windows10.0.17763.0` 类库，依赖 Contracts 和原有 Windows 托管依赖。Backend 引用 Core 并保持单个状态、备份、保护和 host identity 实例。`BackendCore` 以这些实例组装 catalog、SpecialMenu、OpenWith、Win11 和文件类型服务，dispatcher 和 monitor 共享这一图。后台轮询调度及 WTS 枚举留在 Backend，OpenWith 单轮协调与普通编辑仍复用同一 coordinator。ShellNew 从宿主取得经过原 SID/Session 检查的 merged Classes 句柄，身份指纹来源仍由原交互 fallback 提供。 [模块与依赖](architecture-overview.md)

Frontend 的 `IBackendClient` 由 [BackendClient](../ContextMenuMgr.Frontend/Services/BackendClient.cs) 实现。它管理操作 ID、错误、缓存和通知语义，[NamedPipeBackendTransport](../ContextMenuMgr.Frontend/Services/NamedPipeBackendTransport.cs) 管理帧、请求连接、订阅与释放。服务端的 [BackendRequestDispatcher](../ContextMenuMgr.Core/Execution/BackendRequestDispatcher.cs) 接收惰性可信上下文，复用 preflight、覆盖率、命令、回包和提交后通知构造。SCM、TrayHost、自启动、Explorer 和旧 Portable 退出仍由宿主处理。 [权限与 IPC](process-and-privilege-flows.md)

### 验证证据

从干净的 `ff0d025` 工作树开始。使用 Windows 11 x64、.NET SDK `11.0.100`、PowerShell `7.6.9` 与本机 C++/Inno 工具链。TRX、构建 transcript、逐命令分发表、资产及相对文件哈希放在 Git 忽略的 `artifacts/g1-verification/`，G0 文件证据保留在原目录。

| 检查 | 结果 |
| --- | --- |
| 源码与依赖 | 66 个 enum 值和 DTO 不变。52 个 Core 路由、12 个宿主路由、2 个原默认拒绝与 G0 一致。Core 的项目引用只有 Contracts。Frontend/TrayHost deps 无 Service/Core，Service deps 声明 Core。 |
| 逐步 Debug 专项 | G1.1 通过 106 项、跳过 1 项；G1.2 通过 170 项、跳过 1 项；G1.3 通过 81 项、跳过 1 项；G1.4 通过 128 项。新增测试覆盖传输失败/取消后迟到成功、真实请求与订阅 Pipe 及释放、SendTo 物理读回与缺失、惰性 caller、覆盖率、结构化错误、共享 state gate 和批量读回通知例外。 |
| Debug 全量 | 最终 `g1-debug-final.trx` 为 564 通过、4 跳过、0 失败，共 568 项。保留全部 556 个 G0 用例并新增 12 个，跳过项与 G0 完全一致。首次并行构建期间的全量运行有一项旧 `RollingLogFileTests` 报子进程 exit 1，在未改源码的 `ff0d025` 中单测复现相同失败。后续诊断复跑及最终全量通过，具体触发原因尚未确认。 |
| Release 与 Beta | 原七个 Release 目标生成原名十资产，x64 SC Beta 另生成带 `1.8.1-Beta+ff0d025` 的 Setup 和 ZIP。六个 Release Installer 追加 Core 回读校验后重建成功，复用中间目录的 x64 FD 载荷 41 文件哈希全部一致。 |
| 发布文件检查 | 七个 Release 目录和四个 ZIP 相对 G0 均只新增 `ContextMenuMgr.Core.dll`，Release DLL 为 1,000,960 字节。其余相对路径集合一致；Service 拆分后缩小，发布载荷总量比 G0 少 6,705 至 7,217 字节。含 Beta 在内，Core/应用架构、ProbeHost 三种 PE 布局、许可、GuidInfosDic 和中英文资源均核验。无独立 PDB 或不支持的卫星程序集，G0 的两个第三方内嵌 PDB 所在 DLL 字节保持一致。独立 Core publish 也通过筛选检查。 |
| Installer 文件验证 | ISCC 编译日志显示 Core 进入安装载荷，生成的 `IncomingApplicationFiles` 记录每个目标的实际 Core SHA-256，runtime 清理名单不包含 Core。 |
| 已发布布局运行 | 从本地 Release x64 SC Portable ZIP 隔离解包后，Service EXE 执行 `--validate-enhance-localization-selection` 返回 0，证实该入口加载 Core。该入口在初始化服务前退出。 |
| 包管理器脚本 | PowerShell 7 的 package-manager 和 GitCode fixtures 通过。PowerShell 5.1 仍在原 `New-WingetManifest.ps1` 中文 UTF-8 无 BOM 处解析失败。 |

复现命令在仓库根运行。对单目标替换 `Kind`、`Platform`、`DistributionMode`、配置与输出根。Release 七目标使用独立目标目录并行度 2，Beta 使用单独根目录。

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$r = Join-Path (Get-Location) 'artifacts/g1-verification'
dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug --logger 'trx;LogFileName=g1-debug-final.trx' --results-directory $r
pwsh -NoLogo -NoProfile -File .\Scripts\Build-Target.ps1 -Kind installer -Configuration Release -Platform win-x64 -DistributionMode self-contained -PublishRoot "$r/Release/publish" -DistRoot "$r/Release/dist" -LogPath "$r/Release-installer-win-x64-self-contained.log"
dotnet publish .\ContextMenuMgr.Core\ContextMenuMgr.Core.csproj -c Release --no-self-contained --artifacts-path "$r/core-independent-build" -o "$r/core-independent-publish"
pwsh -NoProfile -File .\Scripts\PackageManagers\Test-PackageManagerScripts.ps1
pwsh -NoProfile -File .\Scripts\Test-Sync-GitCodeRelease.ps1
Expand-Archive -LiteralPath "$r/Release/dist/ContextMenuMgrPlus-1.8.1-x64-self-contained-portable.zip" -DestinationPath "$r/backend-cli-smoke"
& "$r/backend-cli-smoke/ContextMenuManagerPlus.Service.exe" --validate-enhance-localization-selection
```

### G2 入口与现场限制

G1 交付了可供 G2 复用的客户端与菜单分发边界，并标出原交互 SID/token 与 HKU/view、ShellNew merged Classes、跨账户缓存身份、请求取消与线程调度、ProbeHost 非提升 token、详细编辑可信目标绑定等风险。G2 源码适配和专项自动化结果见下文；真实跨账户、Explorer、COM/ProbeHost 和注册表集成仍待验证。本次环境未提供隔离的 SCM 安装测试机；LocalSystem、多 Session、Installer 安装升级、Portable ZIP 服务启停和 x86/arm64 真机执行仍待验收。发布及包管理器证据限于本地产物和离线 fixtures。 [详细编辑授权缺口](process-and-privilege-flows.md#pipe-格式权限与演进)

## G2 实现与验证

### 宿主选择与组合

`BackendHostingMode` 是编译期属性，缺省 `Service`；只有显式 `-p:BackendHostingMode=InProcess` 才编入本地宿主代码、选择 Portable package kind 和 `app.in-process.manifest`（`requireAdministrator`）。不能由设置文件、Service EXE 是否存在或旧 Portable 的 package kind 切换宿主。Service 与历史 Portable ZIP 的 build-only Backend/TrayHost staging 保持 Service；In-process 前端引用 Core 并不引用/复制 Service 和 TrayHost payload。

本地 `App` 在 Settings、RuntimePaths 和 DI 初始化前运行 `InProcessBootstrap.Prepare`。它验证 Data 根、用用户确认的普通 SCM Stop 暂停固定 Service、复核停止状态，然后创建 `PortableInteractiveUser`。它不卸载或重配 Service；每次后续请求及持久写入边界再次检查 Service 状态。`InProcessBackendRuntime` 一次性拥有该用户、Core/stores 和 transport；请求经现有 `BackendClient`、operation ID、dispatcher/`BackendRequestContext`、共享通知策略执行。host router 只处理 Ping/本地订阅 ready、日志级别、原 Session Explorer 重启和数据 ACL 诊断；服务生命周期、TrayHost、自启动、保护策略、approval 和后台查询显式失败。路由清单是显式枚举 switch，默认拒绝未知命令。

### 身份、用户范围和权限

本地用户身份来自当前 Session 的 Shell window → Explorer process → primary token，并以同 Session WTS 登录用户 SID、INTERACTIVE、SessionId、medium integrity、非提升/非 UIAccess、加载 hive、profile 目录及二次 Shell window 检查验证。不同管理员账户 UAC 不会被当作目标用户；无法确认就阻止启动。profile/known folders、host fingerprint、cache 分区、Detailed Edit SID、用户 hive、合并 Classes view、环境变量展开以及需要普通交互的 Explorer/URL/注册表子进程使用这一已保留身份。ShellNew、文件类型分析、经典菜单/级联菜单元数据、Win11 CommandStore、SendTo 图标、DragDrop/GUID 元数据和旧 IE 用户菜单通过 host delegate/显式 SID 解析原用户；DragDrop 等机器级写入明确指向 HKLM Classes。Service 继续走原实现。跨账户 UAC 和系统实际 HKCR precedence 仍需 Windows 集成验证。

Frontend 普通菜单操作仍按原注册表 mutation 和 read-back 事务执行；只有 continuous monitor / interception 不启动。catalog snapshot、desired/observed、删除/恢复、GUID block、ShellNew 持久锁、OpenWith 实体枚举与显式管理、Win11、SendTo/WinX、IE 菜单、图标修复和备份保留。OpenWith coordinator 保留以共享普通交易与状态，In-process 不启动 poll，不展示队列/审核，不运行审批刷新。G4 只在确认接管匹配的旧 Data 时转换可读回的旧审批；持续保护 ACL 和无法核实的记录保留，受影响的物理写操作拒绝并提示核查。固定 Service 停止但保持注册，不修改其生命周期策略。

**剩余用户 Classes 验证限制。** Core 对用户敏感的 shell/CLSID 元数据已将保留 token 打开的合并 Classes root 传入经典菜单扫描、级联菜单、Win11 CommandStore、SendTo 图标、DragDrop 和 GUID Block；缺少原用户 root 时这些必需的扫描/元数据调用失败关闭，SendTo 的可选图标则回退而不读提升账户 HKCR。Service/default 调用保留进程合并视图语义。DragDrop 物理机器数据与变更显式使用 HKLM Classes。源码路径已隔离，但实际 `RegOpenUserClassesRoot` precedence、同账户/跨账户 UAC 下的覆盖解析和每项物理写入仍未在 Windows 集成环境验证，不能据此宣称完整跨账户功能等价。IE 用户菜单使用原 SID 的 HKU 路径；Service 编译仍保留当前 `Registry.CurrentUser` 路径。详见[进程与权限](process-and-privilege-flows.md#G2-in-process-portable-身份边界)。

`InProcessBackendTransport` 在 transport gate 内拒绝新 admission，已接收请求独立并行；caller cancellation 只结束等待，不取消已接收后端事务。成功响应和提交后通知仍按共享 dispatcher 策略关联；通知 listener 异常被隔离。mutable 请求、响应及通知的集合在交界处复制。关闭先停止 admission，drain 已接收工作，释放 runtime/user token；App 最多等待 15 秒并在超时时记录未确认状态，不发 Service shutdown/Portable-exit 请求。Deep Analysis 使用同一已验证用户的非提升 primary token；每请求私有输出目录、reparse 检查和 4 MiB 结果上限防止高权父进程直接激活第三方 COM。

### 构建与复现

G2 本地多文件验证命令：

```powershell
dotnet build .\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj -p:BackendHostingMode=InProcess -c Debug
dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -p:BackendHostingMode=InProcess -c Debug --no-restore --filter FullyQualifiedName~InProcessBackendTransportTests
dotnet build .\ContextMenuMgr.Backend\ContextMenuMgr.Backend.csproj -c Debug --no-restore
dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug --no-restore
```

运行必须是隔离验证机中由用户明确启动的提升程序，不作为普通开发/F5 启动；使用全新独立目录和合成 Data。不要在开发者实际菜单上执行回归 mutation。G2 不改 Release 目标、十个公共资产或 package-manager 发布。

### 验证结果与未证明事项

结果、命令日志及 TRX 保存在忽略目录 `artifacts/g2-verification/`；它们不是发布产物。当前 x64 Windows/SDK 的自动化检查、全量测试、发布构建、应用启动、生产注册表 mutation、真实 UAC/SCM 和 COM 隔离分别记录如下：

| 证据类型 | 结果 |
| --- | --- |
| 源码审查 | 编译选择、请求路由、原交互 token、用户 Classes、普通编辑与后台 capability 边界由上述当前代码定义；Service 的既有组合仍编译通过。 |
| Debug 构建 | In-process Frontend/Core/Contracts x64 通过（74 analyzer warnings、0 errors）；Service Backend/Core 及最终 Service Frontend 构建通过（0 warnings/errors）。实际提取 In-process EXE 的 RT_MANIFEST，确认 `requireAdministrator` 和 `uiAccess=false`。该布局含 Core/Contracts、x86/x64 ProbeHost 和当前产品中文卫星，无 Service/TrayHost EXE；Debug 保留 3 个应用/Core/Contracts PDB 符合开发符号行为。 |
| In-process Release 矩阵 | 六个独立 `dotnet publish`：RID x86/x64/arm64 × SC/FD，均为多文件；每个实际 EXE 提取 RT_MANIFEST 均符合 requireAdministrator，apphost PE 与 RID 一致。最终源码重建后，x64 SC 288 文件，x86/arm64 SC 各 287，三 FD 各 25；全部含 Core/Contracts、x86/x64/arm64 ProbeHost，无 Service/TrayHost、独立 PDB 或不支持卫星。Release 编译重建并核验三种 ProbeHost PE。 |
| 公共 Release 矩阵 | `Scripts/Build-Target.ps1` 的七个旧目标均以最终源码成功重建，含三个 SC Installer 附加 ZIP，共十个资产。与 G1 `artifacts/g1-verification/Release/publish` 对比，七个发布目录的相对文件路径、文件数逐一完全相同（SC x64/arm64 298、x86 296；FD x64 41、x86 40、arm64 42、AnyCPU 45），无独立 PDB/不支持卫星。PE 检查确认各 RID 前端/Service/TrayHost 预期机器类型相同；AnyCPU apphost 当前为 x64，三个 ProbeHost PE 分别为 x86/x64/arm64。 |
| 公共资产名与大小 | 十个确切文件名及大小见下表；名称、矩阵与 G1 相同，大小为最终源码本次本地构建值。 |
| Beta 与增量 | x64 SC Beta target 成功，生成 `1.8.1-Beta+a7e202e` 本地 Setup/ZIP；该 hash 是本轮未提交代码前 HEAD，不是待发布构建标识。FD AnyCPU Release 在同一隔离输出目录连续运行两次成功，最终 ZIP 13,093,842 字节。仅本地验证，无外部发布。 |
| Service 全量自动化 | `dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug --no-restore --logger "trx;LogFileName=g2-service-final.trx" --results-directory artifacts\g2-verification`：564 通过、4 跳过、0 失败，共 568；与 G1 用例结果相同，实际 Named Pipe 覆盖仍运行。 |
| In-process 自动化 | `dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -p:BackendHostingMode=InProcess -c Debug --no-restore --filter FullyQualifiedName~InProcessBackendTransportTests`：最终源码 7 通过、0 跳过/失败。包含命令能力完整清单、结构化拒绝、共享 dispatcher/通知、取消后 drain、DTO 集合隔离、原用户 SID 通知过滤及文件类型分析 Classes SID。整套测试若以该全局属性运行则 481 通过、4 跳过、90 失败：现有 Service/Frontend 测试未启动本地用户 bootstrap，却在 `RuntimeHosting.IsInProcess` 下访问其用户 token；部分状态用例也使用了不带 Portable host identity 的历史 fixture。不能把这轮当作测试通过，G2 需按专用 In-process fixtures 扩充覆盖；为覆盖两宿主，全量 Service 套件另行通过。完整 In-process 结果 `g2-inprocess-full.trx` 和最终专项 `g2-inprocess-focused-final3.trx` 在验证目录。 |
| Windows 集成 | 未运行提升 WPF app、真实 HKU/Registry view、Explorer restart、SCM 归属、交叉账户 UAC、RDP/多 Session、Windows 11/COM 或第三方 ProbeHost 激活；禁止从本地 build/合成测试推断通过。 |
| 安全/分发限制 | `VerifyDataRoot` 仅允许稳定/Beta 已知 Scoop identity 下，version `Data` junction 精确指向同一 Scoop root 的 `persist/<id>/Data`，并验证持久目录链自身没有 reparse point；其它 Data reparse point 拒绝。真实 Scoop current/persist 布局尚未集成验证。Core 元数据 HKCR/HKCU 的剩余边界见前述限制；管理员相对 LocalSystem 缺少的注册表操作能力仍需实际按 API/权限逐项验收。 |

| 公共 Release 资产 | 字节数 |
| --- | ---: |
| `ContextMenuMgrPlus-1.8.1-x64-self-contained-Setup.exe` | 53,105,758 |
| `ContextMenuMgrPlus-1.8.1-x64-self-contained-portable.zip` | 74,184,254 |
| `ContextMenuMgrPlus-1.8.1-x64-framework-dependent-Setup.exe` | 10,051,408 |
| `ContextMenuMgrPlus-1.8.1-x86-self-contained-Setup.exe` | 48,915,612 |
| `ContextMenuMgrPlus-1.8.1-x86-self-contained-portable.zip` | 69,052,486 |
| `ContextMenuMgrPlus-1.8.1-x86-framework-dependent-Setup.exe` | 9,875,551 |
| `ContextMenuMgrPlus-1.8.1-arm64-self-contained-Setup.exe` | 47,778,948 |
| `ContextMenuMgrPlus-1.8.1-arm64-self-contained-portable.zip` | 69,370,270 |
| `ContextMenuMgrPlus-1.8.1-arm64-framework-dependent-Setup.exe` | 10,209,750 |
| `ContextMenuMgrPlus-1.8.1-framework-dependent-portable.zip` | 13,094,057 |

G3 当前源码交付和本机证据见下方“G3 单文件 Portable”。六种 RID/SC-FD 单文件 bundle 已生成并检查，但官方 .NET bundle native extraction trust boundary 仍是公开 elevated 使用的 release blocker。跨账户 HKCR/用户 Classes 物理来源、Scoop current/persist junction、不同管理员凭据 UAC 后原用户 hive/Explorer/非提升 ProbeHost 仍须 Windows 集成验证。G4 使用确认后的正常 SCM Stop，不判定服务归属、不卸载或重配服务；其 SCM/UI、旧前端隔离和 Data/ACL 行为的自动化结果与未完成的隔离 Windows 验收见下文。

### G2.1 本地宿主回归验证

Detailed Edit 以原用户身份绑定 HKCU/HKU，HKLM 请求省略用户 SID。Notepad++ 的两个 HKCR 设置先核对合并视图与物理来源，再将写入绑定到原用户或机器 Classes。验证使用实际内置字典和隔离的注册表子树。[目标绑定与 IPC](process-and-privilege-flows.md#G2-in-process-portable-身份边界)

本地 transport 投递共享 Dispatcher 的提交后订阅通知。客户端收到取消后仍可应用迟到提交，缓存和订阅事件按 operation ID 去重。SendTo 用例通过真实客户端和 Dispatcher 修改临时文件，分别覆盖取消后提交、提交通知发出时取消、普通成功和失败。批量清理用例核对 SID、删除记录时间和异常订阅者。ProbeHost 的故障用例在请求落盘后模拟启动异常，核对失败响应和操作目录清理。[ProbeHost 生命周期](deep-analysis-probehost.md)

命令日志、TRX 和相对发布清单位于忽略的 `artifacts/g2.1-verification/`。代表性 x64 FD Release 目录含 25 个文件，共 36,918,090 字节。apphost 为 x64，清单为 `requireAdministrator`、`uiAccess=false`。x86/x64/arm64 ProbeHost 的 PE 类型分别为 0x014C/0x8664/0xAA64，保留 nlohmann/json 许可证。未发现 Service/TrayHost 入口、独立 PDB 或非允许卫星。真实跨账户 UAC、Windows Classes 优先级、Explorer 重启及非提升 ProbeHost COM 激活继续作为独立 Windows 验收。

本机 AMD64 Windows 10.0.26300、.NET SDK 11.0.100 的验证命令如下。两个增量 Debug 构建各报告 0 警告、0 错误。Release 发布日志有 72 条分析器及编译器警告记录，包含 WPF 临时项目和主项目的重复诊断，发布成功。相对文件清单和 G2 的 x64 FD 目录一致，原先自带内嵌符号的两个依赖 DLL 校验值也一致。

```powershell
$tests = '.\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj'
$frontend = '.\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj'
$results = 'artifacts\g2.1-verification'
$focused = 'FullyQualifiedName~InProcessBackendTransportTests|FullyQualifiedName~DetailedEditRuleTests|FullyQualifiedName~DeepAnalysisLifecycleTests'
$shared = 'FullyQualifiedName~MenuListCacheTests|FullyQualifiedName~FrontendControlClientTests|FullyQualifiedName~ContextMenuWorkspaceNotificationScopeTests|(FullyQualifiedName~MutationOutcomeTests&FullyQualifiedName!~OpenWithQueue_RefreshRacesTimeoutsAndLateSignalsCannotLoseOrResurrectReviews)'

dotnet build $frontend -p:BackendHostingMode=Service -c Debug --no-restore
dotnet build $frontend -p:BackendHostingMode=InProcess -c Debug --no-restore
dotnet test $tests -c Debug --no-restore --logger 'trx;LogFileName=service-full.trx' --results-directory $results
dotnet test $tests -p:BackendHostingMode=InProcess -c Debug --no-restore --filter $focused --logger 'trx;LogFileName=inprocess-focused-final.trx' --results-directory $results
dotnet test $tests -p:BackendHostingMode=InProcess -c Debug --no-build --no-restore --filter $shared --logger 'trx;LogFileName=inprocess-shared.trx' --results-directory $results
dotnet test $tests -p:BackendHostingMode=InProcess -c Debug --no-build --no-restore --logger 'trx;LogFileName=inprocess-full.trx' --results-directory $results
dotnet publish $frontend -p:BackendHostingMode=InProcess -c Release -r win-x64 --self-contained false --artifacts-path "$results/release-build" -o "$results/publish-win-x64-fd"
```

Service 全量 566 通过、4 跳过、0 失败。InProcess 专项 21 通过、宿主无关筛选 63 通过，两者均无跳过或失败。Service 全量和 InProcess 专项的测试编译日志分别有 84 和 86 条警告记录。扩展筛选额外运行 OpenWith 审核队列的前端用例，复现了 G2 的启动上下文缺失失败，详见 `inprocess-shared-initial.trx`。

InProcess 全量 495 通过、4 跳过、90 失败，共 589。按 TRX 测试全名对比，90 个失败用例与 G2 完全相同。按主要验证责任分类，39 个是 Service 审核、监控或生命周期夹具，42 个依赖 Portable host identity 或使用关联的注册表与持久状态夹具，9 个构造前端或本地路径时缺少交互身份 bootstrap。失败栈也会跨类别，例如审核工作流夹具可能先因为没有 host identity 而失败。逐项分类和首行错误保存在 `inprocess-failure-classification.csv`。本轮新增用例全部通过，现有失败仍保留于全量执行。

## G3 单文件 Portable

`PortableSingleFile=true` 是独立编译/发布选择，只能与 `BackendHostingMode=InProcess` 配合；发布必须给出 `win-x86`、`win-x64` 或 `win-arm64` RID。前端的独立 `ArtifactsPath` 按 Configuration、RID 和 SelfContained 分开，Core/Contracts 仍是普通 class library，不继承 exe-only 发布设置。G3 不改变七个既有 Release target、十个旧公共资产或历史多文件 ZIP；G5 才转换公共分发矩阵。最终布局为单个 `ContextMenuManagerPlus.exe`，Portable `Data` 仍在 EXE 旁，ProbeHost 首次启动永久提取到 `Data/ProbeHost/<arch>/ContextMenuMgr.ProbeHost.exe`。[构建与发布](build-and-release.md#G3-单文件-portable-验证)维护发布命令和属性，[ProbeHost](deep-analysis-probehost.md#G3-单文件-portable)维护提取和启动语义，[运行时数据](runtime-data-and-logging.md#probehost-持久缓存)维护 Data 边界。

**静态资源**：Frontend 将两个 XML 规则字典、应用图标、项目 GPL-3.0-only license 和 nlohmann/json MIT notice 编入产品程序集；Core 把 GUID INI 编入 Core，并由该程序集自身读取。设置页“Licenses and notices”可离线查看完整项目许可证及第三方 notice。普通多文件/Service 构建继续使用原外部资源路径。ProbeHost 明确资源名嵌入 Frontend 程序集；x86 RID 含 x86，x64 RID 含 x86/x64，arm64 RID 含三种架构。Deep Analysis 的单文件分支只解析经校验的 Data 缓存，不回退到外部松散 EXE；其它宿主保留原布局解析。

**提取行为**：启动通过已验证的原交互用户 token 执行 ProbeHost Data 文件操作，保持同一用户在跨账户 UAC 下的 Data 所有权。缓存用固定目录/文件名、SHA-256 与 PE Machine 验证；新内容先写唯一临时文件并 flush，再验证并覆盖替换，启动后和每次调用前均校验。无效架构的提取错误被局部隔离，不阻断普通菜单管理；Deep Analysis 对不可用缓存失败关闭。Data 是持久兼容数据位置，不是对同机有权限用户的信任边界，reparse 检查也不替代目录 ACL；实际 Scoop 持久 junction 与跨账户 UAC 仍待验收。

**受限 runner 首次验证（2026-11-29，SDK 10.0.303；产物、报告及日志在忽略目录 `artifacts/g3-verification/`）**：12 个 G3 focused 测试通过、0 跳过/失败，覆盖字典及许可证资源等价、外部字典不能覆盖嵌入定义、首次提取/不重写、损坏/删除修复、更新替换、只读旧文件导致替换失败时保留原二进制、错误 PE、局部失败、并发初始化、不支持架构，以及单架构 interactive-token Win32 失败不阻断其它架构。测试用已构建程序集资源及合成 PE；没有运行损坏/不可信 ProbeHost。真实 hard-link 和 junction fixture 在受限 runner 创建时均被 Win32 Access Denied 拒绝；这些分支待下述复测。

首次六种组合的 clean publish 均成功，每个目录恰有一个应用 EXE。构建使用 .NET SDK 10.0.303、显式 `AppHostPackVersion=10.0.15` 和已安装本地 apphost packs（本机无对应 10.0.11 apphost pack）；没有在线下载 Native ProbeHost。下表 SHA-256 是最终 EXE 字节，ProbeHost 源来自已通过 PE verifier 的 G2.1 Release 输入，本轮未重新编译 native C++。

| RID | 模式 | 大小（字节） | SHA-256 | Bundle 项数 | ProbeHost |
| --- | --- | ---: | --- | ---: | --- |
| win-x86 | SC | 59,666,039 | `03A690C987B29037E9B13ABDFC4764DEAD8A41D638C1E4B18F29B446C8FA4D57` | 264 | x86 |
| win-x86 | FD | 35,757,011 | `C760754C2598748F1E1B208384C8D3A135633FF5D45E534111A81040297CF993` | 16 | x86 |
| win-x64 | SC | 72,895,342 | `7060489B1CA3BD3AD8D9C8CC3623B30BDBA420DDBBB13D35131D16AEAC0060D6` | 264 | x86, x64 |
| win-x64 | FD | 36,346,835 | `40FFD73527A827F4C654937DD8022B0735CA4711A14A72BB3BCF0D2AB78C9F1E` | 16 | x86, x64 |
| win-arm64 | SC | 58,922,743 | `90C0D458A43A9A48A39B3AC97563E5D6C524DB7D585D87FE47D62B16A035D7C1` | 263 | x86, x64, arm64 |
| win-arm64 | FD | 36,891,607 | `4FED76E3AE563F64A84FD7A23040FBB77BF7A5702A388E5D988B57EA536577E4` | 16 | x86, x64, arm64 |

同一当前源和 RID/SC-FD 参数下另生成了六个 G2 `PortableSingleFile=false` 对照目录；native inputs 是同一组已验证 G2.1 ProbeHost，并按 RID 映射暂存。多文件大小为目录内所有文件的未压缩字节总和，包含 EXE、运行时/应用文件、外部资源及 ProbeHost：

| RID | 模式 | 多文件数 | 多文件总大小（字节） | 单文件大小（字节） | 减少（字节） |
| --- | --- | ---: | ---: | ---: | ---: |
| win-x86 | SC | 285 | 165,123,435 | 59,666,039 | 105,457,396 |
| win-x86 | FD | 23 | 35,684,744 | 35,757,011 | -72,267 |
| win-x64 | SC | 287 | 174,773,626 | 72,895,342 | 101,878,284 |
| win-x64 | FD | 24 | 36,275,080 | 36,346,835 | -71,755 |
| win-arm64 | SC | 287 | 187,320,072 | 58,922,743 | 128,397,329 |
| win-arm64 | FD | 25 | 36,820,364 | 36,891,607 | -71,243 |

FD 合并后的 EXE 略大于松散文件总和，约 70 KB 是 bundler/apphost 与嵌入许可证资源的成本；SC 的 bundle compression 大幅减少目录体积。对照 PE machines 分别为 x86 `0x014C`、x64 `0x8664`、arm64 `0xAA64`。每种对照目录只有一个应用 EXE，ProbeHost 按单文件矩阵架构集合外部暂存。总计和相对文件 inventories 在忽略报告 `artifacts/g3-verification/multifile-comparison.csv`。

`Inspect-G3Bundles.ps1` 直接解析 SDK bundle v6 内容，并读取 bundle 内托管 assembly resources。六个 PE 均匹配目标 Machine、含 `requireAdministrator`/`uiAccess=false`、9 个图标及单个 icon group；嵌入 GPL 项目许可证、MIT notice、字典、Core GUID INI、ProbeHost PE machine/hash 均已核对。Frontend/Core/Contracts 产品程序集均无嵌入 PDB。两个第三方 DLL 与相同 G3 配置的多文件发布逐字节一致；当前解析的 `CommunityToolkit.Mvvm.dll` 含 1 个嵌入 PDB，`WinRT.Runtime.dll` 含 0 个。G0 记录的 WinRT.Runtime 有嵌入 PDB，但 G3 使用的 .NET SDK 10.0.303 当前 Windows SDK 引用程序集与 G2.1 文件不同；bundle 与本轮未合并的对应 SDK 输入 hash 一致，没有对其做剥离或重写。没有根级 PDB、Service/TrayHost/Test payload、松散字典/ProbeHost 或不支持的卫星程序集。SC bundle 包含 Windows Desktop 与 .NET runtime 项；FD bundle 保留 `Microsoft.NETCore.App` 和 `Microsoft.WindowsDesktop.App` runtimeconfig 依赖。Beta x64 FD clean restore/publish 成功：36,569,043 字节，ProductVersion `1.8.1-Beta`，SHA-256 `AB9D74F1F53CC63CAD0ADA4DB1BCC5604EDB59D1BCDC727046F8736B6365EAA1`。x64 SC/FD 在同一隔离输出路径增量 publish 成功、哈希不变；当前源状态独立并行发布也各为一个 EXE，并与顺序 clean SHA-256 一致。每个 fresh restore 出现 1 条 NU1801、1 条 NU1603，每个 publish 重复这两条（NuGet.org 不可达，缓存以 ILLink.Tasks 10.0.15 替代 10.0.11）；本轮各 publish 另有既存 CS0219、CS0414、MVVMTK0045 警告，无编译错误。

首次原生 x86 C++ 重编译被 VS 18 `C1902: Program database manager mismatch` 阻塞；六种 bundle 只复用已有且通过 machine 检查的 native 文件，不能称为 native rebuild 成功。SDK apphost 对 SC bundle native runtime 内容在 managed startup 前解压；bundle 默认 Windows 根路径为 `%TEMP%\.net`，`DOTNET_BUNDLE_EXTRACT_BASE_DIR` 必须由进程启动前设置。没有验证同账户/跨账户 UAC 下此位置的 ACL、所有权及低权限用户是否能篡改，故 elevated 公共运行仍是 **release blocker**。之后用户在主机启动了实际 x64 SC EXE：应用到达 Portable 包检查并正常退出，创建 app-local `Data`/菜单缓存，首次启动永久提取了 ProbeHost x64 (`0x8664`) 与 x86 (`0x014C`) 文件；证据来自隔离发布目录中的前端 normal-shutdown 日志、文件时间/清单和 PE machine 读取。用户随后在 Service 保持 Stopped 时再次启动 x64 SC EXE，并报告应用可以正常启动；用户 PowerShell 当时观察到 Portable PID 46820、Session 1，Service 保持 Stopped。仍未验证无 Desktop Runtime SC、同/跨账户 UAC 安全边界、非提升 ProbeHost COM；真实 Scoop persistence junction 和 hard-link/reparse 自动化也未通过。G2.1 的 Service/InProcess 历史测试计数仍如上文；G3 Service 全量在本机受限环境实际为 315 通过、4 跳过、251 失败，InProcess focused 为 16 通过/5 失败、共享筛选为 52 通过/11 失败，失败分类与环境原因见下文。离线命令 `pwsh .\Scripts\PackageManagers\Test-PackageManagerScripts.ps1` 和 `pwsh .\Scripts\Test-Sync-GitCodeRelease.ps1` 均通过，未执行远程写入。旧七个公开 Release target 在首次验证时因 NuGet 离线和 native C1902 未完成。不能据此进入 G5 或将单文件包视为可公开安全运行。

**构建属性防护**：单文件发布要求显式指定 Windows RID；MSBuild 检查也拒绝 SDK 自动推断的当前主机 RID。实际验证中未提供 RID 时目标失败，显式 `RuntimeIdentifier=win-x64` 时检查通过，`BackendHostingMode=Service` 与单文件组合被拒绝。六种矩阵及 Beta 的 fresh restore 各有 1 条 NU1801/NU1603，publish 每次各重复 2 条；另有既存编译器/Toolkit 警告，均无编译错误。NuGet.org 无法访问，ILLink.Tasks 解析到缓存的 10.0.15，而项目下限为 10.0.11。

**既有回归套件（受限 runner 首次重跑）**：Service 全量命令为 `dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug -p:UseSharedCompilation=false -m:1 --no-restore --logger 'trx;LogFileName=g3-service-full.trx' --results-directory artifacts\g3-verification\tests`，结果 315 通过、4 跳过、251 失败，共 570。TRX 聚合为 192 个 registry/file access denied、31 个隔离文件系统原子 rename 错误、3 个 token/privilege integration 错误、25 个其它状态/缓存/日志/断言失败。失败栈集中在 `HKCU`/`HKU` fixture 写权限、临时隔离卷文件替换和 sandbox 令牌限制；旧 G2.1 同套 Service 历史记录是 566 通过、4 跳过、0 失败。当前受限环境的差异不是通过改测或跳过隐藏，不能声称本轮 Service 全套通过，也无法仅凭环境失败证明不存在任意代码回归。

In-process focused 使用历史筛选 `InProcessBackendTransportTests|DetailedEditRuleTests|DeepAnalysisLifecycleTests`：16 通过、5 失败，5 个均为 Detailed Edit fixture 创建 `HKCU\Software\ContextMenuMgr.Tests` 子键时 Access Denied；其余传输/Deep Analysis 用例通过。宿主无关筛选（`MenuListCacheTests|FrontendControlClientTests|ContextMenuWorkspaceNotificationScopeTests|MutationOutcomeTests`，按既有 OpenWith 例外过滤）为 52 通过、11 失败，11 项全是 `MenuListCacheTests` 的持久缓存/身份 fixture 失败；G2.1 历史结果为 63/0。它们与本机 Service 全量中一致出现的临时数据/身份 sandbox 限制相符，但仍作为未通过测试记录。两组结果与 G2.1/TRX 比对均未更改或移除旧测试。G2.1 这轮新增 ProbeHost/transport/DetailedEdit 重点不能仅凭当前机器的 HKCU/HKU 阻断结果重新宣称已回归；隔离 Windows runner 仍须复验。

旧七个多文件 Release target 首次验证时没有成功重跑。代表性 `Scripts/Build-Target.ps1 -Kind portable -Configuration Release -Platform anycpu -DistributionMode framework-dependent` 在第一步 Frontend restore 因 `api.nuget.org` 当前不可达而退出，未创建发布文件；同一发布目标后续还需要原生 ProbeHost build。单独在 G3 ignored 目录调用原生 build 后，本机只发现 VS 18 工具集；其 x86 `CL.exe` 对全部 9 个源文件均报 `C1902: Program database manager mismatch`（0 warnings、9 errors），没有可切换的 VS 2022 工具集。因此七目标的旧 G2.1 清单仅是历史证据，不能当作本轮成功回归。旧目标的编译条件仍在 `PortableSingleFile` 未启用时沿用原构建路径；下述复测使用可用的 NuGet 源和 VS C++ 工具链重新构建并对比了七目标。离线包管理器 stable/beta fixtures 与 GitCode Release 决策 fixtures 已通过，但不代表远程发布或平台接受；本轮未执行远程写入，不能进入 G5 公布新矩阵。

**解除工具沙箱后的复测**。构建和测试使用 .NET SDK 10.0.303，旧分发脚本调用本机 CLI 11.0.100。证据存于忽略目录 `artifacts/g3-verification/full-access/`。

- Service Debug 全量 566 通过、4 跳过、0 失败。In-process Debug 对照筛选 84 通过，沿用 G2.1 对 OpenWith 审核夹具的筛选口径。纳入该用例时为 84 通过、1 失败，仍缺 Portable 交互用户 bootstrap。In-process 全量 495 通过、4 跳过、90 失败，逐一比较 TRX 测试名与 G2.1 的 90 项完全相同。
- G3 x64 FD Debug 资源/缓存用例和实盘 fixture 共 17 项通过，无跳过和失败。13 项为仓库测试，另 4 项为忽略目录中的 NTFS 复测夹具。覆盖硬链接拒绝、架构子目录重解析点拒绝，以及 Stable/Beta `current/Data` 到持久目录的匹配和错误目标拒绝。实盘 fixture 发现并纠正了两处问题。硬链接从校验直接失败，原有两个名称均保留。Scoop 校验从 Data 的实际目录层级确定包名。实盘 fixture 验证路径与缓存处理，真实 Scoop 启动与升级另行验收。
- `Scripts/Build-NativeProbeHostArtifacts.ps1` 从当前源码独立重编译 Release Win32/x64/ARM64，分别通过 PE machine 0x014C/0x8664/0xAA64 校验，先前的 C1902 未复现。x86 和 x64 进程以合成请求直接执行并各返回 `UnsupportedEntryKind`。该请求未运行 Shell Extension handler，前端启动流程和 COM 集成仍需验证。
- 修正后的 x86/x64/arm64 SC/FD 六种 Release 再次生成并逐一解析。构建正常调用 native target，产物均为含管理员 manifest 的单个 EXE，嵌入原生架构、许可证、字典和 G-1 文件筛选均符合预期。每个产物的精确大小、SHA-256 和 bundle 项见 `single-final-sizes.csv`、`single-final-bundles.csv` 和 `single-final-bundles.entries.csv`。
- `Scripts/Build-Target.ps1` 的七个旧 Release 目标全部成功，生成原有同名的 6 个 Setup EXE 和 4 个 Portable ZIP。七个 publish 布局和四个 ZIP 的相对文件集合与 G2 一致。包标识、原生架构和许可、独立 PDB 与卫星程序集筛选均已核对。此结果覆盖构建和文件布局。包管理器 Stable/Beta 与 GitCode 离线 fixtures 也再次通过。
- 在隔离的 Windows Sandbox 中，无 Desktop Runtime 的来宾以高完整性令牌运行，`EnableLUA=0`。分别尝试启动 x64 SC 和 x64 FD 单文件，FD 来宾可访问只读映射的 Desktop Runtime。两次均由来宾 Application Control 拒绝创建应用进程。尚无最终 EXE 的窗口、Core 加载、运行时解压或 Data 首启证据。

**未完成的验收**：主机 x64 SC 实际启动到正常 WPF shutdown 路径并完成 Data/ProbeHost 首次提取；用户另报告 Service stopped 时 Portable 可正常启动。没有保留屏幕截图或窗口标题等 UI 证据。无 Desktop Runtime SC、非 ASCII/含空格路径、重启修复、ProbeHost 实际非提升启动和 COM 仍待 Windows 集成验证。官方 SDK native runtime 解压发生于 managed startup 前，managed bootstrap 不能事后改变该行为；同账户及跨账户 UAC 提权下 `%TEMP%\\.net` 的 ACL/所有权和低权限可篡改面未验证，是公开 elevated 执行的 release blocker。Scoop 的真实启动与升级仍需验收。不得因 bundle 解析成功而声称应用端到端可安全运行。

## G4 服务暂停与遗留 Data

维护者的 G4 范围修订用用户确认的普通 SCM 停服替代服务所有权移交。固定服务不存在或已停止即可打开本地运行时。StartPending、StopPending 等过渡按实际 SCM 状态有界等待。出错时能重试或取消。已移除包所有权打分、固定发布文件哈希表和跨宿主 writer lease。旧 Service 停服路径根据 v1.8.1 源码核对，In-process 默认 EXE 采用不同进程名以避开按旧名称回收。参见[生命周期](runtime-lifecycle.md#portable-与已注册-service-共存)。

正常停服与 Data 修改分别确认。当前身份匹配且包含旧审批时，持久化已核实的 classic、Win11、WPS 状态并保留原始恢复证据。没有物理证据的条目保留待核实。Open With 按请求读回遗留可见性事务，未决日志只阻止对应项目的写入。持续保护 ACL 归属缺乏证据时保留，普通操作报告受影响的根。没有自动修改注册表 autostart。参见[运行时数据](runtime-data-and-logging.md#installer-与-portable-迁移)及[Open With](openwith.md)。

旧发布矩阵的七个目标已在此前 G4 执行，保留 6 个 Setup EXE、4 个 Portable ZIP 的生成证据。路径与大小见 `artifacts/g4-verification/legacy-source-review/distribution-inventory.csv`。其中 arm64 FD 在较深路径曾遇到 MSVC PathTooLongException，缩短忽略目录后通过。当前改名只影响未公开的 In-process 验证构建。Scoop stable 与 beta 的历史包各自 persist Data，原 manifest 未修改。

### G4 验证记录

修订后的 In-process 专项测试命令：

```powershell
dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug -p:BackendHostingMode=InProcess --filter "FullyQualifiedName~PortableServiceTransitionTests|FullyQualifiedName~PortableApprovalMigrationTests|FullyQualifiedName~PortableDataOwnershipPolicyTests|FullyQualifiedName~PortableLegacyDataInspectorTests|FullyQualifiedName~LocalRecoveryAdoptsCommittedQuarantineWithoutReplayingRegistryWrite|FullyQualifiedName~LocalUnresolvedIntentBlocksOnlyItsOwnRegistration" --logger "console;verbosity=minimal"
```

结果为 31 通过、0 失败、0 跳过。额外包含 `ProductionScmPreflightDoesNotStopWithoutUserConfirmation`：测试通过生产 `PortableServiceStartup.GetCurrentStatus` 查询本机固定服务，再走 `PortableServiceTransition.Prepare`；本机 SCM 实际观察为 Stopped，且拒绝确认时 Stop 回调保持未调用。用户在主机 PowerShell 再运行该用例，结果 1 通过。Service 不存在分支由确定性状态夹具覆盖；未为此注销维护者主机的 Service，真实 fresh/no-Service 启动仍是未完成集成场景。Service 全量套件命令为 `dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug -p:BackendHostingMode=Service --logger "console;verbosity=minimal"`，最新全量结果为 570 通过、4 跳过、0 失败（574 总计）。另一次将整个 `OpenWithRegistrationTests` 类放入 In-process 过滤器的检查为 45 通过、30 失败、1 跳过；失败均为测试 fixture 在 In-process package kind 下未建立 host identity 后抛出 `OpenWithPersistenceUnavailable`。这不是修订后专项过滤器的结果，也不作为通过。

G4 后续修正了 In-process 前端就绪状态传播：Workspace 在本地 `ConnectAsync` 成功后设置 `IsBackendReady`，连接失败仍保持 false。永久回归测试通过真实 `BackendClient` 与 In-process transport 调用 Workspace 初始化，先填充客户端菜单缓存，再确认已有缓存行和后续加载行的 `CanToggle`、`CanEditCommandText` 均开放；失败连接用例确认 readiness 仍为 false。单独 readiness 命令 `dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug -p:BackendHostingMode=InProcess --filter "FullyQualifiedName~InProcessWorkspaceReadinessTests" --logger "console;verbosity=minimal"`：2 通过、0 失败、0 跳过；G4 综合筛选为 33 通过、0 失败、0 跳过，不含 readiness 用例的 G4 专项子集为 31 通过、0 失败、0 跳过。最新合并运行日志位于 `artifacts/g4-verification/tests/g4-final-focused-after-scoop-junction.log`。源码审阅确认 SpecialMenu 页面以客户端 `IsConnected` 判断缓存行能力，Workspace 的 readiness 变化同步分类、场景和文件类型批处理行；这些路径没有额外 Service SCM readiness gate。readiness 修正版本的 x64 SC 单文件由正常 publish 命令生成，大小 73,023,809 字节，SHA-256 `8FF6B29602A8177DB22EEED8F4ED43616C01EEA54B6C4DA662AC118F6045CB9D`；维护者用该 EXE 实际启动 Portable 后报告普通菜单开关和编辑命令控件均可用，该结果确认控件可用性，不代表物理菜单变更已提交。随后当前源又 clean publish x64 SC，包含 Scoop Data 校验复用调整，文件 73,023,896 字节、SHA-256 `1773648634FD8102DA5AF80075C48D620E339B433E4D00C680385276B43653AC`，发布日志位于 `artifacts/g4-verification/tests/g4-final-current-source-x64-sc-publish.log`（72 条现有 analyzer/compiler warning、0 error）。维护者随后启动该最新 EXE 并检查 SpecialMenu（SendTo、WinX、OpenWith）和 Win11 页面，报告普通管理控件均正常；这项 UI 检查没有提交菜单注册表更改，不能视为物理 mutation/read-back 验收。该最新验证目录现已生成 app-local `Data`，并仍有 Portable 进程运行；其中可能含本机状态，不能作为 clean Release 输入或提交到 Git。较早 readiness 验收目录同样已生成 app-local Data。

Scoop Data 路径复核将启动使用的 `VerifyDataRoot` 与 `PortableDataOwnershipPolicy.ResolveScoopPersistenceTarget` 共用同一生产校验。In-process focused 测试通过真实 Windows NTFS Junction 临时夹具覆盖 stable 与 beta 的 `apps/<id>/current` → 版本目录、版本 `Data` → 同 root 的 `persist/<id>/Data`；精确目标通过，stable 链到 beta 持久目录及另一 Scoop 根目标被拒绝。专项 `PortableDataOwnershipPolicyTests` 为 8 通过、0 失败、0 跳过，日志位于 `artifacts/g4-verification/tests/g4-scoop-junction-policy.log`。这证明生产路径校验可接受/拒绝相应目录拓扑；没有实际运行 Scoop 命令、安装包或升级版本，故 Scoop 安装/升级端到端仍未完成。

后续在用户主机管理员 PowerShell 中再次运行同一只读用例，结果 1 通过、0 失败、0 跳过。用户启动 x64 SC Portable EXE 后，固定服务实际进入 Running；确认停服后同一主机 SCM 查询观察到 `Stopped/Automatic`，ImagePath 仍指向原 Program Files Service EXE，account 仍是 LocalSystem，服务注册保留。Portable 进程在旧 Service Stop 后继续运行至 `PortableMotwScanStarted` 和正常 WPF shutdown；Data 中生成了首次状态/缓存，ProbeHost x86/x64 的 PE machine 与架构匹配，证明旧 Backend 没有按历史 Frontend 名终止新 Portable。用户随后在 Service Stopped 状态启动 Portable，报告可以正常启动，进程清单当时为 PID 46820 / Session 1，SCM 保持 Stopped；之后由用户报告 Installer 前端可以正常恢复 Backend。当前 SCM 再次为 Stopped/Automatic；`sc qc` 核对 ImagePath 仍为原 Program Files Service EXE，ServiceStartName 仍为 LocalSystem。Installer 启动时拉起的 TrayHost 在停服后曾短暂存在，最终进程检查时已退出；Portable 本身未启动 TrayHost，也没有对 TrayHost 执行强制终止。首次运行是否明确选择取消仍未确认。实际 EXE 位于 `artifacts/g4-verification/revised-publish/win-x64-sc/ContextMenuManagerPlus.Portable.exe`。该主机运行在这个目录生成了忽略的 `Data`（含当前机器菜单状态/缓存和 ProbeHost），不得把此已运行目录当作干净 Release 输入；后续发布必须使用新建的干净输出目录。该数据未纳入 Git。

完整 In-process 套件命令为 `dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug -p:BackendHostingMode=InProcess --logger "console;verbosity=minimal"`。此前 G4 结果为 522 通过、90 失败、4 跳过；最终源码全量复核为 530 通过、90 失败、4 跳过（624 总计），日志及 TRX 位于 `artifacts/g4-verification/final-audit/`。在隔离 worktree 的 G3 基线 commit `7bb177f1bd1cec019d36f939aee2a2642be2e5d6` 使用相同全套命令得到 495 通过、90 失败、4 跳过（589 总计）。逐项比较最终 G4 与 G3 TRX 的失败测试名，90 项集合完全相同；没有新增失败。最终 In-process G4/G3 focused 过滤器为 44 通过、0 失败、0 跳过。没有跳过或放宽失败用例；同名失败的完整运行时堆栈仍分别以各自日志为准，不把名称相同夸大成根因相同。

Debug Service 与 In-process 前端构建均成功（0 warning、0 error）。Release In-process 单文件六组合使用 `dotnet publish .\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj -c Release -r <win-x86|win-x64|win-arm64> --self-contained <true|false> -p:BackendHostingMode=InProcess -p:PortableSingleFile=true -o <output>` 重发到干净目录 `artifacts\g4-verification\final-audit\singlefile\`。六个输出均只有 `ContextMenuManagerPlus.Portable.exe`；直接读取 PE 头与嵌入 manifest，验证 RID machine、`requireAdministrator`、`uiAccess=false`。最终文件大小和 SHA-256：x86 SC 68,233,689 (`733A9854B6C574F0C46C8B91975A4CDE629F56C17D660C6E0760A42CB7BFD43A`)、FD 35,916,775 (`1DE82C26F40776D569A20E7151CF5C92485ED119E1636AC45D5AB913AC3977B7`)；x64 SC 73,024,026 (`1106D3417B317EF5861872B7A497DCE9E7D45E4E3A0A47E274D2E8B6ED81BD04`)、FD 36,502,503 (`9E2250A745365EC2E42662446003986AD0303BFA9EA8B250303072963F9D3710`)；arm64 SC 69,411,935 (`CF4BDEAA52928EAB38FA32AFB06B771B49C2F6A7684E51F4D9778422A346A533`)、FD 37,051,371 (`DA2FF626AA4E9D3F7018C5F2D59821C1D65F2F35250B53EC4397A15239278A46`)。 inventory 与发布日志留在忽略目录 `artifacts/g4-verification/final-audit/singlefile/`。所有组合均有 72 条既有 analyzer/compiler warning、0 error。Service 全量、In-process 全量与 focused、发布及清单检查日志均在忽略的 `artifacts/g4-verification/` 下。

这些是自动化测试和构建/文件静态验证。Service 测试编译输出有 84 条 CsWinRT1032 警告；In-process 专项输出无警告。最终六次 Release publish 均成功；其中五份日志记录到既有 72 条编译警告（38 CsWinRT1032、30 MVVMTK0045、2 CS0219、2 CS0414），x64 SC 因共享输出增量构建记录 0 条，六份均无构建错误。这些 warning 不代表单文件内容错误，需在后续独立清理。

已尝试在 Windows Sandbox 验证固定 ServiceName 的 SCM 路径。来宾 `LogonCommand` 以 WDAGUtilityAccount / High Mandatory Level 启动；Application Control 拒绝临时 harness EXE（`An Application Control policy has blocked this file`），记录在忽略目录 `artifacts/g4-verification/sandbox-integration/result/scm-integration.log`。随后改用来宾内置 Windows PowerShell/ServiceController：成功创建临时固定名服务并读到 Stopped；其 PowerShell `ServiceBase` 宿主未进入 Running，SCM 启动超时（Win32 1053 / System 7009），详见 `scm-start-diagnostic.log`。增加入口阶段日志后仍未生成宿主 trace 文件；System log 只有 service create/start-timeout 事件，Code Integrity 和 AppLocker 查询未返回相关事件，PowerShell Operational 只记录了 guest driver，而没有宿主脚本启动事件。**Current evidence is insufficient to determine the root cause.** Sandbox 对生产转换器的验证受限，但之后已在主机实测 x64 SC 服务启动和确认停服。仍未验证失败重试、pending/timeout、取消分支以及停服后 Portable 主窗口继续运行。临时 Sandbox 服务仅存在于被关闭的 Sandbox；没有尝试禁用或绕过 Application Control。

Service running 后确认停服、Portable normal-shutdown、Service stopped 状态的 Portable 正常启动和 Installer 前端恢复 Backend 已有真实 x64 SC 主机证据；真实 Junction 已覆盖 Scoop Stable/Beta persist 目标的生产路径校验，但仍待验证实际 Scoop 安装/升级。其它未完成项为 Service 缺席的 fresh startup、明确取消分支、重试/超时错误 UI、真实保护 ACL、Explorer、跨账户 UAC 和其他第三方 COM。当前服务为 Stopped/Automatic，原注册、ImagePath 和 LocalSystem account 保留；停服后观察到的 Installer TrayHost 后续已退出，最终进程检查没有发现 Context Menu Manager Plus 进程。

ProbeHost 的同账户 token 诊断通过访问掩码对照，确认 `DuplicateTokenEx` 需包含 `TOKEN_ADJUST_DEFAULT | TOKEN_ADJUST_SESSIONID` 才能在本机 `CreateProcessWithTokenW` 成功；更新后实际 x64 ProbeHost 已启动并返回合成结构化结果。进一步发现并修正 result file 同步句柄被异步 `FileStream` 使用的问题，改为 overlapped no-follow 句柄。更新后的 x64 SC Portable 对 7-Zip 实际运行 Deep Analysis，前端记录 `Success=true`、`ItemCount=1`、`ExitCode=0`，结果窗口显示 `7-Zip / SevenZip`。最终全矩阵重发的 x64 SC EXE 与这次验证二进制哈希相同：73,024,026 字节，SHA-256 `1106D3417B317EF5861872B7A497DCE9E7D45E4E3A0A47E274D2E8B6ED81BD04`。Service/In-process `DeepAnalysisLifecycleTests` 各 2 通过。维护者后来贴出的错误 5 诊断目标是较早的 `final-current-source` ProbeHost（其 Portable SHA-256 为 `1773648634FD8102DA5AF80075C48D620E339B433E4D00C680385276B43653AC`），且运行时未传 `-ExtraTokenAccess 384`；它不包含后述 token 权限和 overlapped 结果读取修正，不能作为最新二进制失败的证据。已验证更新版同账户提升下，从 UI、原用户 token、ProbeHost、result file 到 7-Zip 结果呈现完整成功；跨账户 UAC、WholeContextMenu 和其它第三方 COM 仍待验证。详见[ProbeHost 维护说明](deep-analysis-probehost.md)。

## G5 单文件分发矩阵与当前验收

公开产品现在只有两种分发形式：Installer 仍是 x86/x64/arm64 × SC/FD 六个 Inno Setup EXE；Portable 是同三架构 × SC/FD 六个 RID-specific 单文件 EXE。Portable 命名 `ContextMenuMgrPlus-<assetVersion>-<arch>-<distribution>-portable.exe`，Installer 命名保持 `ContextMenuMgrPlus-<assetVersion>-<arch>-<distribution>-Setup.exe`。新构建不再产出 Portable ZIP 或 AnyCPU Portable；历史 GitHub Release 文件不删除。完整矩阵由 [`build.ps1`](../build.ps1)、[`Build-Target.ps1`](../Scripts/Build-Target.ps1) 与 manual Release workflow 按精确文件名集合生成/核验。

G5 在当前 Windows 环境执行 `.\build.ps1 -Configuration Release -MaxParallel 3`，12/12 目标成功；安装包由 Inno Setup 6.7.3 编译。六个 Portable Bundle 均用 pinned ILSpy 检查，并核验 PE 架构、`requireAdministrator`/`uiAccess=false`、产品版本、运行时 SC/FD 区别、Core/Contracts、许可/静态资源和 ProbeHost 资源名称。G5 的 managed-entry 正则并未枚举完整 bundle，因而当时的 PDB、全部 forbidden payload 与 ProbeHost 实际字节结论不够充分；G5.1 使用实际 bundle manifest 和 PE/resource bytes 重跑并取代这些结论。普通 Service Debug RID publish 不需覆盖 WPF/MSBuild 路径也成功；Beta x64 SC Installer 与 Portable 资产名包含 `1.8.1-Beta+9d16321`。Artifact 尺寸和 SHA-256 详见忽略证据 `artifacts/g5-verification/release-artifact-inventory.json`，构建/Bundle 日志与清单留在 `build/logs/` 和 `artifacts/g5-verification/`。

G5 测试结果：Service 全量 571 通过、4 跳过、0 失败；InProcess 全量 532 通过、4 跳过、90 失败。与 G4 `g4-final-inprocess-final.trx` 的失败 identity 精确比较后，90 个失败完全相同；没有新增或恢复的失败测试。包管理器 fixture、Stable/Beta 的本机 `winget validate` 和 GitCode 同步 fixture 均通过。实际 Scoop CLI 隔离安装/更新使用新 x64 SC EXE 与本地重建旧 ZIP，确认 URL fragment 下载名、SHA-256、`current`/`Data` junction、shortcut 和 synthetic 设置/状态/备份经 ZIP→EXE 及后续 EXE→EXE 更新保持；它不是固定公开 v1.8.1 ZIP。

## G5.1 分发验证加固

G5.1 保持 12 个 Release EXE 的矩阵与命名。修改后的 `.\build.ps1 -Configuration Release -MaxParallel 3` 完整 clean 构建 12/12 成功；验证输出不会写入 EXE 发布目录。六个 Portable 的完整 bundle inventory、最终 EXE 与 publish EXE hash/byte 对比、entry 数、PE debug directory 和实际 ProbeHost bytes/hash 记录于忽略目录 `artifacts/g5.1-verification/inventories/`；十二个最终资产的 size/SHA-256 在 `release-artifact-inventory.json`。六个 Portable 均与最终版本化文件逐字节一致：SC entry 数为 x86/x64 264、arm64 263；FD 各 16；没有产品程序集 EmbeddedPortablePdb，也没有独立 PDB entry 或 unsupported satellite。六份清单中的 257 个 SC managed assembly 和 14 个 FD managed assembly 均与对应未打包输入 hash 一致。CommunityToolkit.Mvvm.dll 与 WinRT.Runtime.dll 当前构建仍含上游 EmbeddedPortablePdb，哈希均与原输入一致；这是保留第三方字节的正向结果，不是产品 PDB。

最终六个 Portable 的 ProbeHost 资源集合精确为 win-x86 `{x86}`、win-x64 `{x86,x64}`、win-arm64 `{x86,x64,arm64}`；清单记录每个资源的真实 PE Machine、长度、SHA-256 和 native build input hash。验证器拒绝不精确的架构集合、损坏/错架构/错 hash 的资源，且不执行 ProbeHost。

新的 `PortableArtifactVerifierTests` 在 Service 与 InProcess 配置各 25 通过、0 失败；覆盖 SC/FD 与三 RID、独立 symbol、嵌入 PDB、路径、satellite、宿主 payload 和 ProbeHost 反例。Stable/Beta Scoop fixture 加入错误仓库/tag/架构/fragment、混合 channel、FD/Setup 替换及额外架构负向例，`Test-PackageManagerScripts.ps1` 全部通过；GitCode 决策 fixture 通过，Stable/Beta manifest 的 `winget validate --ignore-warnings` 均成功。未触发远端 Release、Scoop push、winget PR 或 GitCode 写入。

无 `ArtifactsPath`/`ArtifactsPivots` 覆盖的 InProcess x64 WPF 单文件直接发布命令在 SC 与 FD 各成功一次，各输出目录只有一个 Portable EXE；命令日志和 binlog 保存在 `artifacts/g5.1-verification/direct-publish/`。代表性 Beta x64 SC Portable 成功，资产为 `ContextMenuMgrPlus-1.8.1-Beta+3a9cfbd-x64-self-contained-portable.exe`，73,104,416 bytes，SHA-256 `359777dfc6afcf0b8d03d95eef00803e41ce527d1a91773339af00476e5b9bc0`。Direct publish 和 Release build 仍输出现存 CsWinRT1032/MVVMTK0045 类 analyzer 警告；此阶段没有运行时产品代码变更，因此没有重跑 G5 的完整 Service/InProcess suites。G5 的 90 个历史 InProcess 全套失败仍按 G6 既有项跟踪；G5.1 的 focused tests 未发现与验证器相关的失败。

当前 x64 SC EXE 被复制并以 `arbitrary-menu-test.exe` 名称启动，Session 1 窗口可响应，应用本地 `Data` 和 x86/x64 ProbeHost 均已生成；测试结束后通过 elevated `WM_CLOSE` 正常退出，Service 保持 Stopped。维护者此前已报告普通菜单切换和编辑控件可用；该 UI 观察不代表真实菜单变更与读回验收。官方历史 ZIP 下载因 Schannel TLS 握手失败（curl exit 35）没有完成，且 SC elevation 下的 `%TEMP%\.net` 提取目录 ACL/所有权未核验。

G6 仍需真实公开 ZIP→Portable EXE Scoop 升级、SC 无 Desktop Runtime 启动和提权 native extraction ACL、实际菜单 mutation/read-back/restore、跨账户 UAC、Classes 物理优先级、Explorer restart、额外第三方 COM、真实 Installer 安装/升级和没有旧 Service 时的 fresh startup。未执行 Release workflow；没有创建 Release、推送 Scoop、提交 winget PR 或同步远程 GitCode Release。

## G6 验证结果与维护者确认

G6 在当前源码完成两种 `BackendHostingMode` 的完整 Debug 套件：

本轮环境为 Windows x64，默认 .NET SDK `11.0.100`；测试目标 `net10.0-windows10.0.17763.0`，运行日志报告 .NET runtime `10.0.15`。这与 G5 记录的 SDK `10.0.303` 不同；G6 已在本环境重新执行完整 Release 矩阵，结果见下文。

| 配置 | 命令 | 通过 | 跳过 | 失败 | TRX |
| --- | --- | ---: | ---: | ---: | --- |
| Service | `dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug -p:BackendHostingMode=Service --logger "console;verbosity=minimal" --logger "trx;LogFileName=g6-sequential-service.trx" --results-directory .\artifacts\g6-verification\tests\sequential-service` | 599 | 4 | 0 | `artifacts/g6-verification/tests/sequential-service/g6-sequential-service.trx` |
| InProcess | `dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug -p:BackendHostingMode=InProcess --logger "console;verbosity=minimal" --logger "trx;LogFileName=g6-sequential-inprocess.trx" --results-directory .\artifacts\g6-verification\tests\sequential-inprocess` | 651 | 4 | 0 | `artifacts/g6-verification/tests/sequential-inprocess/g6-sequential-inprocess.trx` |

两种配置相同的 4 个 skip 已保留：`ProtectedFallback_PreservesSecurityAndRollbackProvenance` 要求明确启动的一次性 LocalSystem testhost；`ConcurrentAndFailedScopes_LeaveProcessAndCallerTokensUntouched` 要求带 ownership/restore 权限的 disposable elevated testhost；`PendingReviews_UserAndMachineRegistrationsWithSameNameStaySeparate` 要求 disposable elevated testhost 与唯一 HKLM Applications 项；`IsolatedTokenWorker` 由 `TokenFailures_AreIsolatedAndAttributed` 在子 testhost 调用。测试框架不会自动提权，也不会触碰已安装 Service。当前环境没有运行这些隔离特权场景。

InProcess 起始套件为 557 通过、90 失败、4 跳过、651 总计。90 个原失败 identity 均逐项保留并复跑通过；主要修正是测试 fixture 按生产契约提供真实当前账户 SID 对应的 host identity，并为仅构造 SID-scoped 前端队列的测试初始化 context snapshot。没有删除用例、弱化断言或把失败改成 skip。最终 InProcess 总数为 655，其中比起始套件增加 3 个 verifier 安全边界用例和 1 个 state 隔离路径回归用例。Service 最终总数为 603，比其起始套件增加 3 个 verifier 用例。完整 failure identity、原因、fixture 修正和结果见忽略证据 `artifacts/g6-verification/tests/inprocess-historical-failure-accounting.csv` 与 `inprocess-failure-comparison.json`。相关生产修正还限制了被信任 host identity 拒绝的旧 state quarantine 路径片段，避免无效文件名字符使隔离失败；state schema 和 identity fingerprint 未改变，说明见[状态与监控](state-and-monitoring.md)。

便携构件验证器在 Service 与 InProcess 各运行 28 个测试，均为 28 通过、0 跳过、0 失败；完整 TRX 在 `artifacts/g6-verification/tests/portable-verifier-service/` 和 `portable-verifier-inprocess/`。测试覆盖超限 entry、超过声明大小的压缩输出、重叠/越界 payload range。验证器现在限制 PE/bundle entry/managed data 尺寸并有界解压；PowerShell wrapper 只读取管理员 manifest 并输出结构化 inventory，不再恢复 ILSpy 或重复解析 bundle。共享 verifier 构建通过 SHA-256 输入指纹和跨进程文件锁避免并行目标竞态，细节见[构建与发布](build-and-release.md)。

警告清理中将 15 个 MVVM Toolkit 字段迁移为同名 partial properties，并把 collection expressions 固定为具体数组类型；另移除 InProcess 下未使用的 Service tray 标记及 Service 生命周期策略局部状态。Debug Service/InProcess 前端构建均为 0 warning、0 error。改动后串行全套分别为 Service 599 通过、4 跳过、0 失败；InProcess 651 通过、4 跳过、0 失败。并发同时执行两套全量测试曾分别出现 22 和 17 个 OpenWith/状态相关失败；并发运行不作为验收结果，串行复跑的 TRX 和控制台输出保留在 sequential 路径及 `artifacts/g6-verification/manual-20261130-160607/`。

最终 `build.ps1 -Configuration Release -MaxParallel 3` 的 12 个 Installer/Portable × x86/x64/arm64 × SC/FD 目标全部成功。`build/dist` 正好有 12 个 EXE，另有构建脚本生成的 `artifacts.txt` 文件清单；最终文件名、byte 长度和 SHA-256 保存在忽略证据 `artifacts/g6-verification/final-release-inventory.csv`，12 个逐目标日志在 `artifacts/g6-verification/final-release-logs/`。全部 12 个日志为 0 compiler/analyzer warning、0 error，汇总在 `final-warning-inventory.csv`。六个 Portable 结构化 inventory 保存在 `final-portable-inventory-reports/`；逐项核对了 RID 与 PE machine（x86 `0x014C`、x64 `0x8664`、arm64 `0xAA64`）、SC/FD entry、无 PDB 条目和对应 ProbeHost 架构集合。旧 x64 SC/FD 代表性构件及其 warning 计数仅是修复前历史证据，不再代表最终资产。

原生缓存实测：维护者使用最终 x64 SC 和显式指定的专用弱 ACL 缓存根执行检查，观察到五个 WPF native DLL 被提取，目录继承 Users Modify，Medium token 可创建并删除文本（`MEDIUM_TOKEN_WRITE=ALLOWED`）。该观察保留为当前官方 AppHost 部署机制的已知边界；本轮未更改 native loader 或缓存 ACL，也未将此现象写成已修复。具体行为见[构建与发布](build-and-release.md#G3-单文件-portable-验证)。

最终 x64 SC/FD 已核对 SHA-256：SC `EA745234755BF46C00F98656FFF2CDFC99FC475B3E2428BA8E2373A6A08CBBC4`，FD `C976412F4E33512EE138A16EF25D0CE462A638CFE2913AC1515139279E8A0874`。维护者提供了合成 HKCU 菜单开关、显示文字和 command 的物理读回，确认 `ProgrammaticAccessOnly` 随开关增删、`MUIVerb` 与 command 修改生效；ProbeHost 删除后重建的前后 SHA-256 相同。Deep Analysis 抽样实测正常。

维护者在 2026-11-30 明确回报：完整人工清单中具备测试条件的项目全部测完，目前正常；缺少环境的项目记录为未执行，并授权本轮最终检查、提交和推送。本轮 G6 工程收尾以此验收决定为准。

| 验证范围 | 结果与证据 |
| --- | --- |
| Service / InProcess 全套自动化 | 上表 TRX：599 / 651 通过，各 4 个已说明的 skip，0 失败。 |
| 90 个历史 InProcess 失败 | 已逐项对照并恢复通过；failure accounting CSV 保留完整 identity 与原因。 |
| 最终 12 目标 Release 与警告清理 | 12/12 成功，全部逐目标日志 0 warning、0 error；资产大小/hash、bundle/ProbeHost inventory 留在忽略证据目录。 |
| 具备环境的人工项目 | 维护者确认完整清单中可执行项目均已测完、运行正常；包含此前明确回报的菜单读写、ProbeHost 修复及 Deep Analysis。 |
| 缺少环境的人工项目 | 按维护者报告记录为未执行，留作对应账户、会话、架构、运行库或隔离安装环境可用时的验收项目。 |
| 远端发布 | 本任务只提交/推送仓库变更；GitHub Release、Scoop bucket、winget PR 与 GitCode 发布仍由维护者独立执行。 |

脱敏手动观察在 `artifacts/g6-verification/manual-final-x64/acceptance-observations.md`，完整人工清单与恢复命令在 `G6-all-manual-tests.md`。生成日志、辅助脚本和机器专用信息保持忽略，不进入源码提交；维护者的汇总回报作为人工结果记录，不伪造逐项命令日志或环境信息。
