# OpenWith 注册、可见性与授权

## 来源与范围

[SpecialMenuService](../ContextMenuMgr.Core/Services/SpecialMenuService.cs) / [OpenWithRegistration](../ContextMenuMgr.Core/Services/OpenWithRegistration.cs) 管理用户及机器 Classes 的 Applications；[OpenWithMonitoringService](../ContextMenuMgr.Core/Services/OpenWithMonitoringService.cs) 协调监控、审核、授权及可见性 journal。普通管理两宿主共用，连续工作流仅 Service 调度。

必须区分物理应用注册、Explorer 对某扩展名显示的候选、默认处理程序。页面开关只表示**选定物理 Applications key** 的 NoOpenWith；HKU/HKLM 同名项分别显示/修改，不代表最终 merged HKCR。以下独立来源均不随这个开关或软删除自动改变：

| 来源 | 当前用途 |
| --- | --- |
| `HKU/<SID>/Software/Classes/Applications`、`HKLM/SOFTWARE/Classes/Applications` | 可管理物理注册；64 位系统固定 Registry64，否则 Registry32 |
| Classes `.ext/OpenWithProgIDs` 与对应 ProgID | 只读候选引用，不能当 Applications 副本 |
| 用户 FileExts `.ext/OpenWithList`、OpenWithProgids、UserChoice | 使用记录/候选/默认选择证据；不写 Hash |
| RegisteredApplications → Capabilities/FileAssociations | 独立能力声明，只读 |
| AppX/MSIX FileTypeAssociation | 包声明，只读，不改 manifest 或生成的 ProgID |

NoOpenWith 不保证应用从所有候选列表消失；删除调用链依赖的 Applications 注册也可能影响默认应用启动。默认选择由 Windows 设置管理，不使用 UCPD/关联 ACL 或安装器拦截扩大范围。WPS 关联/图标/ShellNew 属[专用机制](special-menus.md#wps-与-microsoft-office)。

身份统一要求认证交互 SID、loaded hive/native view，即使操作 HKLM 也不能缺用户，不要求 SessionId。不选另一用户，不创建替代 SID 根。token 与跨账户边界归[进程文档](process-and-privilege-flows.md)。

## 注册结构与可见性归属

枚举含无 command、DropTarget、DDE、DelegateExecute、ExplorerCommandHandler 或级联等未验证结构，保留真实物理项/只读原因；它们不因 Windows ACL 可写而变为可管理。无常规 command 用 app key 作 Id，不制造 command。普通 command-bearing verb 保留既有物理 command Id。FriendlyAppName 优先，其次目标 FileDescription，再文件名；图标可为空，不伪造目标。

禁用仅在 NoOpenWith 不存在时写空 REG_SZ，并写 `ContextMenuMgrPlus.OpenWithVisibility`，在同一短生命周期 TxR 提交。启用仅撤销与该物理路径、所有 command-bearing verb 代际、原类型/数据匹配的归属值。状态如下：

| 归属 | 含义及操作 |
| --- | --- |
| Enabled | 无 NoOpenWith 且无 marker |
| Owned | marker、精确值和命令代际匹配；可受管恢复 |
| Unknown | 有值无 marker，含可能的旧版值；保留并拒绝普通启用 |
| Changed | marker/数据/命令改变或孤立 marker；保留并拒绝普通启用 |

不能按空字符串、应用名或旧记录猜归属；尚无带恢复快照的显式 legacy recovery。UI 给出导出准确物理 key/核查提示，不通过弱化 provenance 解除第三方禁用。

## 创建、编辑、删除

OpenWith 自有串行 gate 保护本程序快照/mutation。TxR 不可用/提交失败直接报错，没有非事务 fallback；外部非事务写入可使事务冲突，不能覆盖它。

| 操作 | 提交契约 |
| --- | --- |
| 创建 | 当前用户 Applications/app.exe/shell/open/command 与 FriendlyAppName 一事务；目标为无变量绝对文件路径，leaf disposition 必须新建。用事务中已打开的 SID hive 创建，避免卸载时造替代根；已有/安装器抢先创建项不覆盖 |
| 编辑 | 表单打开时捕获 ExpectedEditStamp；事务内核 stamp、原 command 和结构后一起写名称/command。可改参数，不能改目标 exe；保留 String/ExpandString、其它值/ACL。比较原始未展开 token，不以 SYSTEM 环境证明 exe 相同。有 ownership marker 时不能改 command 代际，须先受管启用 |
| 删除/恢复 | RegRenameKey 移到 sibling `.deleted`/原名，保留整树/ACL/类型/开关；源缺、目标冲突、backup metadata 无效均拒绝，无 copy/delete fallback。fresh read-back 核源缺/目标存在 |
| Purge | 仅所选且验证归属的 `.deleted` 树，所有子键纳入同一 TxR，提交后确认缺失；不触碰安装器重新建立的原名注册 |
| Store 入口 policy | NoUseStoreOpenWith 同步 HKLM/当前 HKU 并回读；一个 hive 失败可留下另一已写状态，必须刷新核对，不宣称跨 hive 原子 |

Create/Update 提交后的 read-back 失败/不一致返回 `OpenWithOperationUncertain`，不能称“未改变”。前端串行查询/操作，失败/超时只权威查询，无法确认锁条目到后续刷新；迟到通知也重查，旧快照/旧失败不能覆盖新结果。旧客户端缺 edit stamp 时拒绝编辑，不用新 stamp 替旧表单背书。

**兼容决定（#136）：** 支持已发布 sibling `.deleted` 和重复 `.deleted.deleted` 恢复，活动/备份独立物理 Id，冲突时都展示。仅恢复 DTO 指定且属原 app 的备份；历史残缺备份不能凭后缀判完整，缺 command 时只读、不 Undo/Purge，仍阻止覆盖。保留到明确停止支持该格式/完成归属核实，不编造版本下限。部分 Explorer 是否将 sibling backup 当额外候选未完成普遍验证，rename 不等于已观察候选移除。

## 只读来源检查

已发布 `InspectOpenWithSources(ScopeValue=.ext)` 和 `OpenWithAssociationInspection` DTO 保留，普通页面不发请求、不展示原始结果。它读所选扩展名的 Applications SupportedTypes、Classes/FileExts 引用、Capabilities 和用户包声明；每条保存准确物理路径，HKU/HKLM 同 ProgID 显示 MultipleRegistrations，不猜有效处理程序。Resolved 只说明引用解析，不证明 Explorer 展示或授予修改权限。

[OpenWithSourceInspection](../ContextMenuMgr.Core/Services/OpenWithSourceInspection.cs) 限每目录 4096 名、总证据 4096、包 512、manifest 8 MiB 字符、诊断 64 条；25 秒协作预算，单次同步 API 不可抢占。拒绝访问/超限/包错误明确不完整，结果不是跨来源原子快照。普通定时刷新不触发该扫描。

## Service 监控与审核

Installer 的 `InterceptionSettings.OpenWith=false` 暂停后续 Applications 轮询，包括新增/变化隔离和已授权规则的自动纠正；已开始的一轮可完成。保留 baseline、审核、rules 和 journal，手动管理、审核决定及只读 journal 核对仍可用；重新开启清理内存稳定窗口，按原有稳定条件重新比较持久 baseline，因此关闭期间的变化也可能送审。偏好持久化与宿主边界见[状态与监控](state-and-monitoring.md#installer-拦截设置)。

Applications 任务由 ContextMenuRegistryMonitor 独立调度，上轮结束后默认等 5 秒，不等待 classic/Win11 全扫描或 catalog gate；Stop/Completion 等两个任务退出。每轮新开 native HKU/HKLM，无长期 handle/RegNotify watcher；每 root 至多 4096 名，发现 15 秒协作预算。

用户来自认证 Pipe 及每 30 秒 WTS active/connected/disconnected 交互 token，执行时再查 loaded hive/Classes。同 SID 多 Session 共 baseline，不同 SID 独立，HKLM/HKU 同名分开。新监控/session reset 等 30 秒，初始及单项/缺失需稳定 10 秒；不完整/权限失败暂停采纳并退避 30 秒。首次/重置（可零项）静默采纳；已有 baseline 稳定后可发现离线新增，两次轮询间短暂变化可能不可见。

新增/改变/重注册须**先核实隔离成功，才送审**；第三方原有禁用保留。只读结构不尝试隔离、不进入普通注册审核；旧此类普通 review 在查询隐藏、稳定轮询后清除，但未完成 journal/保护冲突仍保留。已核实隔离失败不占角标，同一代际不重复写，注册变化后重评估；未知写结果保留 journal，只读核对。

| review | 队列语义 |
| --- | --- |
| New/Changed/ReRegistered | 已核实禁用，可按最新代际 Accept/Reject；稳定缺失后重现为 ReRegistered，未观察缺失的同内容重写为 Changed |
| Conflict | 检查并停止/重授权保护，不提供普通接受拒绝 |
| Uncertain | 禁止决策，等待 journal/物理事实核实 |
| IsolationFailed（旧） | 非待审批，轮询清理旧记录 |
| Reapplied/Missing | 信息/规则状态，不制造活动审批 |

`GetOpenWithPendingReviews` 只读持久 review/journal/attention 的精确路径，至多 8192 身份、15 秒预算；不全扫、不建立 baseline、不写注册表/生成 review。返回强类型 snapshot 和 BaselineEstablished；单项不可读为 Uncertain/可见性 null，整体身份/状态错误使查询失败，前端保留队列。

`DecideOpenWithReview` 仅提交路径、generation、Accept/Reject，SID 来自认证。generation 结合审核版本、SID/path 和整树 raw values/types/last-write 指纹（最多 512 节点、深 16、4096 值、1 MiB 材料），超限 fail closed；与稳定观测和 fresh read 一致，解除隔离时 TxR 内再核。重建同内容也可使旧决定失效。Accept 仅撤销本次匹配隔离，原已禁用项确认后仍禁；Reject 核关闭后清审核，不删注册、不自动授权。保存成功才移队列。

保留 nullable `ReviewOpenWithRegistration`：true/false 管保护，null 将准确代际转同一 Accept；无未决审核/有效代际则拒绝。普通开关不确认 review，待审核不能绕中央队列启用或授权。

## 显式持久保护与 journal

只有可管理、Owned 已核实禁用的 **HKU** 注册可单独授权，HKLM 仍手动；外部/旧 NoOpenWith 不构成 policy。规则保存 SID/path、全部 command-bearing verb 代际、字面 exe 路径与 SHA-256、授权、累计 attempts/backoff/outcome。

exe 必须存在于固定本地盘、≤128 MiB，无变量/UNC/reparse 祖先。准备纠正时保持防替换读取句柄并校验 identity；publisher/product 不作身份，更新二进制/版本路径/command 需重新授权。已 Owned-disabled 的快速满足分支不每轮 hash。

纠正先 fresh read、在 store gate 复查授权并**持久预留 Uncertain attempt**，再执行原 TxR/fresh read-back，最后保存 Reapplied/时间/review。每次授权至多三次，持久退避 30/120/270 秒；之后再开启转 Conflict。失败/取消/结果保存失败保留 Uncertain，下一轮只确认已禁用或送冲突，不盲重写。

普通 visibility、隔离和批准共用 durable journal：身份/代际校验→保存 reservation→TxR/回读→提交状态。Enable 在预留期间暂停该路径自动保护，物理/保存均确认才撤授权，失败保留；Stop protection 仅撤授权不改可见性。缺失仍保留 rule-only 或备份卡片供撤授权，不自动 rename/purge/覆盖备份。

Registry 与 JSON 无共同事务。遗留 VisibilityIntents 核对完整原 generation 不变可解除 journal并保留 review/rule；目标可见性、归属和非可见内容都匹配才提交结果，其余继续 Uncertain。Portable 在页面刷新/写请求时调用同一只读恢复，不启动 poll/审批；未决 journal 只锁对应物理项的创建/编辑/开关/删除/恢复/清理，其它项可继续。不能把旧工作流数据存在解释成后台已启用。

## 数据、通知与验证

独立 schema-3 openWith section 保存 users/baseline/reviews/rules、generations/reviewVersions/visibilityIntents/missingRegistrations/pendingIsolations/quarantines；旧缺字段为空且保留既有数据。历史未变 baseline 补指纹不制造送审洪泛；schema 2/raw 升级不造授权。原子保存/跨 section 合并/reset 归[状态](state-and-monitoring.md)；reset 撤规则和基准，不删除 NoOpenWith。授权 section 含 SID/物理路径，不能声称整个文件无身份信息。

OpenWithChanged 广播限定同认证 SID，只使 UI fresh query。仅持久未解决数>0 的监控通知触发 TrayHost Win32 审核气泡，诊断/null 计数不造审批。气泡统一 OpenApprovals，不按代表 DTO/最近通知猜历史点击项；旧显式 OpenWith 控制命令/--open-openwith 页面激活保留。

OpenWithRegistrationTests 保护真实临时树、TxR、归属、backup、代际/journal 和 SID。Debug F12 工具只在当前用户创建精确 GUID+owner 标记的模拟注册，先只读确认后端 baseline，再有界查询真实队列；不制造 review/通知，不执行目标程序，仅清自身活动注册，不清 backup/rules，Beta/Release 排除。真实 Windows 需验跨 SID/Pipe、HKLM、安装器重建/更新、丢响应、三次保护后停止、隐藏托盘激活、重启持久化及多种关联来源下 Explorer 的实际候选与默认启动。
