# Windows 11 菜单与控制域

## 来源与发现

入口：[Windows11ContextMenuCatalog](../ContextMenuMgr.Core/Services/Windows11ContextMenuCatalog.cs)、[Windows11BlocksService](../ContextMenuMgr.Core/Services/Windows11BlocksService.cs)、[PackagedContextMenuDiscovery](../ContextMenuMgr.Core/Services/PackagedContextMenuDiscovery.cs)。前端所有者为 [Windows11ContextMenuService](../ContextMenuMgr.Frontend/Services/Windows11ContextMenuService.cs)。支持门槛为 Windows >=10.0.22000，不以 HKCR/PackagedCom 是否存在判系统版本。

| 来源 | 身份与控制域 |
| --- | --- |
| PackagedCom | 认证用户 AppX/MSIX manifest 声明；用户/机器 Blocked 值按 CLSID 控制 |
| SystemCommandStore | HKLM Explorer CommandStore 白名单 Windows.SendToMyPhone、Windows.Share；独立 ShellVerbVisibility |
| 全局经典菜单设置 | 当前用户双 CLSID InprocServer32 覆盖；与上述两者独立 |

PackagedCom 严格取[认证交互 SID](process-and-privilege-flows.md#身份解析与-hive)、loaded hive 和 native view，无另一登录用户 fallback；Blocked mutation 不要求 SessionId。SystemCommandStore 机器来源不依赖用户上下文。Installer/Portable 共用业务，但包枚举权限仍由实际 token 决定。

PackageManager.FindPackagesForUser(SID) 按 full name 去重，读 AppxManifest（缺失时 bundle manifest fallback），按 namespace family、Extension Category/LocalName 关联 windows.fileExplorerContextMenus、windows.comServer、SurrogateServer/ExeServer CLSID 与 verb。缺 manifest/XML/CLSID/关联的局部失败记录覆盖率，不能宣称完整；没有 server path 时 FilePath 为空，不拿安装目录伪造。

Packaged Id 为 `win11|{clsid}|{category}|{packageFamily}`；不同 family 同 CLSID 不覆盖，同 family 多 full names 保留引用。RegistryPath 是逻辑声明，BackendRegistryPath 是共享 Blocked key，不能按单菜单 key 删除；普通 Delete/审核 Remove 拒绝，卸载归 Windows。System Id 为 `win11-system|{commandKey}`，必须有命令元数据，不将任意 Windows.* 加入白名单。

## 缓存与影响

[PackagedContextMenuScanCache](../ContextMenuMgr.Core/Services/PackagedContextMenuScanCache.cs) 按 SID 缓存发现 30 秒并复用在途扫描；单个调用取消不取消共享任务，覆盖率随缓存保存。Blocked 每次新句柄读取，不缓存。mutation 可复用短期同 SID 声明，不能保证刚安装/卸载立即可见。已有 regular baseline 时只建 Win11 projection；首次仍完整采纳，不建立局部基准。

[Windows11ClsidImpactCache](../ContextMenuMgr.Core/Services/Windows11ClsidImpactCache.cs) 按 SID 缓存 [Windows11ClsidImpactIndex](../ContextMenuMgr.Core/Services/Windows11ClsidImpactIndex.cs) 30 秒并复用在途扫描；声明按内容比较，发现刷新给出相同声明时不重建。Package 引用在构造索引时立即可用，registry 扫描在后台进行，快照不等待该扫描；已完成的旧索引在后台刷新期间继续服务，扫描结束后以替换索引为准。未完成时 `IsComplete=false`，前端仍可看到 Package 引用，但自动隔离保持暂停；刷新失败或预算截断时替换索引保持不完整，不会用陈旧证据继续自动隔离。监控器在证据未完成时不把新菜单项纳入 knownItems，也不推进外部重新启用的对账，下一次轮询在扫描完成后重新判定。索引不加载 COM，索引 package、Verb/context/server 及 HKLM/当前 HKU Classes/CommandStore 引用；物理 Classes 的独立键并行读取（最多 8 路），深度/子键预算限制发现。预算按注册表探测次数计数，不会因键不存在而归还，因此不会出现预算暂时耗尽后仍被视为完整的扫描；预算截断或任一读取失败使 `IsComplete=false`，自动隔离保持暂停。共享 CLSID 表示同一 Blocked 控制域，不等于证明某次 Explorer 故障原因；classic 及 PackagedCom 不按厂商名联动。

前端按 package family 聚合应用行，保留声明成员；混合状态提供全部开启/关闭。`SetWin11ApplicationEnabled` 用已存在声明定位 family，后端重新核实并按 CLSID 去重，一请求在 catalog gate 内完成所有目标。单 CLSID 命令仍服务审核/监控。共享影响其它具名应用/传统菜单时确认实际影响，不能把诊断风险索引一概变不可操作。

旧服务不支持应用命令时整体拒绝，不回退逐项旧写。v1.7.10 及以前的 missing-required-data 仅对该新命令映射更新/修复服务提示；保留到明确不再支持旧服务。

## Packaged COM Blocked 事务

native registry 路径分别为 `HKU/<SID>/Software/Microsoft/Windows/CurrentVersion/Shell Extensions/Blocked` 与 `HKLM/SOFTWARE/Microsoft/Windows/CurrentVersion/Shell Extensions/Blocked`。

禁用仅写用户归属字符串 `ContextMenuMgrPlus.Win11Blocked.v1|<SID>|<CLSID>`。已有第三方禁用值满足关闭目标，保留不认领；只规范化本程序重复别名。显式开启允许清理选定 CLSID 的旧友好名、无花括号/重复 GUID 别名及不同类型值，必须先保存原值；这与 OpenWith Unknown NoOpenWith 不允许普通启用不同。

1. 为全部 CLSID 用户/可选机器值捕获原名称、类型、数据、路径和身份。
2. **先**保存 `Windows11BlockBackups`；保存失败无 registry mutation。该增量字段兼容 schema 3，普通保存保留，原数据相同不重复，显式 reset 会清除，不参与 Added/Modified。
3. RegistryValueMutationTransaction 条件写入，native 新句柄读回全部值及关联声明，一次提交 desired/observed，再通知 monitor。
4. 可捕获的写/核对/最终保存失败逆序条件回滚，外部改值保留。恢复记录不保证进程在任意阶段崩溃后自动 replay。

普通关闭不写 HKLM，`BlockMachine=true` 拒绝。开启机器 block 需明确所有用户影响并确认 `UnblockMachine=true`；只清选定 CLSID，不清整键/无关 policy。成功 Items 为全部已回读且已保存结果，前端直接合并；缺失/不完整/超时后核对全部目标，不重发 mutation。

自动隔离仍受发现覆盖和共享影响约束，不能因手动开启可清旧值就给后台任意清理权限。注册表成功也不证明 Explorer 接受。

## SystemCommandStore

系统命令使用 ShellVerbVisibility，不进入 Packaged Blocked 多目标事务。Windows 保护路径不可写时返回 structured protected failure 并限制切换，不接管所有权、改 ACL 或用 TrustedInstaller；classic HKLM Classes fallback 不适用该路径。

OtherRules GUID Block 是机器 CLSID 全局规则，不能把 Windows.Share/SendToMyPhone 的 ExplorerCommandHandler GUID 加入其中来绕开系统保护；共享 handler 可能影响整体现代菜单，需具体 Windows/Explorer 证据。

## 全局经典菜单

[Win11ClassicContextMenuService](../ContextMenuMgr.Core/Services/Win11ClassicContextMenuService.cs) 在认证用户 native `Software/Classes/CLSID` 管理 `{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}` 与 `{51668040-5e31-4023-bbe3-149163bd80f1}` 的 InprocServer32 默认值。所有支持的 Windows 11 都使用双目标，不由营销版本/build 阈值猜功能推送，也不保证每个 Explorer build 接受。

| Status | 物理含义 |
| --- | --- |
| Complete | 两目标均存在空默认 REG_SZ；唯一映射 disabled=true 的状态 |
| Absent | 两个 InprocServer32 均不存在 |
| Incomplete | 缺默认值、旧单目标或混合配置 |
| Conflict | 非空或非 REG_SZ 默认值，不能接管其 COM server |

[Win11ClassicContextMenuMutation](../ContextMenuMgr.Core/Services/Win11ClassicContextMenuMutation.cs) 预读两目标原值/类型/存在性及键存在性，预检权限。读不自动修旧单目标；用户再次开启补齐。Conflict 在首次写前拒绝开启和恢复。恢复只删空默认值，仅清仍为空的 InprocServer32/CLSID，保留命名值/其它子键，不用 DeleteSubKeyTree。

查询与写共用 gate，避免读本服务中间态。写前核原值，写后新句柄和重新打开的认证 hive 读全目标。失败逆序条件回滚，本次创建的空键可清，外部内容保留；修改开始后取消/断连不打断验证补偿。Windows 10 读取 false、开启失败、恢复关闭成功。

响应须有目标布尔值及 `Win11ClassicContextMenuChanged`；旧服务缺 Changed 则提示更新并定向查询，不猜重启需求。前端加载/保存/reset 串行，失败只核对一次，仍未知禁用至权威刷新；完整软件设置 reset 必须先成功恢复。仅验证成功且 Changed 时提示用户重启 Explorer，不自动执行。

Win11 **应用开关**不标记 Explorer restart，用户重新打开菜单观察；这不保证系统没有缓存。UI 缓存/图标与搜索规则归[前端](frontend-wpf-ui.md)。

## 验证

Windows11BlockedMutationTests、Win11ClassicContextMenuTests 覆盖原值、多目标补偿、外部冲突及旧单键。真实环境需同 OS build/文件/目录/背景做单 CLSID A/B，再做应用操作；区分 HKU/HKLM block、重复别名、多用户和 native view。全局设置须“开启→用户重启 Explorer→经典菜单→关闭→重启→现代菜单”验证。包发现不完整、共享索引或 registry read-back 都不证明某次故障根因；跨账户、Entra/RDP/profile unload、Pipe 丢响应与实际菜单效果单独验收。
