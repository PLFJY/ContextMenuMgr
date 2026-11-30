# 进程、权限、用户上下文与 IPC

本文负责权限、身份通道和 Named Pipe 契约。源码从 [NamedPipeBackendServer](../ContextMenuMgr.Backend/Services/NamedPipeBackendServer.cs)、[BackendRequestDispatcher](../ContextMenuMgr.Core/Execution/BackendRequestDispatcher.cs)、[NamedPipeBackendTransport](../ContextMenuMgr.Frontend/Services/NamedPipeBackendTransport.cs) 与 [BackendUserContextResolver](../ContextMenuMgr.Backend/Services/BackendUserContextResolver.cs) 开始。

## 四条链路

| 链路 | 用途 | 上下文 |
| --- | --- | --- |
| A：Frontend → Backend Pipe → Service | 普通扫描、mutation、审核、SpecialMenu、Win11、AutoStart policy、Explorer restart、数据 ACL repair | 服务有权限，用户来源由认证 Pipe/WTS 明确解析 |
| B：Frontend → UAC runas → BackendServiceBootstrapper | 安装/修复/卸载/停止/startup mode；Pipe 不可用时仅数据 ACL repair fallback | `--user-sid` 指明用户；提升进程 HKCU 不能代替它 |
| C：Service → WTS token → CreateProcessAsUser | 用户 Session TrayHost/Frontend 启动与激活 | SID 读 policy，SessionId 指向桌面 |
| D：Frontend → ProbeHost → Shell Extension COM | Deep Analysis 隔离，非提权 | 不进入普通扫描，不写注册表、不执行菜单命令 |

B/C 的命令、SCM/启动策略和通知完整说明见[生命周期](runtime-lifecycle.md)，D 的协议/架构和隔离边界见[ProbeHost](deep-analysis-probehost.md)。不要用一次性 bootstrapper 替代普通 runtime backend，也不要从服务 Session 显示 UI。

### G2 In-process Portable 身份边界

仅显式 `BackendHostingMode=InProcess` 验证构建启用本地宿主；缺省及现有发布目标仍为 Service。应用要求管理员启动，但提升令牌只提供注册表管理权限，**不是**目标用户身份。`PortableInteractiveUser.Resolve` 从当前 Session 的 shell 窗口定位 Explorer，校验其映像、Session、SID、INTERACTIVE 组、非提升状态、medium integrity、非 UIAccess 和已加载用户 hive，并保留 Explorer 的 primary token。目标 SID 另以该 Session 的 WTS 登录账户验证，因此标准用户用另一管理员凭据完成 UAC 时，仍拒绝将管理员 HKCU 当作原用户。身份不完整时启动失败关闭；不按活动控制台或 DTO SID 猜测用户。

该 token 为 In-process `BackendUserContext` 提供 SID、SessionId 和 profile/special folder 路径；用户 Classes view 由 `RegOpenUserClassesRoot` 打开，用户 hive 使用 `HKEY_USERS/<SID>`。路径展开与面向用户的子进程启动使用保留的原用户 token。机器级注册表操作仍由提升进程执行，LocalSystem 特有权限不被模拟或静默替代。该选择需要在同账户与跨账户 UAC、RDP/多 Session、锁屏、Explorer 重启和真实 HKU/view 上分别集成验证；目前本地编译/合成测试不构成这些 Windows 证明。

此宿主将 `PipeCommand` 显式路由为本地宿主操作、共享 Dispatcher 操作或结构化拒绝；不回退到 Service Pipe。Continuous protection、approval、WPS/OpenWith 审核、TrayHost、自启动、Service 生命周期及废弃命令均不可用；普通菜单改动、GUID block、ShellNew 持久顺序锁、Win11、OpenWith 普通管理、删除/恢复和图标修复仍按实际实现保留。详细能力清单及通知/取消/生命周期语义见[Portable 重构基线](portable-refactoring-baseline.md#G2-实现与验证)。

G4 在 Portable 单实例 ownership 后、Frontend Settings/Core 初始化前只查询固定 SCM 服务状态。运行时经用户确认发送普通 Stop 并复核最终状态。Portable 使用独立进程名避免 v1.8.1 的按名回收。后续 Core 请求和关键文件写入复查 SCM。服务暂停不表示持续保护 ACL 可以移除。详见[运行时生命周期](runtime-lifecycle.md#portable-与已注册-service-共存)。

In-process Core 已把保留 token 打开的用户合并 Classes root 传入经典菜单、级联菜单、Win11 CommandStore、SendTo 图标、DragDrop 与 GUID Block 的用户敏感元数据解析；DragDrop 的机器注册与写入明确使用 HKLM Classes。Service/default 仍保留进程 `Registry.ClassesRoot` 语义。仍需 Windows 集成验证 `RegOpenUserClassesRoot` 的实际 precedence、跨账户 UAC 下的用户覆盖及每项物理写入来源；环境变量展开与 LocalSystem 不可替代权限也需单独验收。源码适配不能替代这些验证。详细文件与 G3 前置项见[Portable 基线](portable-refactoring-baseline.md#G2-实现与验证)。

本地 Detailed Edit 在前端按物理根构造请求。HKLM 不携带 SID，HKCU 由本地宿主绑定到原交互 SID，HKU 的显式根必须对应同一 SID。字典内两条 HKCR 写入都是 Notepad++ CLSID 的 `Settings`（`Title` 和 `ShowIcon`）。宿主先读取原用户的合并 Classes 和原用户、机器的物理来源，优先沿用可见的用户 Settings，否则沿用可见的机器 Settings。缺少 Settings 时，仅当合并视图中可见的 CLSID 只有一个物理归属才允许创建；无法确认来源、值不一致和未列明的 HKCR 规则明确拒绝。共享写入接收解析后的 HKU 或 HKLM 路径。Service 的请求格式和写入规则保持原样。 [本地目标解析](../ContextMenuMgr.Frontend/Services/DetailedEditRegistryTarget.cs)、[Windows Classes 合并视图](https://learn.microsoft.com/windows/win32/sysinfo/merged-view-of-hkey-classes-root)

## 身份解析与模拟边界

权限、SID、hive 和 SessionId 是四个维度。LocalSystem 的 HKCU 不是前端用户 HKCU；用户写入明确选 `HKEY_USERS/<SID>`，不因权限高而扩大到 HKLM。显示名/路径不是认证依据。

`TryResolveFromPipeClient` 的同步 `RunAsClient` callback 取得 token SID（`SecurityIdentifier`）与 INTERACTIVE 事实；**不能在 callback 中读取 WindowsIdentity.Name 或引入受管理 impersonation helper/异步任务**。INTERACTIVE 由 `new WindowsPrincipal(identity).IsInRole(InteractiveSid)` 查询当前被模拟 token 的已启用组（`S-1-5-4`），不回退到服务账户 token；若 SID 为空、非交互 token 或后续上下文构建（如 `ProfilePath`）失败，均直接返回 null，且 Pipe 请求不回退到 `TryResolveInteractiveUserFallback()`，防止非交互调用方或上下文解析失败的用户落到另一登录用户的上下文。显示名在 callback 外 SID.Translate，SessionId 从 Pipe 客户端 PID 解析，profile 从 ProfileList 读取。原 Name 读取可将 token 经 AsyncLocal 流到下一 await；当前边界由真实 Pipe 身份回归保护。该机制不证明历史所有 error 5/1314 都有同一原因。

`BackendUserContextResolver` 在身份解析边界对 Pipe 和 WTS token 均统一核验已启用的 `INTERACTIVE`（`S-1-5-4`）组成员资格，直接将解析成功的 `SecurityIdentifier`（`UserSid` / `Sid`）存入 `BackendUserContext`。本地账户、域账户与 Entra ID（`S-1-12-1-...`）交互登录一律统一解析，不调用 `IsAccountSid()`，也不做任何 SID 前缀/形态分类。下游业务服务（如 `Windows11BlocksService`、`OpenWithRegistration`）直接使用 `context.Sid` 并验证对应 `HKEY_USERS/<SID>` hive 已加载。传统服务、批处理、网络登录等非交互令牌在 resolver 边界即被拒绝，无法获取有效用户上下文；锁屏、快速切换、RDP 和断开的交互会话由于 token 仍具 INTERACTIVE 组因而保留解析能力，未加载 hive 仍在下游拒绝。机器级操作与生命周期等非 per-user 操作不依赖用户上下文。

| 请求 | 当前身份策略 |
| --- | --- |
| GetSnapshot、GetWin11ContextMenuSnapshot、Win11 PackagedCom query/mutation，通用 SetEnabled/ApplyDecision 等所有 Pipe 用户级请求 | 认证 Pipe 用户（不 fallback 到另一登录用户）；resolver 边界已确保 token 具已启用的 INTERACTIVE 组并生成强类型 `UserSid`。下游验证 loaded hive/native view；Win11 blocked mutation 不需要 SessionId。SystemCommandStore 机器级来源不依赖用户上下文 |
| ShellNew | 认证 SID；merged HKCR 另验证 WTS token SID/SessionId、profile/hive loaded；无用户/部分发现拒绝，不回服务 HKCR |
| OpenWith snapshot/mutation/inspection/review、GetOpenWithPendingReviews/DecideOpenWithReview | 仅认证交互 SID（resolver 边界核验 INTERACTIVE）且验证 loaded hive/native view；HKLM 项也不允许缺用户，不需要 SessionId |
| Restart Explorer | 必须先成功解析认证 Pipe 用户上下文；仅当客户端 SessionId 缺失时允许同 SID 的 session fallback，只处理该桌面 |
| 后台常规 monitor | 每轮交互用户 fallback；缺上下文保留 baseline，不隔离/纠偏/清理；OpenWith 另维护多 SID |

ShellNew 的 `FrontendUserClassesRoot` 在同步退出即恢复的服务 scope 中取 WTS token，不启用进程权限，持有 token/merged handle 至发现结束。WTSQueryUserToken 需要 LocalSystem/SeTcb，RegOpenUserClassesRoot 返回独立状态码并需要已加载 profile；失败必须区分 API 阶段/native error、incoming/process identity、权限 present/enabled 和期望/实际 SID/session，不能从总错误猜缺哪个权限。

受保护 machine ShellVerb 的私有 token、最小 rights 和安全描述符恢复见[注册表模型](registry-model.md#受保护机器-shellverb-的窄写入路径)；不得把该窄 fallback 泛化成 HKU、ShellNew 或普通读取的 ownership reset。

## Pipe 格式、权限与演进

[PipeConstants](../ContextMenuMgr.Contracts/PipeConstants.cs) 定义 backend `ContextMenuMgr.Backend`、frontend control 和 TrayHost control 名称。backend 使用 byte-mode async NamedPipeServerStream，UTF-8 一行 JSON `PipeEnvelope`，MessageType/CorrelationId 加 Request、Response 或 Notification。每个普通客户端请求独立连接，通知保持订阅连接。

服务 Pipe ACL 给 LocalSystem/Administrators FullControl，Authenticated Users ReadWrite/CreateNewInstance。请求路径和 DTO 仍需要 handler 校验范围。宿主读取真实 Pipe caller，并为普通分发提供惰性的 [BackendRequestContext](../ContextMenuMgr.Core/Execution/BackendRequestContext.cs)。Core 在请求范围内保留物理 preflight、发现覆盖率、结构化错误和响应 operation ID。宿主处理 Ping、订阅、TrayHost、停止/Portable 退出、自启动、Explorer、日志级别和数据 ACL；只有 Explorer 的路径使用既有同 SID Session fallback。OpenWith 与 `DeletedItemsPurged` 使用连接认证 SID 过滤订阅者。

**现有授权缺口。** `SetDetailedEditRuleValue` 仍直接传递请求内的 `RulePath` 和 `RuleUserSid`。Catalog 接受 HKCR、HKLM 和 HKU 物理根，HKCU 分支也由该 DTO SID 选 hive；此路线缺少调用者 SID 与允许写入规则的服务端绑定。Frontend 自身的规则检查无法约束其它已认证 Pipe 调用者。G1 保留既有协议和行为；该授权问题需单独处理，供 G2 使用可复用分发前须确定可信目标来源。 [分发](../ContextMenuMgr.Core/Execution/BackendRequestDispatcher.cs)、[详细编辑写入](../ContextMenuMgr.Core/Services/ContextMenuRegistryCatalog.cs)

`RequestPortableExit` 是追加的窄生命周期命令，不改变普通 `RequestShutdown`。只接受该 Portable 目录 Frontend EXE 的活进程，Pipe SID、进程 token SID 与实际 Session 必须一致；PID、路径、SID、包类型不取自 DTO，也没有用户/Session fallback。持有客户端进程句柄防 PID 复用，运行期固定的前端文件身份防换名替换；TrayHost 和任意认证本地客户端不能申请自动删除。产品还保守检查其它登录 Session、Frontend/TrayHost 和所有活动 Pipe 消费者；只有调用 Frontend 自己的连接或原生已确认断开的连接可共存，未知消费者拒绝退出。检查与新连接 admission 共用 gate，接受退出后不再接收新业务连接，避免验证与删除之间引入新消费者。实际 DeleteService 在已退出 Pipe impersonation 的 LocalSystem 进程执行，并再次核对线程身份。只允许自身固定 ServiceName，完整顺序和 SCM/policy 核对见[生命周期](runtime-lifecycle.md#旧服务式-portable-zip-的自动移除-scm-注册)。此窄链路 A 例外不提供任意服务卸载 API，也不扩大 Pipe ACL 或替代链路 B 的显式维护命令。

[PipeCommand](../ContextMenuMgr.Contracts/PipeCommand.cs) 以枚举数值传输，当前使用默认 System.Text.Json，没有通用协议版本协商。新增命令追加，不能插入/重排既有值。新增字段考虑缺失/null/旧客户端语义；未知或缺必需字段由服务失败响应，不允许拆成有部分成功风险的兼容写循环。`PipeResponse.Success/Message/ErrorCode` 与 `Item/Items/SpecialItem` 是不同证据，成功需要子系统实际读回/保存；不能把空 payload 当权威状态。

GetOpenWithPendingReviews 与 DecideOpenWithReview 追加于既有枚举末尾，旧值不重排。前者只读持久审核路径并返回强类型 OpenWithReviewSnapshot（含认证 SID 的 BaselineEstablished，只反映持久基线是否存在），后者仅接收物理 Applications 路径、generation 和 Accept/Reject，不接受客户端指定 SID；两者都严格取 Pipe 认证 SID 并验证 loaded hive，HKLM 项也不豁免。请求代际不符或不支持时拒绝，成功后提供权威队列和所选 SpecialItem（IsQuarantined 区分本次隔离与原有禁用，通过仅解除前者，拒绝保持禁用）；业务与 TxR/journal 约束见 [OpenWith](openwith.md#稳定与审核)。

OpenWith 监控消息带可空 OpenWithPendingCount；只有明确大于零才属于待审核气泡，diagnostic/null 及 purely informational 结果不作为审批。计数不是前端 badge 数据源，代表 SpecialItem 不是完整列表；广播、前端及 TrayHost 都按认证当前 SID 过滤，缺 SID 的 OpenWith 广播拒绝。

Win11 应用命令的旧服务拒绝与旧 Id/状态兼容见[Win11](windows11-context-menu.md)；全局经典菜单 Get/Set 保留原命令及布尔字段，增加可选 `Win11ClassicContextMenuStatus`（Complete/Absent/Incomplete/Conflict）和 `Win11ClassicContextMenuChanged`，仅完整双覆盖返回 disabled=true，读取异常不推断布尔值。两目标及查询在专用 gate 内串行，修改开始后取消不打断验证/补偿，详见 [Win11 全局经典菜单](windows11-context-menu.md#systemcommandstore-与全局经典菜单)。OpenWith ExpectedEditStamp 缺失拒绝编辑，ShellNew nullable lock Unknown 不能默认为 false，各归子系统主文档。

SetDocumentIconRepair 追加于 PipeCommand 末尾，使用独立的可空布尔 DocumentIconRepairEnabled；只接受 Pipe 认证的交互用户上下文，读写其已加载 HKU Software/Classes，不使用服务 HKCU。状态读取与修复/撤销均进入 catalog 持久 gate，状态响应 IsDocumentIconRepairEnabled 或可空 CanRestoreDocumentIcons 缺失表示旧服务能力未知，不能默认为可操作的关闭。旧 SetDocumentIconProvider 编号/字段保留以避免协议错位，但服务明确拒绝该旧切换语义；新客户端不降级写旧命令。原值保存、物理读回及恢复范围见[SpecialMenu](special-menus.md#wps-与-microsoft-office-共存)。

图标修复/状态请求的已知业务异常使用 DOCUMENT_ICON_REPAIR_* 错误码：SOURCE_UNAVAILABLE、CONFLICT、RECOVERY_INVALID、UNAVAILABLE、ACCESS_DENIED、FAILED；重置状态库被恢复记录拦截时返回 DOCUMENT_ICON_REPAIR_MUST_RESTORE。后端 Message 保留诊断用途，前端按错误码本地化，不把英文文本作为协议身份；缺码/未知错误使用本地化兜底，不能假定为成功或重发 mutation。

`AcknowledgeItemState` 使用既有可选 Item 携带原物理来源，客户端仍支持不带 Item 的调用；服务优先从持久来源安全解析。普通传统确认复用认证 HKLM/HKU 原来源核对，不全量扫描。前端 20 秒等待后另用 10 秒只读核对，传输断开同样不证明未提交，不能重发确认猜结果。

`PurgeDeletedItems` 追加在 PipeCommand 末尾，请求 DeletedItemsPurge 包含分类及固定 Id/DeletedAtUtc 清单（最多 4096、拒绝重复身份），响应返回带删除时间的 PurgedItems、SkippedItemIds 和 BackupCleanupFailedItemIds。服务一次状态提交后清理备份；返回字段缺失或旧服务不支持时明确提示更新，不拆成单项兼容写循环。DeletedItemsPurged 通知先于直响应发布并限定认证 SID，客户端按删除时间及缓存代次处理，不能让迟到清理删除已恢复/重新删除的行。超时只刷新核对记录，不能凭快照缺失声称备份已清理。

## 请求、迟到通知与不确定结果

Pipe transport 为每个请求生成帧 `CorrelationId`。`BackendClient` 在交给 transport 前生成或保留并登记 `ClientOperationId`。Dispatcher 保留 handler 已设的 ID，其余继承请求 ID，并按响应构建成功 mutation 通知。宿主先广播再写直响应，因此订阅者仍有机会收到直连中断前已提交的结果。普通经典/SpecialMenu 定点读回不发变更通知，`GetFileTypeBatchItemState` 仍按其既有例外处理。独立 monitor 通知没有本地操作 ID。

`RecentClientOperationCache` 在途项不按时间过期，成功结束保留十秒以抑制本实例重复广播；超时/失败删除，使迟到成功通知能到达。其它实例没有该本地缓存仍更新。OpenWith DTO 只失效快照；普通 workspace 的 generic ItemStateChanged 只更新已存在 Id，不引入 scene-only 项。

catalog `_persistentStateGate` 串行状态敏感工作，前端多连接不意味后端所有 mutation 并行。`GetContextMenuItemState` 在该 gate 内重新解析原物理 HKLM/HKU 来源与 handler 身份，合并持久状态；classic 查询不枚举 Win11，原来源消失时报缺失，不换另一 hive。

| 等待预算 | 当前值/处置 |
| --- | --- |
| classic SetEnabled | 20 秒；超时后另用 10 秒 GetContextMenuItemState 核对原物理来源 |
| Win11 应用 mutation / snapshot | 45 / 20 秒；核对全部目标，成功完整 Items 直接合并 |
| ApplyDecision | 45 秒；超时另读快照核对，未确认时短暂拦截重复提交 |
| ShellNew / OpenWith | 有各自协作预算、单飞/串行门及 read-back，见主文档 |

预算定义见 [BackendRequestBudgets](../ContextMenuMgr.Frontend/Services/BackendRequestBudgets.cs)。超时/取消表示停止等待，不证明后端没写；关闭取消可跳过后续查询。确认请求状态才成功，确认旧状态才回退，核对不可用则显示 Uncertain 并阻止再次写；fresh notification/refresh 解除。UI item version 防旧失败任务覆盖新权威结果，细节见[前端](frontend-wpf-ui.md#异步操作与结果)。不可盲重试不确定 mutation。

本地 transport 与 Pipe 一样将提交结果发往订阅端。若提交在客户端释放请求前到达，客户端按 operation ID 暂存通知。响应已应用时丢弃暂存副本；等待取消时，客户端完成缓存事务清理后释放抑制并重放暂存通知。之后到达的提交走正常订阅，OpenWith 与批量清理仍须匹配原交互 SID，批量清理也核对删除时间。缓存更新及事件投递在操作 ID 去重之后进行。 [本地传输](../ContextMenuMgr.Frontend/Services/InProcessBackendTransport.cs)、[客户端](../ContextMenuMgr.Frontend/Services/BackendClient.cs)

## 列表发现覆盖与已移除结果

快照响应增加可空 `SnapshotIsComplete` / `ClassicSnapshotIsComplete`；未知（含旧服务缺字段）不构成删除 diff 证据。请求内 `MenuDiscoveryCoverage` 区分经典/物理发现与包发现，共享 package 扫描缓存也保存覆盖结论，不能将缓存命中误报为完整扫描。前端呈现合并与后端 baseline 是不同责任。

`PipeErrorCodes.MenuItemRemoved` (`MENU_ITEM_REMOVED`) 搭配明确的 `RemovedItemIds`，用于经认证原来源已经确认不存在、且不是可恢复软删除记录的请求。客户端 `BackendRequestException` 保留这些字段，不解析英文消息。普通 mutation 遇到该结果走非阻塞 InfoBar 和关联列表移除，不重试写入。只读通知核对不弹操作提示。

File Types 的 `FindRelatedFileTypeMenuItems` 只用请求中的 Id/物理路径定位认证来源，相关身份由服务端当前注册表计算。`DeleteFileTypeBatchItem` 每次只提交一个批量物理 Id、完整路径和扫描时的指纹；每项保留独立 `ClientOperationId` 供迟到通知去重，同一批另用 `FileTypeBatchOperationId` 关联日志。服务端按 Pipe 认证 SID 限定 HKU 来源，并在持久状态门内核实后复用经典删除事务。`GetFileTypeBatchItemState` 只读核对同一物理来源及其恢复记录，供响应超时、丢失或失败后的结果分类；“物理键缺失但无恢复记录”是不确定，不等于成功。客户端先核对再决定是否可重试，批量取消不把已发出的请求视为未执行。

`GetSpecialMenuItemState` 追加在 PipeCommand 末尾，使用现有 `SpecialItem` 输入返回当前 SpecialItem 或结构化缺失；保留各 kind 身份策略。SendTo/WinX 先验证用户范围和可访问根，再用 GetAttributes 区分缺失与访问失败；其它来源复用该职责的发现和完整性核查。普通 classic `GetContextMenuItemState` 保留原 HKLM/认证 HKU 与 handler 身份，原来源缺失不换另一 hive。已有缓存不能授权新建替代键。访问拒绝、profile/hive 缺失、发现不完整和代际冲突均不能转换成已移除。 发现结果缺少 Id 后还须核实该 kind 的允许物理根；注册结构改变但原 key 仍存在时保持失败/刷新处理。未能映射为认证物理来源的历史 HKCU 别名不作为缺失证明。只读单项核对不广播 ItemStateChanged，避免多客户端核对通知循环。

## 验证与维护

检查相同 CorrelationId/ClientOperationId 的两端日志、物理路径/native view、请求完成和响应投递，`DirectResponseWriteFailed` 不是 mutation 必败。已有 `MutationOutcomeTests`、`FrontendControlClientTests` 及身份/SID fixture 保护并发/超时/认证边界；真实跨用户 Pipe、SCM、profile unload 和桌面激活仍须 VM 验收。

修改 PipeCommand/DTO、认证/fallback、广播、等待预算或 privilege flow，更新本文及受影响子系统；IPC 不用日志分类 allow-list 决定业务 routing。
