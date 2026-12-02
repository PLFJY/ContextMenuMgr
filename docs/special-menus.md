# SpecialMenu 与 WPS/Office

## 所有权与定位

[SpecialMenuService](../ContextMenuMgr.Core/Services/SpecialMenuService.cs) / [SpecialMenuContracts](../ContextMenuMgr.Contracts/SpecialMenuContracts.cs) 管理不适合 classic shell/shellex 模型的入口。UI 为 [SpecialMenuPageViewModel](../ContextMenuMgr.Frontend/ViewModels/SpecialMenuPageViewModel.cs)，两宿主通过客户端/共享 Dispatcher 调用；不得直接套 classic 删除恢复。

ShellNew 发现/排序/ACL 由 [ShellNew](shellnew.md) 独占，Applications 注册/授权由 [OpenWith](openwith.md) 独占，Registry Write Protection 见[注册表](registry-model.md#registry-write-protection)。

| kind | 物理责任与边界 |
| --- | --- |
| SendTo | 用户 RoamingAppData/Microsoft/Windows/SendTo，文件和快捷方式 |
| WinX | 用户 LocalAppData/Microsoft/Windows/WinX，group/lnk/hash |
| DragDrop | Classes 拖放 handler/DefaultDropEffect；Portable 明确 HKLM 物理写入，元数据取原用户 Classes；Service 仍有 HKCR helper |
| CommandStore | Explorer CommandStore；与父 SubCommands 引用开关、Win11 系统白名单分开 |
| GuidBlock | 独立机器 GUID Block，非 classic per-registration 或 Win11 用户 block |
| InternetExplorer | MenuExt/-MenuExt；Portable 绑定原 SID，Service 仍用进程 HKCU，不能承诺交互用户覆盖 |

缓存仅加速呈现。`GetSpecialMenuItemState` 操作前核原来源，SendTo/WinX 先验证用户根可访问，再区分缺失，不能用 File.Exists 吞访问失败。列表与通知合并见[前端](frontend-wpf-ui.md)，用户身份见[进程契约](process-and-privilege-flows.md)。

Portable 的全部 SpecialMenu 请求由共享 Dispatcher 传入已验证的原交互用户上下文，覆盖列表、定点回读、mutation 及操作前来源核验。DragDrop、CommandStore、GuidBlock 的机器物理目标不变，元数据使用原用户 merged Classes；IE 的 HKCU 绑定原 SID。所需上下文或 Classes 视图不可用时，相关读取/核验拒绝，不回退提升账户 HKCU/HKCR。Service 仍仅为 ShellNew、SendTo、WinX、OpenWith 解析上下文。

## SendTo

目录由 BackendUserContext.GetSendToPath() 定位，不能从 Service 环境变量猜 profile。枚举真实文件/lnk；开关以 hidden 属性表达，删除恢复用 `.deleted`；编辑更新 shortcut target/arguments/working directory/icon，沿用 ShortcutFile 路径。

Explorer 动态可移动盘由 DriveInfo 中 Removable+IsReady 投影为 `sendto:drive:X`，没有 SendTo 文件，不可开关/编辑/删除/恢复。它们的出现不授权创建目录文件。隐藏/软删除的实际 Explorer 展示需用户会话验证。

## WinX

WinX 使用 group 目录、文件名前缀顺序和 desktop.ini 本地化名称。移动仅移动/重命名 lnk 和对应名称，不重写 hash。创建、恢复默认 group、改 target/arguments 后必须 WinXHasher.HashLnk；改显示名/图标/RunAs/排序不重新 hash。空 target 不得 hash，记录 property-store/fallback/final target 与参数。

[WinXShortcutFile](../ContextMenuMgr.Core/Services/WinXShortcutFile.cs) 在短生命周期 STA 显式 COM 初始化，用原生 IShellLinkW/IPersistFile，不调用 Resolve、不用 WScript.Shell。系统快捷方式 COM 不等同第三方扩展探测。

删除直接移除用户 WinX lnk/group，没有持久 manifest undo，Undo/Purge 禁用。只允许恢复单 group，不恢复整个根；现 group 先移 `.backup`，复制失败回滚，`.deleted`/`.backup` 不当普通 group。日志 WinXCreateStart、ShortcutWrite、DesktopIniWrite、Hash、CreateEnd 区分阶段，失败保留 HRESULT；hash API 成功不证明新 Windows 接受显示。

## GUID 与其它规则

[GuidBlockMenuService](../ContextMenuMgr.Core/Services/GuidBlockMenuService.cs) 管机器 Shell Extensions/Blocked GUID 创建/开关/删除，使用进程默认 view；不要推断与 Win11 显式 native view 完全等效。CLSID 可共享影响，不能用系统 handler GUID 绕开 Windows 保护命令 ACL。CommandStore 任意命令也不因可枚举就安全可写。

IE MenuExt 是旧浏览器机制，不是现代扩展管理。Service HKCU、DragDrop/HKCR 元数据边界仍是当前限制；Portable 的原用户适配不能倒推 Service 已修改。

## WPS 与 Microsoft Office

[OfficeSuiteCoexistenceDetector](../ContextMenuMgr.Core/Services/OfficeSuiteCoexistenceDetector.cs) 与 catalog 专用路径在两套件共存时读取当前用户 Classes/Explorer ShellNew order，检测 WPS 文档关联/图标覆盖与 `.pdfwpsshellnew`、`.pptxwpsaicreateshellnew` 等注入，返回 `special:wps-*` 合成项。普通 ShellNew/OpenWith 不额外展示默认关联 owner 或提供默认应用切换。

Installer 的 WPS 审核与 regular baseline 独立，首次/reset 采纳当前项（含零项）后再识别新项；语义见[状态](state-and-monitoring.md)。不自动删除 WPS key，不用 ShellNew order lock 修复关联。Portable 不提供审批，但普通文档图标修复可用。

Installer 设置页的“WPS 打开方式篡改拦截”对应 `InterceptionSettings.WpsOpenWith`，控制现有 WPS/Office 合成项检测与审核提示，范围含关联、图标和 ShellNew 异常，**不是默认关联的自动修复或物理阻写**。关闭时不运行检测、返回空 WPS 队列，持久审核/基准和图标恢复记录保留；重新开启继续原有基准比较。普通图标修复不受此开关控制。偏好保存见[状态与监控](state-and-monitoring.md#installer-拦截设置)。

### 文档图标修复

ShellNew 页 `SetDocumentIconRepair` 显式一次性修复，由 [DocumentIconRepairMutation](../ContextMenuMgr.Core/Services/DocumentIconRepairMutation.cs) 执行：只对认证用户 Office ProgID DefaultIcon 白名单，确认机器有有效 Office 图标来源，先持久保存用户 WPS 覆盖的精确默认值/类型，再删除该用户覆盖，使 merged Classes 继承机器 Office 图标。已有正常/其它自定义图标不改，无覆盖可保存空清单。

不复制 WPS 图标到 Office，不固定机器路径到用户层，不改 WPS 自身 ProgID、扩展名默认关联、UserChoice/Hash、机器注册或其它 SID。Excel 模板使用实际 Excel.Template/Excel.TemplateMacroEnabled，孤立 `.12` key 不自动纳入。

关闭预检全部目标：当前默认值须仍缺失或已等于备份原值，Office 来源/SID/目标仍可核实，才精确恢复；其它新值保留并拒绝覆盖，恢复记录不清。写/回读/最终保存失败逆序条件回滚，外部改动保留；不删除 DefaultIcon 中其它值，可能重建已消失空键，不保证撤销键本身。

持久 `internal:document-icon-repair|<SID>` 记录含 Enabled 选择和原值。尚无显式选择时物理已正常可显示开启；有选择后按 Enabled 保留意图，Applied 独立核物理事实，CanRestoreDocumentIcons 独立说明精确撤销依据。无备份关闭只保存 false，不造旧 WPS 覆盖；再次开启重捕当前原值。历史缺 Enabled 按 true，缺新记录不伪造历史原值。

记录先于物理写入，硬中断可能部分修复；查询只读，不自动重放。关闭允许目标已是原值，可恢复部分中断；其它新值仍冲突。成功仅确认本次图标合成项，不清关联/ShellNew 审核。恢复/最终保存失败保留证据与未知结果；任一 SID 有待撤销备份或完整性未知时禁止 reset 丢恢复依据，见[状态](state-and-monitoring.md#恢复记录与-reset)。

旧 `SetDocumentIconProvider` enum/字段保留解析兼容，但明确拒绝旧切换并要求更新前端；新前端遇旧服务缺新状态/撤销字段禁用，不发旧命令。错误按 `DOCUMENT_ICON_REPAIR_*`（SOURCE_UNAVAILABLE/CONFLICT/RECOVERY_INVALID/UNAVAILABLE/ACCESS_DENIED/FAILED）本地化，英文 Message 仅诊断。

Office 来源不可用时 UI “修复”打开原用户 Session 的 ms-settings:defaultapps，由用户在系统界面确认，返回激活仅重读、不重发 mutation。设置进程启动或窗口激活不证明默认应用改变；来源仍缺须查 Office 安装。Shell 通知/清图标缓存入口也不证明 Explorer 已刷新。

## 验证

DocumentIconRepairMutationTests、OfficeSuiteCoexistenceApprovalTests 覆盖原值/类型、SID/套件范围、部分中断、条件回滚与禁止丢失恢复依据。Windows 手验 SendTo hidden/backup/dynamic targets；WinX group 创建/移动/hash/restore 与实际 Win+X；WPS/Office 共存和单装下首次/reset/后续注入、开启关闭与重启偏好、跨 SID 及 Explorer 图标。测试或 lnk 生成不能替代可见性验证。
