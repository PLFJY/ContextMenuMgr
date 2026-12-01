# 运行时路径、数据权限与共享日志

入口：[RuntimePaths](../ContextMenuMgr.Contracts/RuntimePaths.cs)、[RuntimePackageManifest](../ContextMenuMgr.Contracts/RuntimePackageManifest.cs)、[RuntimeLogFiles](../ContextMenuMgr.Contracts/RuntimeLogFiles.cs)、[RollingLogFile](../ContextMenuMgr.Contracts/RollingLogFile.cs)、[RuntimeDataAclRepairService](../ContextMenuMgr.Backend/Services/RuntimeDataAclRepairService.cs)。状态格式/恢复只在[状态与监控](state-and-monitoring.md)维护；服务启停见[生命周期](runtime-lifecycle.md)。

## 根目录与文件所有权

只读 `AppContext.BaseDirectory/ContextMenuMgr.package.json` 的 `packageKind`（Installer/Portable），缺失/无效默认为 Installer，不按路径猜。Installer 根是 `%ProgramData%/ContextMenuMgr`；Portable 根是 `<应用目录>/Data`，`DataDirectory=RootDirectory`。包种类不等于 self-contained/framework-dependent 部署模式。

| 文件/目录 | 责任 |
| --- | --- |
| `frontend-settings.json` | FrontendSettingsService 的 UI 偏好、本地备注及 Portable 生命周期偏好；不另建后端设置副本 |
| `context-menu-state.json`、`.bak`、`.tmp-*` | 状态、恢复/归属、OpenWith section；不由前端直接删除 |
| `backend-protection-settings.json` | 本数据目录最近一次成功 Registry Write Protection 转换的提交记录；不代表物理 ACL 状态 |
| `DeletedBackups`、`Quarantine` | 注册表删除恢复与损坏/foreign-host 隔离 |
| `Programs` | 已启用增强菜单的持久脚本，不能当缓存随意清除 |
| `portable-startup-transaction.marker` | 未完成 Portable 启动策略事务的删除 veto；提交/验证补偿后清除，异常残留只在显式修复核对后清除 |
| `PortableMigration/approvals-<ID>` | 用户确认的旧审批转换的原始状态副本和事务证据 |
| `Cache/MenuLists` | 前端可丢弃的列表 DTO 缓存；不是状态库、授权或恢复备份 |
| `Logs`、`Locks` | 日志与持久同步 lease，二者是根下同级目录 |

### ProbeHost 持久缓存

G3 单文件 Portable 把按目标 RID 支持的 ProbeHost native EXE 嵌入 Frontend 程序集，启动时由当前经过验证的原交互用户身份提取到 `Data/ProbeHost/<arch>/ContextMenuMgr.ProbeHost.exe`。这是面向 Deep Analysis 的可重建副本，不是状态数据库或授权数据。启动校验文件类型、reparse、硬链接计数、SHA-256 和 PE machine；缺失或内容变化时用唯一临时文件、flush 和替换修复，运行前再核验一次。缓存对同一用户的 Data ACL 边界负责，不视为防同机其它获准写入者的可信区。实盘夹具覆盖 Stable 与 Beta 的 `current/Data` 到对应 `persist/<包名>/Data` 的 junction。实际 EXE 首次运行、Scoop 启动及跨账户 UAC 下的目录所有权仍需 Windows 集成验证；文件布局和官方 bundle native extraction 见[ProbeHost](deep-analysis-probehost.md#G3-单文件-portable)与[构建发布](build-and-release.md#G3-单文件-portable-验证)。

后端在 logger/store 创建前 best-effort 修复根 ACL，预创建 Logs/Locks，给 Builtin Users Modify 并修复已有子项继承。前端保存设置遇到权限类失败时先走 `RepairRuntimeDataAcl` Pipe 并重试一次；Pipe 不可用才用 bootstrapper `repair-runtime-data-acl`。这是共享文件数据可写性修复，不是菜单注册表保护、ShellNew 解锁或隔离存储。不要把 ProgramData/Portable 文件当成防同机其他用户篡改的安全边界。

Installer 与 Portable 的 `backend-protection-settings.json` 位于各自独立的数据目录，因此不共享提交记录；两者的 Registry Write Protection 设置页和普通写入 preflight 都观察同一物理 ACL。物理状态是权威结果，旧提交值不覆盖它。关闭任一宿主不更改 ACL；用户必须在任一已连接的设置页显式收敛/恢复保护。ACL 的身份、范围和回读规则见[注册表模型](registry-model.md#registry-write-protection)。

`FrontendSettingsFile` 统一设置写入：同目录唯一临时文件、flush-to-disk、原子替换；按规范化路径的具名 mutex 串行短文件事务。提升的 Portable startup-mode 操作只更新两个生命周期字段，保留其它偏好，使用条件式核对防止覆盖外部策略；前端在这段事务期间保存其它偏好时保留磁盘中的生命周期值。初次 Portable 启动持久化默认设置，reset 原子保存默认而不靠删除文件表示策略。后端关机读策略遇到缺失/不可读/损坏不得从默认推导删除权限；前端加载损坏/不可读策略时也将自动移除保守置 false，避免窗口位置等无关保存把损坏文件转成删除授权；具体默认值和 unloaded-hive 保守限制见[生命周期](runtime-lifecycle.md#旧服务式-portable-zip-的自动移除-scm-注册)。共享可写数据仍不是授权边界，SCM 删除还要独立验证身份、实际配置与用户策略。

In-process 在确认固定 Service 停止之前不打开可写状态和设置。Service 重新启动时，入口和提交前的 SCM 检查拒绝当前请求。`Data` reparse point 只接受 Scoop Stable/Beta 包版本目录中精确指向同一 Scoop 根 `persist/<package-id>/Data` 的目标；目标持久目录链自身必须是普通目录。此策略同时支持 `<package-id>/current` junction 转到版本目录，不将任意外部 Data link 当成可迁移/共享数据。Windows NTFS Junction 测试覆盖了 Stable、Beta、current/版本路径及跨包错误目标；真实 Scoop 安装、启动和升级仍需单独验收。已有的原子写入、旧包同步锁和日志锁继续处理各自的短事务。启动失败在所有权验证完成前通过对话框和诊断跟踪报告，避免写正常日志。

Portable 主 EXE 的默认 basename 是发行约定，不是数据身份；重命名不改变 `Data` 相对 EXE 所在目录的位置。Scoop 将该 EXE 保存为 `ContextMenuManagerPlus.Portable.exe`，并通过原有 `persist: Data` 把该目录链接到各自包的持久根。stable 与 beta 不共用数据；升级时由 Scoop 维护版本目录和持久 junction，不由安装器脚本迁移或删除数据。数据字段、迁移与 host identity 兼容要求见本节和[Portable 基线](portable-refactoring-baseline.md#持久数据兼容)。

## Installer 与 Portable 迁移

In-process 保留现有本地 Data 和 Scoop 持久目录。发现当前用户与本机的持久指纹一致、且含遗留审批时，会单独请求确认。只对读回可识别来源的 classic、Win11、WPS 记录取消审批标志。普通启用状态以读回为准。缺失、替换、存在冲突或无法核实的记录保留，删除备份和 OpenWith section 原样保留。审批转换不改变持续保护 ACL。Portable 的设置页和普通写入 preflight 直接观察物理 ACL；它可显式关闭或恢复部分保护，不读取或修改 Installer 的数据文件。恢复历史状态文件也不等于恢复旧后台保护策略。

转换把原始文件存到 `PortableMigration/approvals-<ID>/before.json`，记录主文件前后 SHA-256。新文件经生产状态解析器验证后以同卷原子替换提交，原 `.bak` 保留。中断后只读回主文件判断已提交或未应用。两个版本都对不上时保留证据并提示人工恢复。没有完成的日志不能授权注册表或 SCM 动作。回退前先关闭所有 Data 写入者，备份当前 Data，再按日志核对恢复前像。恢复历史状态文件不等于恢复旧后台保护策略。


`BackendRuntime.TryMigrateLegacyRuntimeFiles`、`FrontendSettingsService.TryMigrateLegacySettings` 保留旧 LocalAppData、ProgramData、ProgramData/Data 的 copy-if-missing。Portable 还复制缺少的已知日志、备份和 Programs；不移动/删除源、不覆盖目标。日志迁移另需双 lease，不能用普通目录递归复制锁。

维护决定：旧布局发布范围/最低升级版本尚未完整核实，保留实际可达路径；只有维护者明确停止支持这些布局，且验证目标状态/备份不丢失后才退休。不能因 Legacy 命名、目标文件已存在或一次升级成功删除兼容。无效权限/只读目录可能使 best-effort 迁移未发生，应比较源与目标和日志。

## Portable host identity

[RuntimeHostIdentityProvider](../ContextMenuMgr.Core/Services/RuntimeHostIdentityProvider.cs) 对 purpose + MachineGuid + **交互用户 fallback SID** 做 SHA-256，保存指纹/12 字符前缀、版本与时间。它没有接收每个 Pipe 请求的 SID：首次可信结果被进程缓存。无用户时暂不可信并可重试；多用户切换后不能据此宣称逐请求 host binding，需部署验证。HKLM MachineGuid 优先 Registry64。

Portable envelope 指纹不同会隔离旧 state 至 `Quarantine/foreign-host-...`，重新建立本地空 baseline；legacy dictionary 仅在当前 identity 可验证时迁移。删除备份按 `DeletedBackups/<host-prefix>` 分目录，非当前 host/旧根的备份隔离，恢复只接受当前 scoped 目录，不能导入另一用户/Windows 的 .reg。

hostIdentity 元数据不存原始 MachineGuid/SID；state 的 OpenWith 授权却必然有 SID/HKU path，日志也可含用户路径。不能把“散列 hostIdentity”扩大为整个数据目录无身份信息。`frontend-settings.json` 语言/主题等偏好可移动，但 `ContextMenuItemNotes` 仍为 item/registry-bound 且未独立 host 隔离，属于现有限制。

## 列表呈现缓存

`MenuListCacheService` 以 `RuntimePaths.DataDirectory/Cache/MenuLists/<12 字符前缀>/<完整指纹>/<查询范围散列>.json` 隔离数据。Installer 和 Portable 均按设备与用户区分；Portable 的算法复用 Contracts `RuntimeIdentityFingerprint`，purpose、MachineGuid（优先 Registry64）、SID、SHA-256 字节格式以及 identity kind/version 与既有后端保持一致。后端仍由原 resolver 获取交互用户 fallback，并维持原可信结果缓存行为；前端明确传入当前进程用户 SID，不能借用服务首次缓存身份。

schema-1 cache envelope 含完整 fingerprint、identity kind/version、scope、最后完整结果保存时间与 DTO。读取同时核对完整指纹和格式，不信任目录前缀；未知身份只运行内缓存，不读写磁盘。不加载、不迁移、不覆盖另一设备或用户目录。缓存元数据不保存原始 MachineGuid；DTO 本身仍可能含 SID/用户物理路径，根目录共享 ACL 也不构成安全边界。

每查询范围/来源分区仅保留最后完整结果，包括成功的零项。单文件最多 32 MiB，每个当前身份目录最多 128 MiB，读取更新最近使用时间，超限按最久未使用淘汰当前身份的 JSON；不遍历或清除其它身份数据。读取拒绝 reparse-point 文件，损坏/不支持格式按缓存不可用处理；没有降级读取未来格式的兼容分支。

写入经单进程 gate，同目录唯一临时文件、flush-to-disk、原子替换，失败保留原缓存。前端 mutation 的权威结果同步更新已加载范围，后台写盘可在退出时 Flush；不完整发现或在途 mutation 不发布中间结果为完整磁盘缓存。缓存失败仅记录诊断，不触发 UAC 或服务安装。Reset 清理当前身份列表缓存并增加代次，过期扫描/写入无法重新生成旧数据。清日志不清缓存。

## 日志入口

`Contracts/RollingLogFile` 是 append/rolling/retention 的共享实现，FrontendDebugLog、Backend FileLogger、TrayHostLogger 和 emergency writer 保留各自级别/调用边界，不另写一套轮转。

| 活动日志 | 定位用途 |
| --- | --- |
| `frontend-debug.log` / `frontend-crash.log` | WPF、启动、请求/导航/探测；未处理异常 |
| `backend.log` | 注册表、Pipe、用户上下文、monitor、Win11、SpecialMenu |
| `trayhost.log` | 通知投递、图标、激活、连接 |
| `bootstrap.log` | 一次性提升维护操作和 SCM 诊断 |
| `service-startup.log` / `backend-fallback.log` | DI/普通日志尚不可用的启动证据与独立 fallback |

## 日志轮转、锁与收集

活动文件名保持不变；归档为 `<stream>.archive-<UTC yyyyMMddTHHmmssfffffffZ>-<reason>-<guid>.log`。GUID 防止时间戳碰撞覆盖；每个流只清理自己的精确归档名。

| 流 | 每卷上限 | 归档数（活动文件另计） |
| --- | ---: | ---: |
| `frontend-debug.log`、`backend.log` | 5 MiB | 各 10 |
| `trayhost.log`、`frontend-crash.log`、`service-startup.log`、`backend-fallback.log`、`bootstrap.log` | 2 MiB | 各 5 |

Frontend 在取得单实例 ownership 后开始会话；每卷头部记录启动时间、PID、SessionId。正常退出写 shutdown 记录并归档；崩溃/强制终止保留当前卷，下次主实例启动先归档为 `recovered`。会话中达到大小限制仍会分卷，各卷共享会话标识。正常退出后没有活动 Frontend 文件是预期行为。Backend/TrayHost 在写入时轮转，不依赖进程重启；重启继续保留当前卷证据。

写入前按 UTF-8 字节数检查上限。单条超大事件保留开头和结尾（含异常栈尾部），中间用 `LogEntryTruncated` 标明省略；不会生成无限大卷。升级遇到旧巨型活动日志时，只读取至多一卷最近尾部，写 `LegacyOversizedLog` 原大小/尾部保留标记并 flush，再移除旧文件；不永久保留巨型旧卷。此前更早内容按这项明确的大小保留策略淘汰。迁移失败保留原文件、不向巨型文件追加；以后重试。

v1.7.10 起，持久 lease 位于 `RuntimePaths.LocksDirectory`（`RootDirectory\Locks\<active>.lock`），活动日志与归档仍在 `RootDirectory\Logs`。例如 Installer 使用 `%ProgramData%\ContextMenuMgr\Locks\backend.log.lock`，Portable 使用 `<应用目录>\Data\Locks\backend.log.lock`。早期 writer 可自行创建两个目录，不依赖 DI 或提权；服务既有 ACL repair 会预创建并修复 Logs/Locks，均继承 Users Modify。

升级不能假设旧 Frontend、Service、TrayHost 已全部退出。每次 append、recovery、rotation 和 clear 都按固定顺序取得 **Locks lease → 旧 `<active>.lock` lease**，整个操作结束后才释放。即使 Logs 已清理或旧进程暂时没有打开文件，后续新操作仍取得两个 lease，不以一次独占 open 判定旧进程已退出。旧路径因此可能在写入期间短暂出现在 Logs；旧进程仍可能留下它。新进程在完整受保护操作结束时，仅对七个已知 stream 的零字节普通旧 lock 设置删除，再关闭句柄；Windows 在句柄关闭前保持 delete-pending，旧版不能绕过。下次旧版重新创建路径后仍与新 writer 同步。崩溃残留在下次 recovery/write 重试，不移动或复制活跃同步原语。

首次创建共享 writer 时会检查同目录七个已知旧 lock；忙碌/不可访问的流推迟处理，不妨碍其它流或启动。已迁移、半迁移与重复启动可重入；非空旧 lock、未知文件、目录和 reparse point 不删除。Locks 目标若有非空文件或目录冲突，不覆盖，当前流拒绝无锁写入。迁移/锁失败每个进程最多报告 8 条、每条最多 1024 字符的 `LogLockMaintenance` 到 Trace 和可用的独立 TEMP `backend-fallback.log`，TEMP 自身失败只保留 Trace，避免递归。没有日志时还应核查文件系统 ACL 与冲突路径，不能据此宣称迁移成功。

数据句柄每条事件后关闭，避免阻塞维护。普通 append 不扫描目录。归档/删除被锁住或 ACL 拒绝时不突破大小/数量上限，不继续产生更多归档；失败后 30 秒再试，清空活动文件会立即解除等待。异步获取写锁/lease 各最多等 1 秒；同步 best-effort 各最多 250 ms，无后台日志队列或每条 `Task.Run`。迁移诊断只进行有界 best-effort 写入。两处磁盘都失败/等待耗尽时会丢弃该诊断记录，业务异常仍按原路径传播。

早期服务启动、bootstrap、Frontend crash 和 Backend fallback 不依赖普通 Logger/DI。正常目的地不可用时独立尝试该进程的 `%TEMP%\ContextMenuMgr\Logs`，其 lease 使用同级 `%TEMP%\ContextMenuMgr\Locks`，不与正常根共享锁；同样为 2 MiB/5 卷。LocalSystem 的 TEMP 可能位于 Windows 系统临时目录。双方均失败时不递归记录日志失败。TrayHost 磁盘写入失败采用 best-effort 丢弃，不干扰通知。

默认 Warning 不再强制记录成功的 Ping、快照、WPS 待审核等 routine query Start/End；Information 可恢复这些记录。mutation/进程维护操作的 Start/End、失败、超时、不确定结果保持关联 ID、命令、目标及耗时证据，即使配置 Error 也保留 request 失败。内部 Backend Warning/Error 独立按级别处理，不能被 query 分类吞掉。

OpenWith 审核的 BackendOperationStart/End 记录 `OpenWithReviewDecision=Accept/Reject` 和 `OpenWithRegistryPath`，与现有 CorrelationId、ClientOperationId、Success 一起用于区分请求意图和已核实结果；旧 `ReviewOpenWithRegistration` 空保护决定按 Accept 记录。升级前缺少决策字段的历史日志不能仅凭成功响应推断通过或拒绝。

Package discovery 按 SID 和 metadata/enumeration/manifest 阶段聚合：首个条件立即 Warning；全部失败的 package/stage/异常/HRESULT/消息与数量参与签名，前三个样本用于定位。相同条件每 15 分钟输出 `PackageDiscoveryWarningSummary` 和 `SuppressedOccurrences`；变化、恢复或容量淘汰时汇总已抑制次数。最多保留 32 个 SID/阶段条件，每条件最多 8192 字符样本；部分 enumeration 失败不会宣称其它阶段已恢复。不全局忽略任何 HRESULT，也不改变 package 枚举或 registry 行为。

“清除全部日志”在后台执行一次维护：逐流取得相同双 lease，删除精确归档名、截断活动文件，涵盖上述七种固定文件名、当前用户 emergency TEMP，以及机器 `SystemTemp`（默认 Windows `SystemTemp`）和旧机器 TMP/TEMP（默认 Windows `Temp`）内的应用日志子目录。没有活动日志/归档的流不创建 lease。未知 `.log`、状态库、设置、备份和 reparse-point 文件不处理；不搜索其它用户 profile 或自定义 service-process-only TEMP。锁住/保护或无法检查的目录/文件显示部分失败及具体路径；SYSTEM TEMP 的 ACL 可能拒绝普通前端访问，需管理员单独清理。已清理的文件不会被误报为全部成功；不停止服务，继续记录，Frontend 自动补回会话头。清理不删除 Locks 目录或持久 lease、不删除其它进程持有的旧 lock；仅在本次完整 lease 结束后按上述规则退休自己的旧路径。

设置页“打开日志文件夹”仍创建并打开 `RuntimePaths.LogsDirectory`，不打开根或 Locks；“打开数据文件夹”仍打开原有 `DataDirectory` 根。Portable 从旧 ProgramData 迁移日志时，仅在源/目标两侧取得双 lease 后 copy-if-missing 七种活动日志和精确有效归档，不覆盖、不复制 lock、不递归遍历未知目录；旧日志原件保留。其它设置、备份和 Programs 的既有迁移不变。

Windows 手工验收：分别在 Installer 和 Portable 包启动 Frontend、Service、TrayHost，确认两个同级目录及标准用户/LocalSystem 的实际写入；保留 v1.7.9 进程跨升级运行并触发轮转，确认两版本争用同一旧 lease、归档完整且不超预算；并发“清除全部日志”后继续触发日志，锁住一个归档确认部分失败；在 Logs 缺失时点击“打开日志文件夹”，确认只创建并打开 Logs，再核对“打开数据文件夹”仍是根。另测只读 Portable 根和 SYSTEM TEMP 不可访问时的实际 fallback、进程强制终止后恢复。单元测试和编译不能代替这些 SCM/Explorer/多账号验收。

报错前请收集整个 Logs 文件夹中的活动和归档日志，而非只发送 `backend.log`。复制时若遇到轮转占用可重试；不需要停止服务。正常目录不可用时也收集对应进程 TEMP 中的日志。排查超时应切换 Information 后复现，以获得成功查询的完整关联时间线；涉及未确认 mutation 的证据默认仍保留。

## 旧 writer 兼容退休

维护决定：继续兼容 #134/v1.7.9 的旧 `<active>.lock` writer。每次操作都先 Locks lease、再旧 lease，即使旧路径暂不存在也不能跳过。只有维护者明确停止支持新旧 writer 共用根（仍运行旧进程、旧包再次启动及降级均包括），并验证 Installer/Portable 停机升级约束后才可移除。一次 open/进程枚举/没有旧 lock 文件均不是安全退休证据。

## 验证与维护

`RollingLogFileTests` 覆盖滚动、所有权、并发、恢复、真实旧路径子进程竞争；`PackageDiscoveryWarningAggregatorTests` 覆盖有界告警。实际 Installer/Portable、普通用户/LocalSystem、WPF OnExit、只读根、SYSTEM TEMP 权限、并发 clear、崩溃和跨版本争锁仍需 Windows 验证。Portable 换用户/机器时同时检查 state/backup quarantine、cached identity 和本地备注，不能只改 JSON 指纹即声称多用户端到端成立。

修改 RuntimePaths、writer/lease、预算、清理、migration 或 ACL 时更新本文；路径排错只链接这里，避免其它文档保留旧表。
