# 排错与证据路由

## 最小证据

记录实际 EXE/Service 版本与路径、Installer/Portable、SC/FD、Windows build/架构、SID/Session、操作 Id/BackendRegistryPath/view、时间与复现步骤。收整个 Logs 活动和归档及相关进程 TEMP fallback，成功查询时间线可 Information 复现；路径和预算见[运行时数据](runtime-data-and-logging.md)。敏感 SID/path 脱敏后保持关联一致。

按 CorrelationId/ClientOperationId 分清请求接受、物理修改、fresh read、持久提交和 UI/Explorer。日志成功、无异常、进程创建、UI 翻转不替代后几层；未知写先查询、不盲重试。证据不足写 **Current evidence is insufficient to determine the root cause.** 并列缺日志/路径/对照，验证方法见[维护流程](maintainer-workflow.md)。

## 连接、启动与数据

| 症状 | 先检查 | 主文档 |
| --- | --- | --- |
| Installer 连不上 | SCM ImagePath/account/status、startup/bootstrap、Pipe ACL/Ping；Running 不是 ready | [生命周期](runtime-lifecycle.md)、[IPC](process-and-privilege-flows.md) |
| Portable 启动阻止/运行中拒请求 | 原 Session Explorer/token/hive、SCM stopped/absent、Data link/旧 writer/startup marker；不安装服务 | [共存](runtime-lifecycle.md#portable-与-service-共存)、[数据](runtime-data-and-logging.md) |
| Ping 成功快照失败 | 同请求耗时、包覆盖、catalog gate、state load/ACL；不直接重装 | [状态](state-and-monitoring.md)、[Win11](windows11-context-menu.md) |
| JSON 损坏/重建 | current/bak/Quarantine、恢复事件；I/O/未来 schema 不该清空 | [状态恢复](state-and-monitoring.md#原子保存与损坏恢复) |
| 首次/reset 全 pending/Modified | 完整用户发现、regular/WPS markers、保存/并发；不手改 desired | [状态](state-and-monitoring.md) |
| Portable 搬迁后备份不可用 | 完整 fingerprint/scoped backups、绝对引用、首个可信身份；不手改指纹认领 | [数据归属](runtime-data-and-logging.md#身份与备份归属) |
| 设置保存/日志失败 | 根/Logs/Locks ACL、只读/冲突/reparse、repair/fallback；无日志不是无失败 | [数据](runtime-data-and-logging.md) |

服务维护核 result-file/BootstrapResult、退出码、UAC、--user-sid、SCM PendingDelete；关 Services MMC/任务管理器服务页等句柄后再查。DeleteService 仅标删除，非 absent；force-remove 不删用户菜单/状态。旧 Service Portable cleanup/marker 只用于历史包，当前单文件退出后 SCM 注册保留是设计行为。

启动性能按 bootstrap→ScmOperation→Running→Ping→快照分段，不能以某次只读 SCM 查询代完整安装。旧日志出现 RunSc 先核实际版本/路径，当前实现直接 SCM。旧 Portable MOTW 自修复须用户确认且只限当前 runtime，不能把所有 UAC 失败归因 MOTW。

## 注册表与写保护

| 症状 | 证据 |
| --- | --- |
| 保护开关/提交值不符 | RegistryProtectionStateObserved/TransitionCompleted、每 target DACL、SID/hive/view；物理 Enabled/Disabled/Partial/Unknown 为准，删 JSON 不解锁 |
| 启用/禁用失败 | 原 key、visibility provenance/代际、回读/状态提交；PROVENANCE_MISSING 与 ACTIVATION_VERB_PROTECTED 不是权限不足 |
| 删除后项仍在 | ClassicDeleteStarted path/backup、逐层 DELETE 权限、原物理路径新句柄；`.reg` 不含 ACL，导出不等于已删 |
| 超时/响应丢失 | request/notification ID、DirectResponseWriteFailed、定点结果查询；物理及恢复记录同时核对 |

事务归[注册表模型](registry-model.md)。Protected HKLM Classes ShellVerb 仅普通写拒绝后走私有 token fallback，不扩 HKU/ShellNew/普通读。区分 OpenProcessToken(Query/Duplicate)、Duplicate/Attach、EnablePrivilege、TakeOwnership/GrantValueAccess、write、descriptor restore；error 5 不等于 privilege 缺失，1300 指 privilege 不在 token。REGISTRY_SECURITY_RESTORE_FAILED 即使值回滚成功仍失败。

必要时只读 sc.exe qc/qprivs/qsidtype 固定服务，核实际 account/path/PID，不改权限猜修复。记录 API/native error/HRESULT、incoming/process identity、privilege present/enabled 与恢复，不输出 raw token/凭据。历史线程问题已修不证明每台 error 5/1314 根因。

## 菜单与 Explorer

| 症状 | 检查与路由 |
| --- | --- |
| ShellNew 1314/超时 | MergedClassesOpenFailed.Stage 区分 WTS/Token/Profile/RegOpen；8 秒协作预算不抢占同步 API。独立锁 Unknown 不当 unlocked，失败发现不排序，见 [ShellNew](shellnew.md) |
| ShellNew 旧 Classes 丢失 | 仅同机同 SID 故障前可信原值/ACL 可恢复；不从部分列表/包声明猜重建，见[恢复](shellnew.md#恢复) |
| OpenWith 禁后仍显示 | Applications NoOpenWith/marker 与其它 ProgID/FileExts/Capabilities/AppX 来源；不删 UserChoice/Hash，Unknown/Changed 不认领，见 [OpenWith](openwith.md) |
| Win11 开关/影响别项 | 认证 native HKU/HKLM Blocked、GUID aliases、family 全目标/恢复记录；同 build/上下文单 CLSID A/B，共享索引不证明原因，见 [Win11](windows11-context-menu.md) |
| 全局 classic 无效果 | 双 CLSID Status/Changed、用户重启 Explorer 与实际菜单；注册成功不保证 Windows 接受 |
| WPS 图标关闭仍正常/不可撤销 | Enabled 意图、Applied 物理、CanRestore 原值分开；无备份关闭不造旧覆盖，见 [SpecialMenu](special-menus.md#wps-与-microsoft-office) |
| SendTo/WinX 无效 | 原用户 AppData、文件/hidden/lnk target/arguments/hash；WinX 删除无 Undo，hash 成功不证显示 |

Explorer restart 核前端 Session、KilledCount/系统自动恢复，不全局 kill。TrayHost 分隐藏图标、进程缺失、policy、WTS、投递失败；NIM_MODIFY=true 不证显示，TaskbarCreated 不重放已提交气泡，通知点击/普通激活分别验。

## UI、分析与发布

UI binding/theme/navigation/search 从[前端](frontend-wpf-ui.md)查模板视觉树、Loaded/Dispose、readiness、缓存代次/scope，不因缓存按钮禁用改 backend 权限。深入分析先区分 ExecutionTokenUnavailable（降权能力）、helper PE/选型、ProbeHostStartFailed（启动 API）、handler 激活/接口、exit/result；身份确认不要求非提升 Explorer，不能将“启用 UAC”当作普通 Portable 管理的通用前提。ProbeHostStartFailed 表未执行，WholeContextMenu 不替 SpecificHandler，见 [ProbeHost](deep-analysis-probehost.md)。

发布检查实际 tag/source_sha、十二资产、SC/FD/架构、远端部分成功；[构建](build-and-release.md)和[安装器](installer-deployment.md)负责产物/部署。包生成成功但安装/索引不可用按[包管理器](package-managers.md)查 bucket commit/fork/PR/checks/review/CLA/merge，不重复 push 猜状态。

## 第三方安装器归因

先核当时保护开关及**物理 ACL**、timestamp 日志、Access Denied/等价错误、目标在保护范围、关闭保护后的 A/B，并收第三方安装日志。仅停服务不撤 ACL；没有这些证据不能把 NVIDIA/Intel 或其它驱动失败归因菜单拦截，也不扩大 patch 猜原因。
