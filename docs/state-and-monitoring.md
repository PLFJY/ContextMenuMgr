# 持久状态、监控与审核

本文是常规菜单/Win11/WPS baseline 和状态库格式、合并、恢复的权威说明；物理写入见[注册表模型](registry-model.md)和[Win11](windows11-context-menu.md)。OpenWith 使用独立 section，其规则与时序只在 [OpenWith](openwith.md) 定义，不套用常规隔离矩阵。

## 入口与保存格式

- [ContextMenuRegistryCatalog](../ContextMenuMgr.Core/Services/ContextMenuRegistryCatalog.cs)：`RunPersistentStateOperationAsync` 串行快照、审核、删除/恢复与 reconciliation 的 Load → Merge → Save。
- [ContextMenuRegistryMonitor](../ContextMenuMgr.Backend/Services/ContextMenuRegistryMonitor.cs)：常规轮询、稳定内存 baseline、session 重建；另独立调度 OpenWith Applications 轮询，完整扫描耗时不能阻塞其稳定观测。
- [ContextMenuStateStore](../ContextMenuMgr.Core/Services/ContextMenuStateStore.cs)：store gate、schema parser、原子替换、隔离与恢复。
- [PersistedContextMenuState](../ContextMenuMgr.Core/Services/PersistedContextMenuState.cs)：desired/observed、pending、删除备份、visibility provenance、子菜单引用、Win11 恢复日志。
- [ContextMenuChangeClassifier](../ContextMenuMgr.Core/Services/ContextMenuChangeClassifier.cs)：身份与开关状态变化比较；菜单内容及恢复元数据不参与 Modified 判断。

当前 envelope 为 `schemaVersion=3`，包含 `hostIdentity`、`states` 和独立 `openWith`。OpenWith 的 per-SID reviews/generations/reviewVersions、可见性操作 journal 与缺失身份均属于该独立 section；中央待审批读取它们，不向 states 添加伪经典项，也不由通知反向生成审核。旧 schema-3 缺新增集合时保留已发布 reviews/rules，空集合兼容加载；读回失败不清空审核。仍读取 schema 2 与 legacy raw dictionary，不由迁移凭空生成授权规则；未来 schema 拒绝读取，不能当损坏清空。普通 Save 在 store gate 中重新读取并保留最新 OpenWith section；OpenWith callback 同 gate 读取/合并最新常规 states 后保存。catalog gate 与 store gate 各有职责，不能以单次 Load/Save 自身有锁推断整段 read/merge/write 安全。

ShellVerb provenance、Win11 `Windows11BlockBackups`、Pin to Start provenance、删除备份和禁用的 SubCommands 引用属于恢复/归属信息；不能作为外部变化身份。各自兼容条件由对应子系统说明。

文档图标修复使用独立的 `internal:document-icon-repair|<SID>` 恢复记录，SourceRootPath 为 `internal:document-icon-repair`，新增 `DocumentIconRepair` 字段包含归属 SID、Enabled 选择及按 Office ProgID 保存的原始默认值/类型；历史记录缺 Enabled 时按 true 读取，保留旧恢复语义。它不参与普通菜单 baseline、Added/Modified 或缺失清理，普通 Load/Merge/Save 与 OpenWith 合并必须保留它；缺修复记录的历史 schema-3 表示尚无显式选择，按物理图标推断显示，不从中伪造旧原值。开启前必须先经 catalog 持久 gate 原子保存备份，保存失败不写注册表；关闭确认物理恢复后才清空备份，并保留 Enabled=false 的空偏好记录；没有原始备份的关闭只保存偏好，不改图标。再次开启从当前物理状态重新捕获原值，不能复用上次关闭后的旧快照。记录先于物理修改保存，进程中断可能留下已修复、部分修复或未修复状态，存在记录不等于 Applied；没有记录也不等于未修复。启动/刷新直接核对物理图标，尚无明确选择时实际已正常即显示已修复；有明确 Enabled 选择则优先使用用户意图，不能以图标正常覆盖主动关闭状态。CanRestoreDocumentIcons 单独表示有无精确撤销依据；无历史原值时不凭空生成旧 WPS 图标，关闭只持久保存偏好。只读状态检查不自动重放。关闭操作允许目标已是备份原值，因而可撤销部分中断；出现其它新值则保留并拒绝覆盖。最终保存失败会条件回滚并保留/重存原恢复记录，保存/回滚仍失败时报告失败并保留不确定性，不能仅凭响应认定状态一致。

任一用户仍有待撤销图标备份或备份完整性无法确认时，显式 ResetStateDatabase 拒绝清空，要求先关闭修复恢复原设置，避免丢失撤销依据；不含备份的单纯开关偏好可随显式重置清除。状态损坏/备份恢复不保证找回最近原值，无法取得原始恢复记录时不能宣称可撤销；历史服务不理解此新增字段，降级前应先关闭修复。物理作用域与 UI/协议兼容见[SpecialMenu](special-menus.md#wps-与-microsoft-office-共存)。

## 原子保存与损坏恢复

同目录唯一 `.tmp-<guid>` → write-through flush/close → 生产 parser 验证 → `File.Replace` current，保留已验证旧 current 为 `.bak`。无 current 时安装新文件；临时文件不是权威 generation，旧于 24 小时的遗留文件 best-effort 清理。

仅 JSON/结构损坏触发恢复：保留原文件至 `Quarantine/corrupt-state-...`，验证 `.bak` 后恢复；无有效备份则返回空状态，由带交互用户的完整快照重建 baseline。读写 ACL/I/O 失败和未来 schema 不走 corruption reset。恢复本身不写注册表；旧备份可能缺少最近本地意图，通知只报告恢复/重建，不保证这些意图全部找回。

Portable 的 foreign-host 隔离先于使用旧状态；实际 identity 来源、缓存边界和备份目录限制见[运行时数据](runtime-data-and-logging.md#portable-host-identity)。Installer 不应用同样的 foreign-host guard，不能声称共享根文件是每用户独立数据库。

## 状态库与显式 baseline

常规菜单与 WPS/Office 合成项共享 JSON 文件，但各自使用独立的显式 baseline 标记：

- `internal:baseline:regular:v1`
- `internal:baseline:wps-office:v1`

不能再用“状态库中存在任意记录”推断某一数据源已经建立 baseline。即使首次扫描结果为零项，也必须写入对应标记；否则未来第一个真实新增会被误当成首次采纳。

只有能够解析到交互式用户上下文的完整快照才允许创建首次 baseline。无 SID 的服务早期快照可以用于显示和诊断，但不得提交不完整 baseline。常规快照、WPS 快照、监控 reconciliation 和用户操作通过同一个持久状态操作门串行执行，避免多个“Load -> Merge -> Save”流程互相覆盖。

首次采纳的每个实际项同时保存：

- `ObservedEnabled = 当前注册表开关状态`
- `DesiredEnabled = 当前注册表开关状态`
- `IsPendingApproval = false`
- 当前显示名、命令、图标、CLSID、路径和属性元数据

因此首次运行时，原本已经关闭的菜单也会形成 `DesiredEnabled=false` 策略；监控运行期间若相邻稳定快照观察到它被第三方重新打开，后端可以静默关回去。启动首轮已经存在的差异属于离线修改，不走这条纠偏路径。

## 六条外部变化核心规则

下表是拦截、状态库和 UI 提示的行为矩阵；自动写入适用于具备安全自动禁用能力的项。只读 PropertySheetHandlers、Windows 受保护命令、共享/发现不完整的 Win11 CLSID 等不会因此获得 mutation 权限，其限制见对应主文档。后续改动不得引入与此表冲突的 Reappeared 或泛化 consistency 分支。

“运行期间”指后台服务的监控已运行并建立稳定内存基准；“停止后重启”指监控停止期间发生变化，之后重新建立启动基准。关闭前端窗口但保留后台运行仍属于运行期间，窗口是否可见不作为判定条件。关闭策略见[生命周期](runtime-lifecycle.md#前端与服务关闭)。拦截由轮询发现后执行，不保证外部写入发生时立即阻止。

| 编号 | 场景 | 后端行为 | 前端状态 |
| --- | --- | --- | --- |
| 1 | 软件运行期间出现未知菜单项 | 下一轮监控发现后禁用并写入状态库，进入待审核；隔离失败时保留为未知项并在后续轮询重试 | `Added` + `IsPendingApproval=true`（成功隔离后） |
| 2 | 软件运行期间，已知项从开变关 | 不自动重新打开，保留旧 baseline 供用户确认 | `Modified`，不再叠加“状态不一致” |
| 3 | 软件运行期间，用户已关闭的已知项（`DesiredEnabled=false`）在相邻稳定快照中从关变开 | 静默重新关闭，继续保留 `DesiredEnabled=false` | 纠偏成功后无待审核、无外部修改、无 generic consistency |
| 4 | 软件停止后出现未知菜单项，重启时发现 | 不隔离、不自动禁用，等待用户确认当前变化 | `Added`，不进入待审核 |
| 5 | 软件停止后已知项开关改变，重启时发现 | 无论开变关还是关变开都保留当前注册表状态，等待用户确认 | `Modified`，不待审核 |
| 6 | 实际注册表项已删除 | 完整快照连续确认缺失后，从活动 baseline 移除 | 不显示 Removed、不参与以后比对 |

“连续确认缺失”当前为两次具有交互用户上下文的持久快照，用于避开注册表枚举瞬态。上下文不完整的服务快照不得清理状态。

**设计约束：** 已知稳定 Id 的“外部修改”（`Modified`）只比较实际开关状态与保存的 `DesiredEnabled`。名称、菜单文字、命令、CLSID、图标、程序路径、说明、分类和显示属性等菜单内容不在外部修改检测范围内，也不作为已知项静默关闭的触发条件。开关状态未偏离保存意图时，完整持久快照自动更新这些内容，无需用户确认。`DesiredEnabled=null` 不凭旧 `ObservedEnabled` 推断外部修改。

未知 Id 的 Added 与运行时新增隔离继续按上表处理。物理写入中的代际指纹、原值及恢复归属校验仍用于避免覆盖外部数据或恢复旧注册项，不用于生成“外部修改”标记；具体约束见[注册表模型](registry-model.md)。OpenWith 与 WPS/Office 的独立审核不套用本节的内容采纳规则。

批量永久清理在 catalog gate 内一次加载、按分类/认证来源与确认时 DeletedAtUtc 校验、一次保存选中记录的移除；恢复或重新删除的记录跳过，不扩大到确认后新增记录。只有持久提交成功才清理备份，清理失败单独报告，不恢复已提交记录，也不触碰未选择的状态和 OpenWith section。

应用主动执行 Delete 时产生的 `.reg` 备份属于恢复记录，不属于活动监控 baseline。它可以暂时保留以支持 Undo Delete，但不参与新增、修改或重新出现分类。若相同注册表 key 再次真实出现，旧恢复记录和旧备份会被清理，该 key 按普通未知 `Added` 处理，不再使用 `Reappeared` 状态机。

File Types 按需批量项用完整 HKLM/HKU 物理路径派生单独的批量 Id 保存删除备份，避免同逻辑 Id 的两份物理来源覆盖彼此恢复记录。该记录仍属恢复元数据，不建立普通启动 baseline；已删除项在批量清单中保留供 Undo。若已删除记录所指路径由外部重新创建，批量删除拒绝覆盖该记录和备份，待权威状态清理或人工检查；只读核对不能把“状态显示已删除但物理键又出现”报告为已确认成功。

## 实现时序

### 状态库缺失或被重置

```text
解析 frontend userContext
-> 枚举常规注册表 + Win11 项
-> 当前状态全部写入 regular baseline（包括已关闭项）
-> 写 regular baseline marker
-> 枚举 WPS/Office 合成项
-> 当前 WPS 状态全部写入 baseline，全部已确认
-> 写 WPS baseline marker（即使当前为零项）
-> 返回无 Added / Modified / Pending / generic inconsistency 的快照
```

首次 baseline 不能经过普通“未知项”运行时隔离路径。WPS 的默认打开方式、图标覆盖和 ShellNew 注入只要在重置时已经存在，都作为当前事实采纳，不进入待审核，也不暴露外部变化徽标。

### 运行时轮询

```text
读取持久状态
-> 获取带交互用户上下文的实际快照
-> 与 monitor 上一个稳定内存快照比较
-> 仅对本轮确认的“上一轮关、本轮开”执行 DesiredEnabled=false reconciliation
-> 如有写入，只重新枚举一次
-> 比较稳定 Id 和保存的开关状态，吸收无开关差异项的最新元数据
-> 未知 Added：隔离并待审核
-> 已知 Modified：只高亮
-> 连续缺失：移除活动 baseline
-> 用 post-reconciliation 快照更新 monitor knownItems
```

监控循环独立于前端 Pipe 连接运行。普通开关、Win11 blocked list 和用户级 Classes 必须继续使用 frontend/interactive SID，不能使用服务进程 HKCU。
常规扫描只枚举 HKLM 和当前交互用户的 `HKEY_USERS\<SID>\Software\Classes`；暂时取不到交互用户上下文时，监控保留已有运行时基准，不进行新增项隔离或静默纠偏。软件内开关成功提交后，其写后条目会同步到 monitor 的内存基准，避免“用户关闭→应用在下一次轮询前重新打开”被误看成“开→开”。

### 启动/离线比对

监控启动时首先取得原始实际快照并建立内存 `knownItems`，不得先执行 disabled-state reconciliation。已有 baseline 下的未知项保留 `Added` 标记，但启动阶段不会触发 `ItemDetected`，因此不会隔离或进入待审核。开关状态无论往哪个方向变化都按 `Modified` 显示；仅元数据变化不显示标记并自动更新保存内容。只有后续两个相邻稳定运行时快照观察到关变开，才进入规则 3 的静默纠偏。

用户已关闭的项若在启动首轮已经开启，保持开启并提示“外部修改”；只要它持续开启，后续轮询也不延迟关闭。必须先观察到关闭、之后再观察到开启，且保存的关闭意图仍有效，才满足新的运行时纠偏条件。

交互式 session 登录、解锁或连接时，monitor 仍会重建内存 baseline。若可见项数量明显低于持久活动状态数量，则延后重建，避免用户 hive 尚未加载时制造运行时新增通知。

### 一致性状态

开关差异必须落入规则 2、3 或 5，因此 `GetConsistencyIssue` 不再为 `DesiredEnabled != actual` 生成 generic consistency。用户确认 `Modified` 后，`AcknowledgeItemState` 在原持久状态门内定向核对原物理来源，用当前实际值更新 `DesiredEnabled`、`ObservedEnabled` 和元数据，保存成功后直接返回已确认条目；普通传统项不执行全量经典/Win11 扫描，特殊合成项保留自身发现语义。旧 Id-only 调用优先使用持久物理来源；来源缺失或 SID/hive 无法核实不得切换到另一来源采纳。保存被 Portable host 校验跳过时不能报告成功。

generic consistency 只保留无法自动归一化的真实注册表结构冲突，以及经典 handler 同时命中旧版全局 Blocked 等诊断。它不能用于表达普通开关变化；active/disabled 双键并存已属于自动修复流程，不能再显示这条泛化提示。

### 物理注册归一化

传统 handler 双容器与多副本规则见[注册表模型](registry-model.md#传统-shellextension-物理状态)，归一化后的实际变化仍按本章矩阵分类。

### 竞争与失败

- 所有会读写 `ContextMenuStateStore` 的常规快照、WPS 快照、审核、删除/恢复和 reconciliation 必须通过 catalog 的持久状态操作门串行化。
- reconciliation 写入失败时保留 `DesiredEnabled=false`，记录结构化日志并在后续快照重试；不得伪造 `ObservedEnabled=false`，也不得转成待审核。
- 已禁用 ShellVerb 的同一稳定 Id 若被第三方重新创建为可见项，且命令等物理代际指纹改变，静默重新禁用时丢弃旧代际恢复数据、捕获新代际的原值并验证写入；旧代际恢复数据仍不得用于启用新注册项。连续两次完整快照确认删除并移出 baseline 后重新出现的项仍按未知 `Added` 处理。
- ContextMenuMgr 自己的写入必须从 post-write 快照更新 baseline，不能被下一轮识别为外部变化。
- 普通开关在物理写入和逻辑验证成功后，必须用同一次写后快照的条目更新开关状态与当前元数据（包括 handler 移动后的路径），并将返回前端的本次操作结果清除 `DetectedChangeKind`；写前条目及其 `Modified` 标记不能作为软件自身写入的结果。
- `SuppressNextDetection` 只能抑制一次由应用自身恢复/创建导致的检测，建立 monitor baseline 时必须消费。
- WPS/Office 是否已有 baseline 只看 WPS marker 或旧版 WPS state，不能被常规菜单 state 影响。

## 实现限制：未可信的 Portable identity

`ContextMenuStateStore.SaveCoreAsync` 在 Portable identity 未可信时记录 ContextMenuStateStoreSaveSkipped、标记 IsCurrentHostIdentityVerified=false 并直接返回，未抛保存异常。OpenWith coordinator 显式检查该标记；不能从其它调用方 `await SaveAsync` 无异常一概推断已写盘。设计上 mutation 应以持久提交作为成功条件，但此分支与逐调用方传播/启动无用户场景仍需 Windows 集成核查。

外来 host identity 的状态文件移入 `Quarantine` 时，完整指纹仍用于信任匹配；仅用于目录名的旧指纹前缀会限制为 ASCII 字母、数字、连字符和下划线，并截断到 32 字符。缺失身份的 `<missing>` 等占位文本不能直接成为 Windows 路径片段，以免安全隔离本身失败。

## 审核、重置与并发结果

`BackendRuntime.HandleNewItemDetectedAsync` 接收 monitor 同次扫描的用户上下文，再调用 `QuarantineNewItemAsync`；隔离失败不采纳为已稳定新项。审核 `ApplyDecision` 在 gate 内取得一次完整快照并复用：Allow 启用并清 pending，Deny 保持禁用并清 pending，Remove 走删除路径；Win11 不提供删除 package 的伪操作。

`ContextMenuApprovalIdentity` 将同一逻辑项聚合，Win11 按 CLSID 控制域去重，不等于 category-specific Id。OpenWith 注册审核使用独立 GetOpenWithPendingReviews/DecideOpenWithReview，先核实隔离再送审，通过仅解除本次隔离，拒绝保持禁用；写入和持久结果均须核实。普通 OpenWith 开关保留 review，写入/保存失败不得提前删除 Reviews 或撤销保护；不确定操作只核对、不盲重写。详细状态分类、兼容与保护规则见 [OpenWith](openwith.md#稳定与审核)。

UI 通知基线由 `WorkspaceNotificationState` 分开保存常规/WPS 去重，不能反向建立持久 baseline。WPS 前端审核刷新启动先等五秒，成功后间隔十五秒，失败指数退避到六十秒，主快照加载与该循环分开。该循环同时同步有界 OpenWith 持久审核查询，通知、页面进入、主刷新及 reset 也请求同步，不在 UI 新建高频 Applications 全扫描。查询失败保留既有队列及徽标数量。WPS 检测范围与处置见[SpecialMenu](special-menus.md#wps-与-microsoft-office-共存)。

状态库通过 `ResetStateDatabase` 重置：持有 catalog/store gates 删除 current、backup、临时 generation 和当前 host 的删除备份；OpenWith rules/reviews/baseline 同时撤销。随后完整快照采纳当前物理状态，重置不会自动启用旧禁用项。Registry Write Protection 的提交记录和 ACL 独立；状态库 reset 不改变 ACL，也不能只删提交记录来假装解锁。设置页的完整软件设置 reset 会先显式关闭并验证物理 ACL，失败时停止 reset。

## 验证与维护

已有永久测试包括 `ContextMenuStateStoreTests`、`ExternalChangeStateMachineTests`、`ContextMenuMonitoringRulesTests`、`InternalToggleBaselineTests`、`OfficeSuiteCoexistenceApprovalTests` 和 `MutationOutcomeTests`。它们覆盖格式、恢复、状态分类和竞态，不证明真实服务/Explorer。

Windows VM 手验：空库与重置（含零项）；已有 baseline 的离线新增及双向变化；运行中新项隔离失败后重试、已知关变开纠偏；两次完整缺失后重新注册；并发 WPS/普通/OpenWith 保存；损坏 current/backup、文件替换拒绝、升级/降级拒绝未来 schema。分别核对物理状态、fresh snapshot、current/backup、重启与 UI 提示。普通监控只选择当前交互上下文，不应从 OpenWith 的多 SID 支持推导常规监控覆盖所有登录用户。

修改 schema、baseline/identity、缺失确认、reset 或合并门时更新本文及相关兼容主文档；不把某次历史测试通过数量写成长期验收结论。
