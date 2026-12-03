# 注册表模型、写保护与恢复

## 范围与物理身份

[ContextMenuRegistryCatalog](../ContextMenuMgr.Core/Services/ContextMenuRegistryCatalog.cs) 拥有 classic 发现、单项修改、恢复及状态协调；[ContextMenuEntry](../ContextMenuMgr.Contracts/ContextMenuEntry.cs) 是传输模型。`MonitoredRoots` 是常规扫描/写保护范围的唯一代码定义，覆盖文件、AllFilesystemObjects、Folder、Directory/Background、DesktopBackground、Drive、Library、Computer、RecycleBin 的 shell/shellex。按需 FileTypes/Scene 扫描不扩展启动 baseline。ShellNew/OpenWith 等归 [SpecialMenu](special-menus.md)，Packaged COM 归 [Win11](windows11-context-menu.md)。

HKCR 是 merged view，不是单一物理写入目标。条目保留展示 RegistryPath、实际 BackendRegistryPath、SourceRootPath 和稳定 Id；不能用标题、图标或可执行文件名代替身份。用户源使用认证用户 HKU Classes，view 沿原来源重开；宿主身份和元数据 merged root 见[进程契约](process-and-privilege-flows.md)。

快照把物理项与 desired/observed、pending、deleted、backup 合并，覆盖率随结果传递。菜单显示元数据只作 best-effort，不加载扩展 DLL。`PropertySheetHandlers` 为只读，`CanToggle=false`，不能因被发现就获得自动隔离能力。状态分类和首次基准只在[状态与监控](state-and-monitoring.md)定义。

## ShellVerb 可见性事务

普通开关管理 Explorer 右键可见性，不管理默认应用或任意 ShellExecute 调用。当前只引入 `ProgrammaticAccessOnly`；存在该值时显式 verb 仍可能调用。`LegacyDisable`、特定 `HideBasedOnVelocityId` 参与只读判断；`CommandFlags` 是 EXPCMDFLAGS，普通开关不写它。Extended/NoWorkingDirectory/NeverDefault 是独立属性。

[ShellVerbVisibilityTransaction](../ContextMenuMgr.Core/Services/ShellVerbVisibility.cs) 按物理路径捕获要改的值、原存在性、类型、精确数据及排除可见性值的注册代际指纹。写后关闭句柄，重开同 key 做 physical read-back 和 logical reconciliation，最后保存状态。首次禁用的原值写入 `ShellVerbVisibilityProvenance`，重复禁用不覆盖；启用仅恢复本程序拥有的同代际数据。无 provenance 不删除第三方 marker，代际改变不把旧原值还给新注册。

失败（写、核对、保存或取消）只在当前值仍等于本次写入时回滚，并重开验证；外部变值保留，返回 `REGISTRY_MUTATION_ROLLBACK_CONFLICT`，安全补偿返回 `REGISTRY_MUTATION_ROLLED_BACK`。这是乐观条件操作，不是与安装器共享的原子 CAS，也不是硬崩溃恢复保证。

**兼容契约：** v1.7.5 没有 provenance，曾写 DWORD `HideBasedOnVelocityId=0x639bc8`、空 REG_SZ ProgrammaticAccessOnly，普通 verb 另写空 LegacyDisable；opennewwindow 不写 LegacyDisable，有 ShowAsDisabledIfHidden 时只用 velocity marker。只有操作前持久状态已明确记录同一项禁用意图、物理路径完全一致且真实值/类型严格命中对应签名，Enable/Allow 才执行一次性恢复。签名不完整/归属未知返回 `SHELL_VERB_VISIBILITY_PROVENANCE_MISSING`。不伪造未知原值，不自动认领新注册。维护决定是保留到明确停止支持仍带该签名且缺 provenance 的升级数据；不因新记录已采用当前格式就移除。

同逻辑 ShellVerb 的 HKLM/HKU 副本只修改卡片对应 BackendRegistryPath；遮蔽副本不要求同步。常规 projection 不扫 Win11；Scene/ProgID 不在 MonitoredRoots 时仍返回已验证物理候选，不能把常规 snapshot miss 当目标缺失。

文件类型 `open` 若被父 shell 默认值或当前用户有效关联用作激活 verb，禁用、通用命令/属性编辑写前返回 `FILE_TYPE_ACTIVATION_VERB_PROTECTED`。不改 UserChoice/Hash，不一概禁用 print/printto。普通 `SetCommandText` 原样写 command 默认 REG_SZ，不解析重写引号；级联父项、DelegateExecute、DropTarget、ExplorerCommandHandler、ShellExtension、Win11 不支持此编辑。

## 受保护机器 ShellVerb

[ProtectedRegistryMutation](../ContextMenuMgr.Core/Services/ProtectedRegistryMutation.cs) 仅在普通写因 ACL 拒绝且目标为真实 `HKLM\SOFTWARE\Classes\...\shell\<verb>` 时提供窄 fallback。Registry Write Protection preflight 仍优先拒绝；不适用于 HKCR、HKU、ShellNew、CommandStore 或普通读取。

捕获 Owner/Group/DACL，在 [ScopedRegistryPrivileges](../ContextMenuMgr.Core/Services/ScopedRegistryPrivileges.cs) 的私有可丢弃 token 副本上启用 SeTakeOwnershipPrivilege/SeRestorePrivilege，临时授 LocalSystem SetValue，写/验后精确恢复原 descriptor 并逐字节核对（含继承/ACE 顺序）。不改共享进程 token，不永久接管，不授广泛 FullControl，不写未捕获 SACL。

第一次 owner update 即使抛错也启动清理；外部 ACL 变化保留并返回 `REGISTRY_SECURITY_RESTORE_FAILED`，值回滚不能掩盖安全描述符恢复失败。该 fallback 显式要求 identity.IsSystem，否则以 Phase=ServiceIdentity 拒绝；Portable 的提升管理员不能使用它，受保护机器项普通写失败时可能仍不可修改。

## ShellExtension 与级联菜单

handler 启用位置为 `ContextMenuHandlers/<name>`，禁用 mirror 为 `-ContextMenuHandlers/<name>`，共用稳定 Id。操作按认证物理来源重开并确认 CLSID；同稳定 Id 有多个 HKLM/HKU 副本时普通开关全部移动/验证。普通 handler 开关不写全局 Blocked，该控制域归 GuidBlock。

active/mirror 同时存在时读取 last-write time，保留较新侧并自动删旧侧；时间相同或不可完整读取时按 DesiredEnabled，其次 active。删除失败记录 `ClassicShellExtensionDuplicateAutoRepairFailed` 并后续重试，实际状态仍取选定侧，不生成泛化一致性警告。多步 move/保存失败逆序条件恢复，不能覆盖外部重建。

顶层只标记 `CanManageSubMenuItems`，按需读取 SubCommands、ExtendedSubCommandsKey 或父 shell。SubCommands 开关只移除该父级的引用并保存恢复顺序，不全局禁用共享 CommandStore；直接物理子项复用 ShellVerb 可见性。动态 COM 子菜单不能从探测结果直接变成可写注册。

## FileTypes、Scene 与批量范围

[FileTypeSceneMenuService](../ContextMenuMgr.Core/Services/FileTypeSceneMenuService.cs) 创建唯一普通 shell verb，不覆盖现有 key；前端生成带引号及 %1/%V 的命令，后端 preflight、读回、保存并抑制自己的下一次新增检测。不会创建 handler 或复制共享子菜单。

Custom Extension 通过认证用户的扩展名默认 ProgID、OpenWithProgids、FileExts/UserChoice（只读）、直接扩展名及 SystemFileAssociations 找实际带 shell/shellex 的 roots；写回真实 ProgID，不能改到显示用的 `.ext\shell`。

`FindRelatedFileTypeMenuItems` 按需返回物理来源，HKLM/HKU 同逻辑项各有完整路径派生的批量 Id，仅精确路径去重。服务重新读取来源/命令，不能信任 DTO 的应用归属：

- ExactAction：相同原始 verb 键名及可信命令目标；目标不明时相同原始 command+键名可证明。
- SameModule：相同绝对模块但 verb 不同，分为独立动作。cmd/powershell/pwsh/rundll32/explorer 等通用启动器本身不证明应用身份。
- RegistrationFamilyCandidate：数字序号/动作后缀系列仅作候选，初始不选；标题、图标、目录或文件名不授权自动纳入。ShellExtension 按 CLSID 匹配。

原键名前导空格保留，不以 LocalSystem 环境展开建立用户命令身份。每次 `DeleteFileTypeBatchItem` 只处理一个明确物理项，在持久 gate 内核对 SID、command/CLSID、扫描整树指纹，导出前后再核对，复用删除事务。字面 open/edit 核心 verb 禁批量删除。旧恢复记录与新注册冲突时拒绝覆盖备份；取消只停止后续项，已发请求必须核对终态。

## 删除、恢复与永久清理

[RegistryBackupService](../ContextMenuMgr.Core/Services/RegistryBackupService.cs) 用 reg.exe export 保存真实目标 `.reg`；Portable host-scoped 路径及跨主机拒绝见[运行时数据](runtime-data-and-logging.md#身份与备份归属)。先 preflight，再备份/物理删除/新句柄确认缺失，最后保存恢复记录；仅响应或导出成功不能称已删除。Undo 需匹配备份/原来源和当前用户重读；`.reg` 不含 ACL，不保证恢复安全描述符。

共享整树删除先以 ReadKey|Delete 检查全树，再逐叶 DeleteSubKey 并逐键回读；不请求 SetValue、不清空值、不接管所有权。不能换为 `DeleteSubKeyTree(..., false)`：内部请求 value-write 可能把拒绝打开误当缺失。外部并发仍可能造成部分执行失败，必须保留备份和回滚证据。

`PurgeDeletedItems` 只清状态恢复记录/备份，不操作注册表。确认时固定分类、Id、DeletedAtUtc，最多 4096 且无重复；认证来源、loaded hive、backup 目录及删除代次须匹配。桌面分类保留 DirectoryBackground 投影；不扩大到 FileTypes 物理批量 Id、Win11/SpecialMenu 或确认后新增记录。一次持久保存成功才逐个删备份；备份清理失败单独返回，不撤销已提交记录。迟到通知也按删除时间和缓存代次处理。

## Registry Write Protection

所有者为 catalog、[RegistryProtectionAcl](../ContextMenuMgr.Core/Services/RegistryProtectionAcl.cs)、[RegistryProtectionTransition](../ContextMenuMgr.Core/Services/RegistryProtectionTransition.cs)。Installer 与 Portable 共用转换实现；`backend-protection-settings.json` 是各自数据根最后成功转换的提交值，不是 ACL 事实，两者不互读设置。

目标从 MonitoredRoots distinct StableRelativePath 派生为 HKLM Classes 和**已认证交互用户** HKU Classes，accessor 使用 RegistryView.Default。观察/转换前须有可信 SID 和 loaded hive，缺失即 Unknown/失败，不先修改机器侧。该范围不能被描述成所有注册表或全部 ShellNew/OpenWith 保护。

`GetRegistryProtectionSetting` 只读观察每个现存 target 的 DACL：

| 状态 | 物理含义 |
| --- | --- |
| Enabled | 所有现存 target 的目标 DENY 语义完整 |
| Disabled | 所有现存 target 无目标保护 rights，或无现存 target |
| Partial | roots 混合或某 target 的目标规则不完整 |
| Unknown | 身份/hive 无效，任一 target ACL 不可读/无法确认 |

缺失 key 不等于访问失败；查询不修 ACL，提交值不可读也不覆盖物理观察。规则针对 Builtin Users/Authenticated Users 的显式 Deny `CreateSubKey|SetValue`，含直接与 ContainerInherit、PropagationFlags.None。Windows 可合并等价 ACE，验证按 SID/rights/继承传播语义，不按数量。移除仅剥离上述 rights，保留同 ACE 额外 rights、无关 ACE 与 inherited ACE。格式签名不证明每条匹配 ACE 最初由本程序建立；不能声称具备任意第三方规则的独立归属日志。

显式 Set 在独立 transition gate 下从当前 ACL 收敛，因此可恢复 Partial；启用前必须完整读取原保护语义。逐目标修改、新句柄回读，全部适用目标收敛后保存提交记录，再整体观察。无适用目标可成功提交启用意图，但物理查询仍 Disabled；不要伪造受保护键。

- 启用部分失败或设置保存失败：恢复本次前已观察的保护语义，不移除原有保护；回滚失败明确记录。
- 禁用部分失败：成功解锁的 roots 不重锁，持久值保持原值，重试继续收敛。禁用后保存失败同样不重新加锁；持久 true 不能覆盖已解锁物理事实。
- ACL 开始修改后不让客户端取消中断保存/补偿。transition 与 catalog 状态 gate 独立，不能推导跨进程全局互斥。

普通菜单写入 preflight 也看相关物理 ACL，Enabled/Partial/Unknown 均拒绝受影响写入；不依赖某分发目录的旧布尔值。停止 Service、关闭 Portable、删 JSON 或 reset 状态库都不解除 ACL；完整软件设置 reset 须先显式禁用并验证，失败即停止。Portable 不持续重应用规则；主机共存见[生命周期](runtime-lifecycle.md)。

## 合成项与字典

回收站 pintohome 通过 Folder shell 的 AppliesTo 仅增删 RecycleBin 排除子句，保留其它条件。Pin to Start 是另一个 `special:recyclebin:pintostart`：认证用户 Folder handler 的无默认值 shadow 加 Directory handler 的机器 CLSID，保持普通目录能力。两键同一逻辑事务、per-SID provenance，拒绝认领现有用户覆盖；条件回滚保留外部数据。硬崩溃留下无最终归属的 shadow 时不自动认领，须查两物理键和状态人工恢复；reset 不授予归属。

[EnhanceMenusDic.xml](../ContextMenuMgr.Frontend/Resources/EnhanceMenusDic.xml) 是增强菜单唯一源；前端传定义 XML，Core 的 EnhanceMenuDictionary 编译命令，catalog 写注册/状态。单项开关后仅枚举对应 shell 或 ContextMenuHandlers（含禁用 mirror）范围的机器与认证用户物理来源来同步状态，不触发常规/Windows 11 全量发现或 baseline 初始化。启用后只依赖系统工具及 Programs 中持久脚本，不调用本产品、Pipe 或服务；不能将 Programs 当缓存清除。脚本变量保留到 Explorer 用户运行时展开，bat/cmd 用系统编码，其它生成文件用 Unicode。

简单 ShellExecute 直接编译命令；runas 使用独立 PowerShell Start-Process -Verb RunAs，复杂 PowerShellScript 默认提升，需留在 Explorer 用户上下文的动作显式 Elevate=false。已知系统工具使用 Windows 目录派生的绝对路径，不改进程名匹配参数。功能性 PowerShell 使用 -NoProfile；带运行时路径的脚本通过 Programs 中持久 ps1 的 -File 参数绑定，提升时路径参数按 Unicode Base64 传递。非交互 CMD 使用 /d，RunasCmd 的 /k 保留 AutoRun 初始化。增强菜单页面加载时经认证请求仅迁移原用户 HKU Classes 中 GetHash、RestartExplorer 的精确旧 REG_SZ 命令；不创建缺失项，不改可见性值、机器项或自定义命令。此兼容识别保留到明确停止支持该旧签名的维护决定；并发外部写仍不具备跨进程原子 CAS 保证。可见标签去助记符但保留字面 && 和间接资源。DetailedEditDic 仅声明已知厂商配置，其授权限制见[进程文档](process-and-privilege-flows.md#详细编辑授权边界)。

## 验证

重点检查原物理来源/raw values、状态 provenance、fresh read-back、保存失败后的条件回滚、ACL 无关 ACE、Partial/Unknown 和跨账户目标。永久入口包括 ShellVerbMutationTransactionIntegrationTests、ClassicShellExtensionRegistryMoveTests、RegistryProtectionTransitionTests/RegistryProtectionAclTests、RecycleBinPinToStartTests。实际 LocalSystem/管理员差异、第三方安装器并发和 Explorer 效果按[维护流程](maintainer-workflow.md)验收；保护归因用[排错证据](troubleshooting.md)。
