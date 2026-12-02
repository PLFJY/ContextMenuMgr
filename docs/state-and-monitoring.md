# 持久状态、监控与审核

## 数据所有者与提交

[ContextMenuStateStore](../ContextMenuMgr.Core/Services/ContextMenuStateStore.cs) 拥有 JSON envelope、验证/原子替换、备份与损坏恢复；[PersistedContextMenuState](../ContextMenuMgr.Core/Services/PersistedContextMenuState.cs) 保存 desired/observed、审核和恢复元数据；[ContextMenuChangeClassifier](../ContextMenuMgr.Core/Services/ContextMenuChangeClassifier.cs) 定义常规变化分类。物理 mutation 归[注册表](registry-model.md)/[Win11](windows11-context-menu.md)，OpenWith 独立规则归 [OpenWith](openwith.md)。

当前 `schemaVersion=3`，含 hostIdentity、states、openWith；仍读 schema 2 和 legacy raw dictionary，未来 schema 明确拒绝，不当损坏清空。新增集合可缺省为空但必须保留已发布 reviews/rules，不凭迁移生成保护授权。枚举按数值、字段使用 Web JSON camelCase；演进不能重排持久枚举。

catalog 的可重入持久 gate 串行**整段** Load→Merge→Save，涵盖快照、WPS、审核、删除恢复、确认和 reconciliation。store gate 另保护文件与 section 合并：普通 Save 重读保留最新 OpenWith，OpenWith callback 重读合并常规 states。单次 Load/Save 有锁不等于整个业务事务安全，多个进程各自原子替换也不能防丢更新。宿主须共享一套 store/catalog，writer 排除见[生命周期](runtime-lifecycle.md)。

删除备份、ShellVerb/PinToStart provenance、SubCommands 恢复顺序、Windows11BlockBackups 和图标修复记录是恢复证据，不参与 Added/Modified 身份。不能用“有任意记录”推断 baseline 已建立。

## 原子保存与损坏恢复

同目录唯一 `.tmp-<guid>` → write-through、flush/close → 生产 parser 验证 → File.Replace current，保留有效旧 current 为 `.bak`；无 current 才安装新文件。临时文件不属权威 generation，旧于 24 小时的遗留项 best-effort 清理。

只有 JSON/结构损坏触发恢复：原件移入 `Quarantine/corrupt-state-*`，验证 `.bak` 后恢复；无有效备份则空状态待完整用户快照建立基准。ACL/I/O 失败和未来 schema 不重置。恢复不写注册表，旧备份也不保证找回最近意图；通知只能说明恢复/重建。

Portable 在使用旧数据前核对 host identity 并隔离 foreign-host；算法、scoped backups 和目录迁移由[运行时数据](runtime-data-and-logging.md#身份与备份归属)维护。**当前限制：** SaveCoreAsync 遇不可信 Portable identity 记录 `ContextMenuStateStoreSaveSkipped`、置 IsCurrentHostIdentityVerified=false 后直接返回，不抛异常；调用方不能把 await 无异常当已落盘。OpenWith 显式查该标志，InProcess 启动也要求可信身份，但不能据此泛化所有旧宿主/调用方的提交保证。

## 显式 baseline

常规（含 Win11）和 WPS 分别使用 `internal:baseline:regular:v1`、`internal:baseline:wps-office:v1`。即使零项也写对应 marker；WPS 兼容已有 WPS state，不由无关普通记录推断。首次基准须有完整交互用户上下文及对应发现覆盖，不能从局部 mutation 或服务早期机器侧扫描建立。

缺失/reset 状态首次采纳当前实际开关，DesiredEnabled=ObservedEnabled=actual、无 pending/Added/Modified/普通 mismatch 警告。原本关闭项也保留明确 false 意图。没有开关差异时完整快照吸收最新名称、command、CLSID、图标等内容；这些元数据不是 Modified 判据，代际指纹仍用于 mutation/recovery 安全。

## 常规外部变化

“运行时”指 Service monitor 已有稳定内存基准，与前端是否显示无关。Portable 没有持续轮询/自动隔离，按需刷新仍保留共享状态/恢复语义。自动写入只适用于已有安全自动禁用能力的项，不扩大只读或共享控制域权限。

| 观察 | 行为 |
| --- | --- |
| 稳定运行时出现未知项 | 成功禁用并保存后才 Added+Pending；隔离失败保留未知，后续轮询重试 |
| 运行时已知开→关 | 保留物理关闭与旧 desired，Modified，不自动开启 |
| 相邻稳定运行快照中已知关→开且 DesiredEnabled=false | 静默关回去；成功无 pending/Modified/generic consistency |
| 已有 baseline 启动/离线未知项 | Added，不隔离、不 pending |
| 已有 baseline 启动/离线任一开关方向改变 | Modified，保持物理状态，不自动 reconcile |
| 连续两次完整交互用户持久快照确认缺失 | 从活动 baseline 移除，与 desired 无关，不显示 Removed |

Modified 只比较实际开关与明确 DesiredEnabled；desired=null 不从 observed 猜意图。启动已经开启的旧 disabled 项持续开启时，不允许延迟到下一轮再静默关闭；必须观察到新的稳定关→开才满足纠偏。普通 switch 差异不是 generic consistency。

用户 Delete 的恢复记录不属活动身份；原 key 真正重现时旧恢复记录/备份清理，作为未知 Added，不产生新的 Reappeared 状态机；已发布旧 Reappeared 数据仍可读。FileTypes 物理批量删除用独立路径 Id，旧备份与外部重建冲突不覆盖，不把“state deleted、物理又出现”核对为成功。

## Installer 拦截设置

Installer 设置页提供 `InterceptionSettings.NewMenuItems`、`OpenWith`、`WpsOpenWith` 三个独立开关，默认均为 true；旧 `backend-protection-settings.json` 缺字段时保持原有启用行为。偏好是 Service 全局设置，通过认证 Pipe 的 `GetInterceptionSettings` / `SetInterceptionSetting` 查询或逐项修改，不从前端本地镜像推断。TrayHost 菜单使用相同命令；成功提交后服务广播 `InterceptionSettingsChanged` 仅作失效通知，不广播旧值快照，设置页据此 fresh query。托盘交互和超时处理见[生命周期](runtime-lifecycle.md#trayhost-与通知)。与 ACL `LockNewContextMenuItems` 共用文件和转换 gate，写后重新加载核实，防止并发设置互相覆盖；普通状态 reset 不重置偏好，软件设置 reset 将三项恢复默认。

`NewMenuItems=false` 只停止新运行时菜单项的自动隔离/送审，继续更新内存观察基准；关闭期间已观察项不会在重新开启时补隔离。已有审核、禁用状态及已知关→开的纠偏保留。隔离执行前再次检查偏好，关闭后放弃尚未开始的隔离，不发送虚假拦截通知。已经开始的 mutation 可完成，不以开关提交代表在途 mutation 已取消。OpenWith 与 WPS 的不同边界分别见 [OpenWith](openwith.md#service-监控与审核)和 [SpecialMenu](special-menus.md#wps-与-microsoft-office)。这些开关不操作物理 ACL，也不替代 Registry Write Protection；Portable 不显示且本地 transport 不开放命令。

## Service 调度与审核

[ContextMenuRegistryMonitor](../ContextMenuMgr.Backend/Services/ContextMenuRegistryMonitor.cs) 默认每轮结束后等五秒。启动先读原始快照建立 knownItems，不先 reconcile；消费 SuppressNextDetection。登录/解锁/连接或 SID 改变重建内存基准，可见数明显不足时延后，避免 hive 未就绪制造新增洪泛。无用户时保留原基准，不清理/纠偏。

每轮先合入同 SID 的应用已提交开关，再比较相邻快照；需要纠偏时写入并最多重扫一次，以 post-reconciliation 更新 knownItems。纠偏失败保留 preceding disabled 观察和 desired=false，重试同一运行时转变；不能伪造 observed。未知项须在隔离提交后才进入稳定已知集。

`BackendRuntime.HandleNewItemDetectedAsync` 使用同次扫描上下文隔离，失败不采纳。ApplyDecision 在持久 gate 内取一次完整快照复用：Allow 启用并清 pending，Deny 维持禁用并清 pending，Remove 走删除；Win11 不伪装删除 package。AcknowledgeItemState 定向核实原来源后采纳 actual 为 desired/observed，保存成功返回条目，普通 classic 不扫 Win11；来源不可验证不换 hive。

应用写入必须以同次写后结果更新内存基准和返回 DTO，清本次 DetectedChangeKind，不能把自己的变更标外部修改。handler 双容器归一化见[注册表](registry-model.md#shellextension-与级联菜单)，归一后差异仍按上表分类。

OpenWith monitor 是独立 Applications 轮询与 per-SID baseline/review，不套用本表；与常规任务共用停止令牌。前端 WorkspaceNotificationState 仅作通知去重，不反向建立持久 baseline。WPS/OpenWith 队列刷新按[前端](frontend-wpf-ui.md)契约执行。

## 恢复记录与 reset

文档图标修复记录为 `internal:document-icon-repair|<SID>`，不参与普通基准/缺失清理。字段保存归属、Enabled 选择和精确原值；历史缺 Enabled 按 true 保留恢复语义。具体物理修复、偏好/Applied/CanRestore 区别及中断恢复统一见 [SpecialMenu](special-menus.md#wps-与-microsoft-office)。

任一用户仍有图标撤销备份或完整性不能确认时 ResetStateDatabase 拒绝，错误 `DOCUMENT_ICON_REPAIR_MUST_RESTORE`；只有无备份偏好可重置。旧服务不理解新增恢复字段，降级前先撤销图标修复，不能让旧 reader 丢原值。

显式 reset 在 catalog/store gates 下删除 current、backup、临时 generations 及当前 host 删除备份，同时撤销 OpenWith rules/reviews/baseline；下一完整快照静默采纳当前物理状态，不自动启用禁用项。Registry Write Protection ACL/提交文件独立，状态 reset 不解锁；完整软件设置 reset 另先验证解锁及全局 classic 恢复，失败不继续。

## 验证

ContextMenuStateStoreTests、ExternalChangeStateMachineTests、ContextMenuMonitoringRulesTests、InternalToggleBaselineTests、MutationOutcomeTests 保护格式/并发/分类。重点验首次零项、离线双向变化、运行时隔离失败/纠偏、两次缺失、并发 section 保存、current/bak 损坏、未来 schema、替换拒绝与重启。LocalSystem、跨 SID/profile unload 和 Explorer 效果需[真实环境](maintainer-workflow.md)，不能用历史测试数量证明。
