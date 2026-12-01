# ShellNew 发现、排序与 ACL 锁

## 所有者与来源

入口为 [SpecialMenuService](../ContextMenuMgr.Core/Services/SpecialMenuService.cs)、[FrontendUserClassesRoot](../ContextMenuMgr.Backend/Services/FrontendUserClassesRoot.cs)、[ShellNewOrderTransaction](../ContextMenuMgr.Core/Services/ShellNewOrderTransaction.cs)、[PackagedShellNewDiscovery](../ContextMenuMgr.Core/Services/PackagedShellNewDiscovery.cs)，协议见 [SpecialMenuContracts](../ContextMenuMgr.Contracts/SpecialMenuContracts.cs)。WPS 图标/注入归 [SpecialMenu](special-menus.md#wps-与-microsoft-office)。

发现使用**原交互用户** `RegOpenUserClassesRoot` 合并 Classes，非 Service/elevated account HKCR，也不是手工叠加两树。Service 通过匹配 SID/Session 的 WTS token，Portable 通过保留的原用户 token 打开；身份获取失败即失败，详见[进程契约](process-and-privilege-flows.md)。64 位系统读 native Classes。

合并视图用于枚举扩展名、ProgID、ShellNew/-ShellNew 与显示元数据；可变来源另解析为用户 HKU Classes 优先、否则机器 HKLM Classes，写入/删除/恢复/导出始终使用该物理路径。显示名/ProgID 来源可以与实际 ShellNew 来源不同，不能因读取而移动机器注册到用户层。

经典项在缓存/排序前按大小写不敏感物理路径去重；Id 必须匹配 RegistryPath。同物理身份的启用、ProgID、创建类型、command 或 sibling provenance 冲突使整次扫描失败，不静默丢项。共享 key 保存排序后的 AssociatedExtensions，KeyName/显示取确定性首项；不同 hive/SID 或 ShellNew/-ShellNew 不是同物理项。

AppX/MSIX 的 `uap4:ShellNewFileName` FileType 声明作为 PackagedShellNew 同列显示，含 package/application/association 元数据，始终只读；不排序、不锁、不伪造注册表开关，不改 manifest、安装目录、ProgID 或 UserChoice。经典扫描先完成，包失败保留原只读声明，不能用 packaged-only 结果掩盖经典发现失败。

## 注册与开关

NullFile/Data/FileName/Directory/Command 均为有效创建方式。新建明确写用户 `Software/Classes/.ext/ShellNew`：command 优先，再 DataText→binary Data，否则 NullFile，应用图标与 BeforeSeparator。ProgID 从用户/机器扩展名默认值、只读 FileExts UserChoice、OpenWithProgids 中解析，须在对应 Classes 存在；没有 ProgID 仍可建扩展名 ShellNew，不造 fake ProgID、不改 Hash。

显示名优先可解析的间接资源 ShellNew MenuText，再 ProgID FriendlyTypeName/default，最后扩展名。普通显示名写用户 ProgID FriendlyTypeName，不写纯文本 MenuText；编辑移除可写用户 ShellNew 上旧 MenuText。无有效 ProgID 时普通名称可能刷新回退扩展名。

ShellNew-local 编辑用发现到的原物理 ShellNew/-ShellNew。开关重读 sibling 事实，在同 hive 移动，验证源缺失/目标存在再返回新 Id/path/state；双 sibling 并存或都缺失明确失败，不只翻 DTO。缓存与 alternate metadata 不能授权重建目标。

## 独立锁查询与发现完整性

`GetShellNewOrderLock` 独立读用户 Explorer order key ACL，不做项目/包枚举。UI 保持 Unknown/Locked/Unlocked；缓存 OrderLocked 不是当前真值。写中禁重复切换/移动，失败或超时另请求核实，仍未知保持 Unknown；状态版本防旧查询覆盖新结果。

order key 为 `Software/Microsoft/Windows/CurrentVersion/Explorer/Discardable/PostSetup/ShellNew`，`Classes` 控制顺序。经典发现必须完整：WTS/merged root、逐扩展名读取、来源解析、候选集合变化或取消失败均不返回部分成功。成功零项不同于失败，但不能用零项执行锁定/排序。

发现 single-flight：已有扫描未结束时拒绝新扫描，不排队堆积；每轮 8 秒协作预算。同步 Windows registry/resource/PackageManager API 不可被 token 抢占，不能把预算当硬超时。锁查询只在独立预算内等 mutation，不等包扫描；并发写直接拒绝。

## 排序与 ACL 条件事务

锁定、解锁和移动共用 ShellNewOrderTransaction/gate，不拆成无条件 unlock→覆写→relock。

1. 发现前捕获原物理用户 key：Classes 存在性、原始类型/字节，Owner/Group/DACL。锁定/移动要求完整非空经典发现，解锁不依赖发现、不创建/清空 Classes。
2. proposed 必须是权威条目完整排列。已有 Classes 须为规范 MULTI_SZ，异型/歧义空条目拒绝；未知项原文/相对槽位保留，已知项在其槽位重排，新发现追加，不写空列表、不凭候选减少删未知项。
3. 先验证 ACL 可读可改，最后取消检查后同步完成提交或补偿。服务正常停止等待已开始的 ShellNew mutation，拒新 mutation。
4. 每次值/DACL 修改前比捕获状态，写后新句柄核实，最后验值和锁。DACL 仅操作精确 WorldSid Deny `SetValue|CreateSubKey|Delete` 及兼容的精确 WriteKey（无继承/传播），用原生 RegGetKeySecurity/RegSetKeySecurity 仅读 Owner/Group/DACL、仅写 DACL，保留其它 ACE、Owner/Group、保护/继承位。不启 privilege、不接管、不重置 ACL、不请求 SACL。
5. 可捕获失败仅在实际值/ACL 同时匹配本次已知中间态时恢复原始值（含不存在）及 DACL，新句柄验证。外部冲突/读回失败保留并返回 `ShellNewOrderRollbackUncertain`。Windows 自动重算的 SE_DACL_AUTO_INHERITED 不作冲突，其它安全结构仍比较。

共享注册按 AssociatedExtensions 展开排序目标、精确去重，展示采用最早 order index。同一行多个扩展名或不同物理行争用扩展名时禁 Move，避免单行顺序不能表达实际目标。

这是条件事务，没有持久崩溃回放，比较/写 API 之间仍有外部竞态。原无 order key 的失败可还原 Classes 不存在，但保留新空键防删并发内容。硬杀/断电后须查物理中间态，不能宣称 catchable rollback 覆盖。

**兼容决定（#141）：** 保留历史精确 WorldSid Deny WriteKey、无继承/传播格式的安全解锁；最早版本未核实，不捏造下限。额外未知 rights 的 broad deny 不属于可删签名。仅在明确停止支持该格式、核实受支持安装已外部修复后退休。权限不足以安全修改时明确失败，使用经核实的外部工具处理，不自动 replacement DACL/take ownership。

## 恢复

先停止重复写，确认受影响 SID，保存该 order key 原始 Classes 类型/数据/存在性和单独 Owner/Group/DACL（`.reg` 不含 ACL），收集分阶段失败日志。停止/卸载服务不会还原既有 ACL/顺序。

独立查询确认 Locked 时，即使列表失败也可请求单独解锁；Unknown/未知 ACL 先保存证据再外部修复。只有同 Windows 安装、同 SID 的可信故障前备份可用于恢复 Classes，恢复后新句柄核值/ACL并在该用户 Explorer 检查。没有原始备份无法从部分扫描、已安装软件或包声明可靠重建旧 Classes；不猜排序、不写空/删除值强制重建、不改文件关联。

前端自动刷新在上轮结束后等 30 秒，普通其它 SpecialMenu 通常 5 秒。UI 缓存/动画与不确定结果归[前端](frontend-wpf-ui.md)，Registry Write Protection 是[另一机制](registry-model.md#registry-write-protection)。

## 验证

ShellNewDiscovery/PhysicalSourceResolver/PhysicalDeduplication/OrderTransaction/LockConsistency 测试保护完整性、原值/类型、精确 ACL、冲突/回滚与取消。真实 Windows 须测用户关联跨 hive、两 SID/Session/RDP、未加载 profile、包与经典共存、锁定/解锁/移动后的实际 New 菜单，以及 Pipe 断开/正常停服与硬中断。1314 必须定位失败 API，不能由 LocalSystem 或某条修复推断全部机器原因；排错路由见[排错](troubleshooting.md)。
