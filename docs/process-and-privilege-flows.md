# 进程、身份、权限与 IPC

## 执行链路

| 路线 | 用途 | 身份来源 |
| --- | --- | --- |
| Frontend → Backend Pipe → Service/Core | Installer 普通管理、审核、运行时策略、Explorer 请求 | Pipe token；Session 另查客户端 PID |
| Frontend → UAC → Backend bootstrap | 安装/修复/移除、启动模式；窄数据 ACL fallback | 显式 `--user-sid`，不是提升账户 HKCU |
| Service → WTS token → CreateProcessAsUser | TrayHost/Frontend 桌面启动 | 目标 Session token 的 SID 与用户 policy |
| Portable Frontend → InProcess transport/Core | 本地普通管理 | 启动时保留的原交互用户 token |
| Frontend → native ProbeHost | Deep Analysis | 按操作获取并验证降权 token（两种宿主共享） |

SCM/WTS/关闭策略归[生命周期](runtime-lifecycle.md)，分析协议归[ProbeHost](deep-analysis-probehost.md)。LocalSystem 与提升管理员具有不同权限集合；管理员组成员资格不证明某 privilege 存在或启用。

## 身份解析与 hive

[BackendUserContextResolver](../ContextMenuMgr.Backend/Services/BackendUserContextResolver.cs) 在 `RunAsClient` 同步 callback 中只取得 token `SecurityIdentifier` 和已启用的 `INTERACTIVE`。不得在此读取 `WindowsIdentity.Name`、引入 managed impersonation helper 或异步工作：Name 内部的模拟可能把 token 经 AsyncLocal 带入后续 await，原生 RevertToSelf 无法清除此缓存。显示名在 callback 外 Translate；SessionId 从实际 Pipe PID 取得，profile 从 ProfileList 解析。上下文构建失败直接返回 null，不选另一登录用户。

Pipe 与 WTS resolver 都核验 `INTERACTIVE`（S-1-5-4），不按 `IsAccountSid()` 或 SID 前缀排除域/Entra 登录。锁屏、RDP、断开的交互 token 不因会话状态被当作非交互；loaded hive 是下游独立要求。服务、网络、批处理 token 无严格用户上下文，即使 SID 相同。

用户操作定位 `HKEY_USERS/<认证 SID>`，验证 hive 已加载；不创建替代 SID 根、不挂载离线 hive、不使用 Service HKCU。SessionId 只定位桌面。OpenWith 和 Win11 Blocked 的 native-view 用户操作不要求 SessionId；ShellNew merged Classes 另需匹配 Session/token/profile。

Service 的 [FrontendUserClassesRoot](../ContextMenuMgr.Backend/Services/FrontendUserClassesRoot.cs) 在同步恢复身份的 scope 中取 WTS token，核对 SID/TokenSessionId、profile，再调用 `RegOpenUserClassesRoot`，持有 token/root 至发现结束；64 位系统使用 native 64 位 Classes。WTSQueryUserToken 的 LocalSystem/SeTcb 要求不能套到提升管理员。失败区分 SessionValidation、WTSQueryUserToken、TokenValidation、ProfileAvailability、RegOpenUserClassesRoot，不回 Service HKCR。

后台 regular monitor 可选当前交互 fallback；无上下文保留基准，不隔离、纠偏或清理。OpenWith 自有多 SID 发现。仅 RestartExplorer 在认证 Pipe 用户成立但 SessionId 缺失时允许**同 SID** fallback，仍只结束该 Session 的 Explorer。

## Portable 原交互用户

[DesktopUserIdentity](../ContextMenuMgr.Frontend/Services/DesktopUserIdentity.cs) 要求当前进程已提升且在用户 Session，以 Shell window 找 Explorer，核对实际 Windows explorer.exe 映像，并以同 Session WTS 登录账户 SID 独立绑定 token。保留身份 token 前检查 INTERACTIVE、TokenSessionId、加载 hive/profile，并再次核对 Shell window/PID。身份验证接受合法 High/完整管理员桌面；启动不要求 Medium、非提升或 linked token。

known folders、环境展开、用户 hive、merged Classes 与缓存文件访问使用该身份；机器写入使用提升进程的实际权限。跨账户 UAC 不把输入凭据的管理员变成目标用户。无法确认就阻止启动，不从活动控制台或 DTO 猜 SID。真实 HKCR precedence、RDP/切换、profile unload 与缺 privilege 仍须 Windows 集成验证。

[ExecutionToken](../ContextMenuMgr.Frontend/Services/ExecutionToken.cs) 仅在执行边界获取独立副本：依次检查桌面 token、独立绑定 SID/Session 的 linked token、人工 restricted token。ProbeHost 要求 Medium、无 UIAccess、无有效 Administrators/未知启用组和超出允许集合的 privilege；限制路径禁用非允许组、删除除 SeChangeNotifyPrivilege 外的 privilege，设置 Medium、原用户 owner、Users primary group 和用户/SYSTEM/Administrators default DACL（允许提升父进程监督，子 token 的管理员组仍不可用于 allow ACE）。启动时挂起子进程，检查实际 token 后才恢复；失败终止且无管理员 fallback。降权失败只影响分析，不影响普通管理，不轮询。

人工 restricted token 不等同原生 UAC filtered token，也不是安全沙箱；原用户 SID 对其所有对象的访问、COM 在 UAC/AAM 不同配置下的行为仍受 Windows 语义约束。`RegOpenUserClassesRoot` 保留真实系统合并，不模拟 HKCR；High/UAC 关闭时的用户覆盖与 COM 激活需要真实环境验收。

Explorer 文件/目录/URL/Settings 入口使用原身份的显式 Windows explorer.exe 子进程，避免前端 ShellExecute 激活第三方 handler；High Explorer 环境遵循桌面原有权限。Registry Editor/export 仅允许固定 Windows regedit.exe/reg.exe 和结构化参数，使用原身份；不提供任意提升命令入口。文件属性在提升前端保持不可用。图标缓存改用原用户身份的固定 System32/ie4uinit.exe -show 和既有定向 Explorer 重启请求，不执行 cmd 脚本或全局 taskkill。

### Regedit 提升

两种宿主先以写入 LastKey 的桌面身份启动 Regedit。仅创建进程返回 Win32 740 时允许固定的 regedit.exe 无参数或带 -m 提升。已提升的前端必须与桌面 SID、Session 和交互登录身份匹配。未提升的 Installer 前端通过 runas 启动自身的 --launch-registry-editor 入口，只传预期 SID、Session 和新实例标志。该入口独立解析桌面，核对预期身份，并在恢复 Regedit 前验证提升令牌及实际子进程身份。取消、跨账户或验证失败即停止，不以其他账户打开，不重写 LastKey。reg.exe 导出和 ProbeHost 不走此路径。

[能力路由](../ContextMenuMgr.Frontend/Services/InProcessBackendCapabilities.cs)显式区分 Host、Shared 与 Unavailable；未知命令返回 `BACKEND_CAPABILITY_UNAVAILABLE`。普通管理及写保护走共享 Dispatcher；持续监控、审核、TrayHost、自启动和 Service 生命周期不开放，不回退 Pipe。SCM 共存检查见[生命周期](runtime-lifecycle.md#portable-与-service-共存)。

## 详细编辑授权边界

当前 [Dispatcher](../ContextMenuMgr.Core/Execution/BackendRequestDispatcher.cs) 已把认证上下文传给 `SetDetailedEditRuleValueAsync`。共享 catalog 拒绝不匹配的 RuleUserSid；HKCU 绑定认证 SID，HKU 根必须为同 SID。

Portable 还经 [DetailedEditRegistryTarget](../ContextMenuMgr.Frontend/Services/DetailedEditRegistryTarget.cs) 解析物理目标：HKLM 不接受 SID；HKCR 只支持 Notepad++ CLSID Settings 的 Title/ShowIcon。比较原用户 merged/物理用户/机器来源，沿用可见 Settings；无 Settings 时仅允许唯一可识别的 CLSID 归属。矛盾或未列规则拒绝，共享写入接收解析后的 HKU/HKLM。

**当前授权缺口：** Service 路线仍接受请求中的 HKLM/HKCR path/key/type，由 `CreateSubKey` 写入，没有按内置 DetailedEditDic 建服务端白名单；HKCR 仍是服务合并视图。Pipe 允许 Authenticated Users，前端字典检查不能约束其它调用者。用户 SID 绑定不等于限制机器写范围。该路线也没有普通 ShellVerb 同等的 provenance/read-back/rollback 事务，不能从“共用 Dispatcher”推断保证相同。入口为 [catalog](../ContextMenuMgr.Core/Services/ContextMenuRegistryCatalog.cs) 的 `SetDetailedEditRuleValueAsync` / `WriteDetailedEditRegistryValue`。

## Pipe 格式与演进

[PipeConstants](../ContextMenuMgr.Contracts/PipeConstants.cs) 定义 backend、frontend/TrayHost control 名称。[NamedPipeBackendServer](../ContextMenuMgr.Backend/Services/NamedPipeBackendServer.cs) 使用 async byte-mode Pipe、UTF-8 单行 JSON [PipeEnvelope](../ContextMenuMgr.Contracts/PipeEnvelope.cs)：MessageType、CorrelationId 和 Request/Response/Notification。普通请求各开连接，订阅保持连接；不同连接可并行，没有全局 FIFO。

backend ACL 给 LocalSystem/Administrators FullControl，Authenticated Users ReadWrite/CreateNewInstance。连接认证不能代替 handler 的路径/操作授权。OpenWith 与 DeletedItemsPurged 广播按认证 SID 过滤；缺 SID 的 OpenWith 广播拒绝。通知计数和代表 DTO 不是完整审核队列，消费者须 fresh query。

[PipeCommand](../ContextMenuMgr.Contracts/PipeCommand.cs) 数值序列化，没有通用版本协商。新值只追加，不能插入/重排；新字段考虑缺失/null/旧客户端。旧服务不支持原子批量命令时整体拒绝，不能降级多次旧命令。特定协议桥接由机制所有者维护。

`SnapshotIsComplete` / `ClassicSnapshotIsComplete` 可空，旧服务缺字段表示未知。`MenuDiscoveryCoverage` 区分物理经典与包发现，缓存须保留结论；不完整扫描缺 Id 不授权删除 UI/清 baseline。

`MENU_ITEM_REMOVED` 配合明确 `RemovedItemIds` 表示认证原来源确认缺失；访问拒绝、身份失败、发现不完整和已有软删除恢复记录不能伪装成缺失。classic 定点查询保留原 HKLM/HKU/handler 身份，不换 hive。SpecialMenu 定点查询保留各 kind 的范围；SendTo/WinX 先核实用户根可访问，再区分单项缺失，不能以吞异常的 File.Exists 证明删除。

## 请求、通知与不确定结果

[BackendClient](../ContextMenuMgr.Frontend/Services/BackendClient.cs) 在 transport 前登记 ClientOperationId，CorrelationId 关联帧；Dispatcher 保留 handler ID，否则继承请求。成功 mutation 通知先于直响应发布，因此 `DirectResponseWriteFailed` 不证明未提交。普通定点 read-back 不广播；`GetFileTypeBatchItemState` 保留既有广播例外。

`RecentClientOperationCache` 在途项不过期，成功后短暂抑制本实例重复；失败/超时释放抑制，迟到成功仍能应用。InProcess transport 复制可变 DTO 集合、隔离订阅者异常，已接纳工作独立完成；调用方取消只结束等待。若提交在取消清理前到达，客户端暂存通知，在缓存事务清理后重放，正常响应已应用则丢弃副本。

| 客户端等待 | 预算与后续核对 |
| --- | --- |
| classic mutation | 20 秒；独立 10 秒查询原物理来源 |
| Win11 application mutation / snapshot | 45 / 20 秒；核对应用全部目标 |
| 普通 approval | 45 秒；失败后只读快照核对 |

定义见 [BackendRequestBudgets](../ContextMenuMgr.Frontend/Services/BackendRequestBudgets.cs)。ShellNew/OpenWith 有专用门和预算，见各主文档。超时/断连/取消不证明后端回滚：确认目标状态才成功，确认旧状态才回退，无法确认显示 Uncertain 并阻止再写，后续 fresh update 解除。UI 版本必须阻止旧失败覆盖新权威结果。

File Types 批量删除每请求仅一个物理 Id/完整路径/扫描指纹，独立操作 ID，批次 ID 只关联日志；物理缺失但无恢复记录是不确定。`PurgeDeletedItems` 固定分类与 Id/DeletedAtUtc（最多 4096、拒绝重复），一次提交后清备份，返回 Purged/Skipped/BackupCleanupFailed。通知核对 SID、删除时间和缓存代次；超时刷新不能从记录缺失推断备份清理成功。物理事务归[注册表模型](registry-model.md)，缓存合并归[前端](frontend-wpf-ui.md)。

## 核验入口

改认证、DTO 或投递顺序时同时查 server、resolver、客户端、[Pipe transport](../ContextMenuMgr.Frontend/Services/NamedPipeBackendTransport.cs)与 [InProcess transport](../ContextMenuMgr.Frontend/Services/InProcessBackendTransport.cs)。`MutationOutcomeTests`、`FrontendControlClientTests`、`InProcessBackendTransportTests` 保护迟到/丢失响应和并发；真实跨账户 Pipe、loaded hive、SCM 与桌面激活按[维护流程](maintainer-workflow.md)验收。
