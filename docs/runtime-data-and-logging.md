# 运行时数据、身份与日志

## 路径与文件所有权

[RuntimePackageManifest](../ContextMenuMgr.Contracts/RuntimePackageManifest.cs) 在 InProcess 编译下直接确定 Portable；Service 构建读取应用目录 ContextMenuMgr.package.json，缺失/无效默认 Installer。包种类不是 SC/FD 部署模式，也不由文件名推断。`RuntimePaths.RootDirectory=DataDirectory`：Installer 为 `%ProgramData%/ContextMenuMgr`，Portable 为 `AppContext.BaseDirectory/Data`，EXE 重命名不改 Data 相对位置。

| 数据 | 责任与保留要求 |
| --- | --- |
| frontend-settings.json | UI 偏好、备注、窗口、旧宿主策略；唯一前端设置文件 |
| context-menu-state.json / .bak / .tmp-* | schema、baseline、恢复/归属、OpenWith；由 store 操作，见[状态](state-and-monitoring.md) |
| backend-protection-settings.json | 本分发数据根最后成功写保护转换记录；物理 ACL 才是真值 |
| DeletedBackups / Quarantine | 删除恢复与损坏/foreign-host 隔离，不能当缓存清理 |
| Programs | 已注册增强菜单引用的持久脚本 |
| ProbeHost / DeepAnalysis | Portable 可重建分析程序缓存 / 每操作私有请求结果 |
| `PortableMigration/approvals-<GUID>` | 旧审批转换 before-image 与 journal，不混入状态滚动备份 |
| Cache/MenuLists | 可丢弃呈现 DTO，不是授权或恢复依据 |
| Logs / Locks | 根下同级，活动/归档日志与持久同步 lease |
| portable-startup-transaction.marker | 旧 Service Portable 未完成启动事务的删除 veto |

Installer/Portable 独立保存设置与写保护提交记录，却可能操作同一 HKLM 和当前用户 HKU ACL。关闭宿主或删 JSON 不解锁；观察/收敛由[注册表模型](registry-model.md#registry-write-protection)统一定义。

## 文件权限与设置提交

Service 在 logger/store 前 best-effort 修复根 ACL、预建 Logs/Locks，授 Builtin Users Modify 并修已有子项继承。因此 ProgramData/Portable Data **不是防同机获准用户篡改的安全边界**；文件指纹/路径校验不能代替 ACL 授权。设置保存权限失败先请求 RepairRuntimeDataAcl Pipe 再重试一次，仅 Pipe 不可用用窄 bootstrap fallback，不把它扩为注册表解锁。

[FrontendSettingsFile](../ContextMenuMgr.Contracts/FrontendSettingsFile.cs) 使用按规范化路径命名 mutex、同目录唯一临时文件、flush-to-disk、原子替换。普通保存与旧提升启动事务必须条件保留对方生命周期字段，不覆盖其它偏好。JSON 为 camelCase、数字枚举；兼容旧缺字段默认值，损坏/不可读生命周期策略不能变成自动删除授权。SCM 删除仍独立核实际身份/配置，见[生命周期](runtime-lifecycle.md)。

InProcess 在确认 Service 停止前不打开可写设置/状态，关键 load/save 复查 SCM。Data reparse 仅接受 [PortableDataOwnershipPolicy](../ContextMenuMgr.Frontend/Services/PortableDataOwnershipPolicy.cs) 验证的 Scoop stable/beta：版本目录 Data 精确指向同一 Scoop 根 `persist/<package-id>/Data`，持久目录链为普通目录；允许 apps/id/current 的版本 junction，但拒跨包、跨 root 或任意外部 Data link。该策略不构成全局 writer lease。

## 身份与备份归属

[RuntimeIdentityFingerprint](../ContextMenuMgr.Contracts/RuntimeIdentityFingerprint.cs) 使用 UTF-8 `ContextMenuMgr:HostIdentity:v1|<MachineGuid>|<SID>` 的小写 SHA-256，MachineGuid 优先 Registry64；完整指纹用于匹配、12 字符前缀用于目录。kind/version 是格式契约，不因重构改变。`RuntimePaths.HostIdentityPath` 虽声明 host-identity.json，当前没有该独立文件读写消费者；实际身份在 state envelope/backup/cache 中。

[RuntimeHostIdentityProvider](../ContextMenuMgr.Core/Services/RuntimeHostIdentityProvider.cs) 缓存首次可信结果，未知可重试。Service 来源为交互 fallback，不是每请求 Pipe SID；InProcess 注入保留原用户 SID，创建 Core 前要求 MachineGuid/SID 可信。不能从共享 provider 推导逐请求/多用户 host binding。

Portable foreign-host state 移 Quarantine 后重新采纳本地；legacy raw 仅可信身份时迁移。DeletedBackups 按 host-prefix 分目录，外来/旧根备份隔离，恢复仅当前 scoped 目录，不能导入另一 Windows/用户 `.reg`。隔离目录片段只允 ASCII 字母数字/连字符/下划线、截断 32，完整指纹匹配不因此缩短。

hostIdentity 不保存原 MachineGuid/SID，但 OpenWith 授权有 SID/物理 HKU 路径，DTO/日志也有用户路径。frontend-settings 的 ContextMenuItemNotes 仍 item/registry-bound，未独立 host 隔离；可移动语言主题不代表备注/备份都跨机器适用。备份记录/Programs 的绝对引用在移动目录或 Scoop 版本切换后仍需检查，不能仅凭 Data 保留宣称恢复可用。

## 迁移与遗留 Portable Data

BackendRuntime/FrontendSettingsService 的旧 LocalAppData、ProgramData、ProgramData/Data 路径保留 copy-if-missing：目标优先、源不删不覆盖，Portable 另复制缺少的已知日志/备份/Programs。日志按双 lease 复制，锁文件不是普通数据。维护决定：旧布局发布下限未完整核实，保留可达路径，直到明确停止支持且核实状态/备份不丢失。

[PortableLegacyDataInspector](../ContextMenuMgr.Frontend/Services/PortableLegacyDataInspector.cs) / [PortableApprovalMigration](../ContextMenuMgr.Frontend/Services/PortableApprovalMigration.cs) 在身份匹配、Service 停止、旧 Data writer 可排除后处理已发布 Service Portable 数据。未完成旧 startup marker 或无法核实数据阻止可写启动；不凭固定服务名/新 current junction 猜旧归属。

匹配持久指纹且含 pending 的 classic/Win11/WPS 转换另需用户确认。只对物理来源/代际读回可识别项解除审批，desired/observed 沿核实结果；缺失/替换/冲突保留 unresolved，删除备份与 OpenWith section 原样保留。转换不改 ACL、autostart 或 SCM；Portable 不读取 Installer 数据文件以替它提交保护设置。

原始 JSON 存 `PortableMigration/approvals-<GUID>/before.json`，proposed 经生产 parser 验证，journal 记录完整前后 SHA-256、host/Data 归属；同卷 File.Replace 一次发布，原 `.bak` 不替换。中断后只核主文件 hash 为 before 或 proposed，分别记 unapplied/committed；两者都不符则停并人工恢复。journal 不授权再写注册表/SCM。回退前关闭所有 writer、备份当前 Data，按原像/hash 核恢复，不把恢复 JSON 当恢复旧后台策略。

OpenWith 遗留 VisibilityIntents 在 Portable 按请求只读核实/提交状态，未决仅锁对应注册，不批量迁移授权或重放写；业务见 [OpenWith](openwith.md#显式持久保护与-journal)。

## 列表缓存

[MenuListCacheService](../ContextMenuMgr.Frontend/Services/MenuListCacheService.cs) 路径为 `Cache/MenuLists/<prefix>/<完整 fingerprint>/<scope hash>.json`。两分发均按设备/用户隔离；Service 前端用当前进程 SID，Portable 用已验证原用户 SID，不能借 Service 缓存身份。schema 1 envelope 核完整 fingerprint/kind/version/scope，不信任目录前缀；身份未知只内存缓存，不读写其它身份目录。

仅保存各范围/来源分区最后完整结果，含有效零项。单文件 32 MiB、当前身份目录 128 MiB，按最近使用淘汰当前目录 JSON，不清别的用户/设备。拒 reparse 文件，损坏/未来格式只当缓存不可用；同目录唯一临时文件 flush/replace，失败保旧缓存，不 UAC。

mutation 权威结果更新已加载范围，退出可 Flush；不完整发现/在途写不保存中间态为完整缓存。reset 增缓存代次、清当前身份，迟到扫描/写盘不能复活旧内容。缓存不恢复 baseline、保护授权、provenance、Busy/Unknown；合并协调归[前端](frontend-wpf-ui.md#列表缓存与合并)。

## 日志与预算

[RollingLogFile](../ContextMenuMgr.Contracts/RollingLogFile.cs) 是共享 append/rolling/retention；FrontendDebugLog、Backend FileLogger、TrayHostLogger/emergency writer 保留各自调用/级别，不复制轮转实现。

| 活动文件 | 用途 | 每卷/归档数 |
| --- | --- | --- |
| frontend-debug.log / backend.log | UI/请求/探测；Pipe/注册表/monitor | 各 5 MiB / 10 |
| frontend-crash.log | 前端未处理异常 | 2 MiB / 5 |
| trayhost.log | 通知/图标/激活 | 2 MiB / 5 |
| bootstrap.log / service-startup.log / backend-fallback.log | 提升维护、早期启动与 fallback | 各 2 MiB / 5 |

活动文件另计。归档为 `<stream>.archive-<UTC timestamp>-<reason>-<guid>.log`，只清本流精确名。Frontend 主实例取得 mutex 后建会话头（时间/PID/Session），正常退出写 shutdown 并归档；崩溃保当前卷，下次 recovered，正常退出后无活动文件可属预期。Backend/TrayHost 写入时轮转。

写前按 UTF-8 bytes 限卷；超大事件保首尾并标 LogEntryTruncated。旧巨型活动文件只保至多一卷尾部并标 LegacyOversizedLog，成功 flush 后移旧原件；失败留原，不继续向巨型卷追加。归档被锁/拒绝时不突破预算，失败后 30 秒再试。普通 append 不扫目录、每条后关数据句柄，没有无限后台队列。

默认 Warning 不强制记成功 routine query Start/End；Information 用于完整查询时间线。mutation/维护失败、超时、未知结果保关联 ID/目标/耗时，即使 Error 配置仍保 request failure。OpenWith 审核日志额外 Decision=Accept/Reject、物理路径，旧 nullable 请求按 Accept；历史缺字段不能靠 Success 猜决策。

Package discovery warning 按 SID/阶段与全失败签名聚合，首条立即 Warning，相同 15 分钟汇总 SuppressedOccurrences，变化/恢复/淘汰先汇总；最多 32 条条件、每条件 8192 字符样本。不是忽略 HRESULT，也不改变扫描覆盖。

## 双 lease 与旧 writer

每次 append/recovery/rotation/clear 固定取得 **`Locks/<active>.lock` → 旧 `Logs/<active>.lock`**，完整操作结束才释放。旧进程可能仍运行、旧路径可重新创建，不能因一次独占 open、无文件或进程枚举就跳旧 lease。异步每 lease 至多 1 秒，同步 best-effort 250 ms，失败可丢该日志但业务异常仍传播。

仅七个已知 stream 的零字节普通旧 lock 在持完整双 lease 操作结束时标 delete-pending，关句柄后删除；未知/非空/目录/reparse 不删，不移动/复制活同步原语。目标 Locks 冲突时拒无锁写。维护失败有界写 Trace/独立 TEMP（每进程至多 8 条、每条 1024 字符），避免递归。

兼容维护决定：保留 v1.7.9 旧 writer 双 lease，直到明确停止新旧进程共用根（含旧包再次运行/降级）且核实停机升级约束。无旧 lock 不等于安全退休条件。

## fallback、收集与清理

普通根不可用，早期启动/bootstrap/crash/fallback 独立尝试该进程 `%TEMP%/ContextMenuMgr/Logs`，同级 Locks，2 MiB/5；SYSTEM TEMP 可是系统目录。两处失败只 Trace/丢诊断，不递归。TrayHost 日志失败不阻通知。

“清除全部日志”后台逐流取同一双 lease，删精确归档、截活动，覆盖正常根、当前用户 emergency TEMP、机器 SystemTemp 和旧机器 TMP/TEMP 的应用子目录。未知 log/状态/备份/reparse 不碰，不搜其它用户 profile 或自定义 service-only TEMP。不删 Locks/持久 lease，不停服务；部分拒绝明确路径和结果，不称全成功。Frontend 清后补会话头。打开日志入口只建/开 Logs，数据入口仍根。

Portable 从旧根迁日志只在源/目标双 lease 下 copy-if-missing 七种活动及精确归档，不复制 locks、不递归未知目录。报错收整个 Logs 活动+归档及对应 TEMP，非仅 backend.log；轮转占用复制可重试。涉及保存/身份还保 state/current/bak/Quarantine 元数据，敏感内容脱敏。

RollingLogFileTests/MenuListCacheTests/ContextMenuStateStoreTests 保护有界存储与竞争。真实普通用户/LocalSystem ACL、跨版本 writer、只读 Portable、清日志并发和强制终止仍需 Windows 验证。
