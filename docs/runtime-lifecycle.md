# 宿主生命周期、SCM 与桌面激活

## 两种宿主

[BackendWindowsService](../ContextMenuMgr.Backend/Hosting/BackendWindowsService.cs) 管 Service 回调；[BackendRuntime](../ContextMenuMgr.Backend/Hosting/BackendRuntime.cs) 组装一套 Core/store/catalog/monitor/Pipe 与用户进程 launcher，先启动 Pipe 再启动持续监控。SCM Running 不等于 runtime/Pipe 可用。Installer 使用此宿主；当前 Portable 使用 InProcess，不创建服务、Pipe server、monitor、WTS launcher 或 TrayHost。

[App](../ContextMenuMgr.Frontend/App.xaml.cs) 先取得单实例所有权。Portable 在 Settings/可写 store/DI 前验证 Data 路径、原交互身份/MachineGuid并完成下节停服与遗留数据检查，然后创建唯一 InProcessBackendRuntime。普通请求和关键持久边界复查 SCM，不 fallback Service。身份契约见[进程](process-and-privilege-flows.md)，数据转换见[运行时数据](runtime-data-and-logging.md#迁移与遗留-portable-data)。

启动阶段使用 `OnExplicitShutdown`，在可写 DI 前以系统语言/主题显示 ownerless WPF-UI 对话框，不构造 MainWindow/Settings 或写入未验证 Data。异步确认关闭等于取消；SCM 在确认后重查，重试仅重试停服。bootstrap SemaphoreSlim 允许等待 UI 而不持 monitor/lifecycle mutex；迁移确认后在独立 worker 内持有 thread-affine lifecycle lease，重新检查 SCM/旧 writer/事务指纹，再执行转换。

启动/Dispatcher 致命错误使用同一 WPF-UI 样式和折叠可复制诊断，关闭后退出。早期诊断只 Trace，验证后才写 crash log；并发/递归呈现受门控。UnobservedTaskException 记录并 SetObserved，不当作整个应用致命错误。CLR 正在终止、dispatcher/resources 已不可用时仅 best-effort 诊断；managed WPF 启动前的 apphost/runtime 系统对话框不在此机制范围。

## Portable 与 Service 共存

[PortableServiceTransition](../ContextMenuMgr.Frontend/Services/PortableServiceTransition.cs) 查询固定 `ContextMenuManagerPlusService`：Absent/Stopped 继续；过渡状态有界等；Running/Paused 先显示用户确认，再发普通 SCM Stop（不停止依赖服务），重新查询确认 stopped/absent 才打开可写 Data。生产等待预算为 20 秒，可重试/取消，不卸载、不重配 ImagePath/startup/account/recovery。Portable 退出不自动重启 Service。

这项暂停不是服务归属移交，也不授权删除任何 SCM 注册。不按服务名推断 Installer/旧 Portable 数据所有权；写入前排除可能共享 Data 的旧 Frontend/TrayHost/Service，路径不可核实视为未知并拒绝。SCM 状态检查不是跨宿主 writer lease，不能阻止外部在检查后启动旧服务；原子写与条件回滚仍必要。

Portable 不后台轮询 Service；请求入口、状态 load（可能升级/恢复/隔离）与 commit、设置 save 再查停止状态，服务重启/状态不可确认则拒绝当前操作。已存在 Registry Write Protection ACL 由两种宿主显式管理，停服/退出不解锁，亦不因 Portable 启动重应用旧提交设置。

新 Service 终止前端/TrayHost 时按预期部署 image path+Session 校验，不碰其它目录同名或不可验证进程。旧已发布 Service 可能只按进程名回收；若它停止时结束改名 Portable，待旧 Service 完全停止后重开。Portable 文件名不是身份/单实例依据，不能要求改名规避或引入自重启。

## 服务安装、修复与启动模式

[BackendServiceManager](../ContextMenuMgr.Frontend/Services/BackendServiceManager.cs) 用 runas 启动同目录 Backend EXE 的 `--service-bootstrap`，等待退出并读/删 `--result-file` JSON `BootstrapResult(Success,Code,Detail)`。它是一次性提升入口，不承担普通菜单操作。

[BackendServiceBootstrapper](../ContextMenuMgr.Backend/Hosting/BackendServiceBootstrapper.cs) / [ServiceScmNative](../ContextMenuMgr.Backend/Hosting/ServiceScmNative.cs) 直接用原生 SCM，不逐项 sc.exe。只管理当前产品服务，显式移除另兼容已知旧名 `ContextMenuManagerService`。创建为独立 LocalSystem 服务；修复保持原账户/依赖/ACL，更新本产品 binary/startup/description/recovery。读回配置相同则跳过重复写，但仍需 Running+真实 Pipe Ping。

| 命令 | 必要行为 |
| --- | --- |
| install-or-repair | 创建/修复、旧名处理、启动模式/recovery 读回、启动和 Ping；传原用户 --user-sid 读用户启动策略 |
| set-startup-mode | 开启复用完整收敛，全部成功才写用户 StartWithWindows=1；关闭验证 demand 后写禁用 policy |
| stop / uninstall / force-remove-service | 停止/删除当前及既有旧名；force 只清 SCM 残留，不删用户菜单或数据 |
| repair-runtime-data-acl | 仅运行时目录 ACL 修复，不安装或修改服务 |

启动模式开启时：EXE 与实际 Windows 目录同卷用 auto，其它卷/UNC 用 delayed-auto，不能硬编码 C:；关闭用 demand。startup type 与 delayed flag 是两个 API，部分失败在同句柄核对本次中间态再条件补偿，不覆盖外部变化。

recovery 精确核 reset=86400、restart/5000、15000、60000 和 non-crash flag。正常 SCM stop、前端请求、卸载、系统 shutdown 零退出；runtime 启动异常/无法解释的 ServiceBase.Run 返回非零，让 recovery 生效。移除前 best-effort 关 failure-actions flag，避免修复争用。ScmOperation 日志保留操作、Updated/Unchanged、Win32Error/耗时，不用非空配置当成功。

每次真实 Ping 的 connect/write/read 共用两秒异步预算，整体观察 Running/Pipe 有界。移除 stop best-effort 后仍请求 DeleteService，需独立观察 SCM absent；`SERVICE_PENDING_DELETE` 只表示标删除，MMC/任务管理器等句柄可延迟，关闭持有者/必要时重启，不盲重写其它副本注册。文件部署升级归[安装器](installer-deployment.md)。

## 用户 Session、启动意图与激活

FrontendAutostartLauncher 优先 active console、再 active/connected Session，经 WTSQueryUserToken/DuplicateTokenEx/CreateEnvironmentBlock/CreateProcessAsUser 在 winsta0/default 启动用户进程。用户 policy 在 `HKU/<SID>/Software/ContextMenuMgr/Frontend`：StartWithWindows、ShowTrayIcon。旧 TrayHost Run 值只读 fallback，写时清理。机器启动模式和用户偏好不是同一事实；提升进程用显式 SID，不用自身 HKCU。

服务启动及登录/解锁/ConsoleConnect/RemoteConnect 触发用户 TrayHost 检查。检查现进程与创建在同锁中，防双启动；按 policy 可传 --hide-tray-icon。显式 EnsureTrayHost 不重置 registry baseline。已有同 Session Frontend 时通过 control Pipe 激活，启动 grace 内重试完整 handshake，耗尽也不另建第二个。Frontend 全局 mutex 次实例有界转发，owner 退出/abandoned 才可接管，不因 Pipe 暂未就绪杀主实例。

全局 mutex 意味着不能由“每用户 TrayHost”推断前端支持多 Session 同时独立窗口。WTS 启动解决桌面位置，不授予用户注册表身份；所有实际用户写入仍走[认证契约](process-and-privilege-flows.md)。

## TrayHost 与通知

[NativeTrayHost](../ContextMenuMgr.TrayHost/NativeTrayHost.cs) 仅 Win32/PInvoke，隐藏窗口线程串行处理 PostMessage、Shell_NotifyIcon 和 TaskbarCreated。隐藏图标不退出进程，仍接收通知/点击激活；不得引入 Windows App SDK、WinUI、AppNotificationManager 或 packaged activation。

托盘菜单按“打开 / 三个拦截开关 / 退出”分组；`TrayMenuItem` 是自绘和原生菜单共用的单次快照，保存命令、译文、Enabled、nullable Checked 和分隔线位置。`TrayMenuLayout` 按真实行数计算勾选槽、行坐标、分隔线与命中区域，动画沿用同一坐标；自绘键盘导航跳过禁用行，原生回退使用 checked/disabled flags，不能只给其中一种菜单接入开关。

打开菜单前通过认证 Pipe 异步查询 `GetInterceptionSettings`，共两秒预算；不阻塞隐藏窗口消息循环，不加轮询。查询失败/旧服务缺 DTO 时三项无可用状态并禁用，打开/退出仍可操作。请求期间取消菜单、切语言、Explorer 重建、关闭或前台窗口改变后，不显示迟到菜单。点击按所见状态提交单项 `SetInterceptionSetting`，十秒预算，提交期间禁止重复修改；响应失败仅重新查询一次，确认目标值则视为已完成，确认旧值或仍未知时用本地化 Win32 MessageBox 提示，详细错误记 TrayHost 日志。重新打开菜单再 fresh query，不盲重试写入；隐藏图标通知链不受影响。

三个开关和设置页共用 Service 全局持久偏好，不读写 TrayHost 自己的设置镜像，不经 UAC、不直接操作注册表、不启动第三方 COM。成功提交后服务广播 `InterceptionSettingsChanged`，前端设置页串行重新查询，托盘关闭已打开菜单并使快照失效，下次打开 fresh query，避免采用迟到通知 payload；开关实际控制范围由[状态与监控](state-and-monitoring.md#installer-拦截设置)维护。托盘的通知激活仍指向审批页，设置失败提示不占用审批气泡上下文。

菜单入口按 `NIM_SETVERSION` 的实际返回分流：成功协商 `NOTIFYICON_VERSION_4` 时使用 `WM_CONTEXTMENU`，不再把同一次手势的 `WM_RBUTTONUP` 当作第二次打开；协商失败才使用旧鼠标抬起路径。Explorer 重建或移除图标清除该协议状态，新注册后重新协商；不依赖延迟防抖，真正的下一次右键仍可立即打开。

[FluentTrayMenu](../ContextMenuMgr.TrayHost/FluentTrayMenu.cs) 仅在打开时创建一个独立 popup HWND、字体、内存 DC 与位图；复用上述阻塞消息循环，不创建线程或轮询；仅入场动画期间使用一个短时 UI 消息 timer，结束、取消或失败即撤销，关闭后不保留。关闭先释放 capture/HWND，恢复 DC 原对象并释放自有 GDI 资源，再 PostMessage 原命令。语言更新、Explorer 重建、失活、主题/显示/DPI 变化及关闭均取消菜单；owner 窗口样式和进程 DPI 默认值保持不变，仅 popup 创建期间临时切换线程 DPI context 并恢复。

打开时读取当前用户主题及 accessibility 状态，按目标显示器 DPI 测量字体/译文，由 [TrayMenuLayout](../ContextMenuMgr.TrayHost/TrayMenuLayout.cs) 布局并限制在该显示器 work area；键盘调用优先取托盘图标 bounds，鼠标取物理光标位置。纯色背景与 GDI 绘制，DWM 圆角/边框/阴影是可选增强。 高对比度、SPI 屏幕阅读器、尺寸不足或初始化/绘制失败使用按需创建且退出即销毁的原生 TrackPopupMenu；custom popup 收到 client/UIA 的 WM_GETOBJECT 也关闭并转原生菜单（Narrator 不保证设置 SPI 标志）。不实现自定义 accessibility provider，真实 Narrator/第三方辅助技术、混合 DPI 与 Windows 10/11 仍须交互验收；进程级 GDI/theme/JIT 缓存不等于菜单拥有资源，应分别测量。

显示前完成首帧离屏绘制；WM_ERASEBKGND、WM_PAINT 与 WM_PRINTCLIENT 共用当前 viewport 缓冲，只有内容/交互或动画几何变化才重画。菜单不使用 `AnimateWindow`。动画参数取自 WinUI [MenuPopupThemeTransition](https://github.com/microsoft/microsoft-ui-xaml/blob/565adfeba6d2b6efba8bd23d9f4a8badb35b3b52/dxaml/xcp/dxaml/lib/LayoutTransition_partial.cpp)：初始高度 50%、250 ms、`cubic-bezier(0,0,0,1)`，内容按半高平移并裁剪，文字不缩放，背景/边框随 viewport 伸展；83 ms 是源码中 overlay/退出的透明度时间，不作为主菜单淡入。几何与命中统一由 [TrayMenuMotion](../ContextMenuMgr.TrayHost/TrayMenuMotion.cs) 计算；MIT notice 位于 TrayHost 的 Notices 并嵌入程序集。

设计约束：系统允许 client/menu animation 时，popup 自己的 `WM_TIMER` 按单调时钟推进，UI 忙时直接采用当前时间进度，不累计帧延长动画；不建立第二消息循环，不改全局 timer resolution。用户已允许仅入场期间的短时 timer；完成、取消、销毁和绘制失败均先 `KillTimer`，申请失败则立即显示完整菜单。向上展开固定下沿，向下展开固定上沿，单个 HWND 的实际矩形与 GDI 边框同步变化，DWM 装饰跟随该矩形且关闭隐式系统过渡；不使用独立 `CS_DROPSHADOW`。键盘导航可直接结束入场并操作最终布局，Escape/失活/设置变化/owner 关闭直接取消；不会等待 250 ms 才处理 Pipe 控制或用户输入。无 UI 框架或常驻动画服务，真实桌面圆角/阴影及系统版本差异仍需交互验收。

Backend → Pipe notification → 用户 TrayHost → Shell_NotifyIcon 气泡 → Frontend control Pipe/用户进程启动。只缓存最新尚未成功提交的一条；NIM_MODIFY=true 即清投递缓存，只证明 Shell 接受，不证明显示。注册/提交失败同线程 timer 每秒至多额外五次，耗尽/建 timer 失败丢弃；恢复期间 TaskbarCreated 不重置预算，也不重放已提交通知。

点击上下文只在成功提交时设置，Explorer 重启不清它。只有 NIN_BALLOONUSERCLICK 走通知激活；普通鼠标/键盘托盘选择打开主窗口。Win32 回调仅标识图标，不能区分重叠气泡的项目，常规/OpenWith 审核统一打开当前 Approvals，不猜最近 itemId。OpenWith 通知严格同 SID，diagnostic/空计数不造审批，见 [OpenWith](openwith.md)。

## 关闭与在途工作

Portable 关闭主窗口即关闭应用：先停止 InProcess admission，drain 已接收事务，再结束本地运行时并释放 token；App 最多等待 15 秒，超时记录未确认，不称已回滚，不发送 RequestShutdown/RequestPortableExit，不改 SCM。

Service 宿主普通关闭由 KeepBackgroundAfterClose 决定本次 Backend/TrayHost 是否保留；StartWithWindows 只决定下次登录，不覆盖此选择。App 显式 ShutdownMode，实际 Closed 后 await 退出，取消 Closing 不停服。Installer 沿 Backend→TrayHost 请求；系统 SessionEnding、服务控制关闭、secondary/fatal 路径不发旧 Portable 自动卸载意图。

Service StopCore 取消 CTS、等 monitor/独立 OpenWith 轮询、按策略结束用户进程、停 Pipe accept 并等 ShellNew mutation gate；当前无统一 await 全部 Pipe client task drain，不能保证每种已收请求完成后才退。App.OnExit 对 control server/普通 DI 释放各有短有界等待，页面各自清订阅。硬杀/断电不具备 catchable rollback 保证。

## 已发布 Service Portable 的兼容

以下仅适用于历史多文件 ZIP 的 Service 宿主，不是当前 Portable 能力。保留 [PortableServiceCleanup](../ContextMenuMgr.Backend/Hosting/PortableServiceCleanup.cs)、[PortableExitCaller](../ContextMenuMgr.Backend/Hosting/PortableExitCaller.cs)、[PortableStartupTransaction](../ContextMenuMgr.Backend/Hosting/PortableStartupTransaction.cs) 以支持仍可运行的旧包/设置/升级；不因新分发不再用 Service 就删除。

旧 RemovePortableServiceOnExit 缺字段默认 true、显式 false 保留；损坏/不可读策略保守 false，KeepBackground=false、AutoStart=false。Installer 隐藏并忽略移除；旧自动移除与 AutoStart 互斥，不替用户关闭另一项。参数和包标识不能替代授权。

专用 RequestPortableExit 仅接受实际本目录 Frontend 的活进程：Pipe SID、token SID、Session 一致，持进程句柄防 PID 重用，固定前端/Backend/manifest 及祖先文件身份防替换。排除其它登录 Session、Frontend/TrayHost 和未知 Pipe 消费者，与新连接 admission 同 gate；拒绝身份/消费者时保留 runtime，不提供任意卸载 API。

删除只在非模拟 LocalSystem、Session 0、--service 本进程，SCM 独立 LocalSystem/PID/ImagePath 精确匹配、demand、同目录真实 Portable 文件、可读合法策略和无 startup marker 时执行。配置复查与 Delete 用同句柄/有界 lifecycle mutex；拒绝 UNC/reparse/路径变化。前端先退出本目录 TrayHost，再请求；DeleteService 后释放句柄并正常 StopCore，不等自身 SCM 消失，不经第二次 UAC。

旧关机清理没有认证 Frontend，要求所有普通用户保留 policy 可核验，未加载 hive/预算不足即保留注册；认证独占前端退出只核调用者及已加载用户，不挂载离线 hive。MarkedForDeletion 不是 FullyRemoved，硬崩溃不尝试清理，失败不删 Data、不阻 StopCore。

旧启动策略事务持久 marker 先于 SCM/policy/JSON；同一提升进程条件补偿外部变化，只在提交/补偿核实后清 marker。`PORTABLE_STARTUP_ROLLBACK_FAILED`/不可读 marker 否决自动删除，显式修复完整验证后保守置 cleanup=false 再解 veto。settings writer 保留其它偏好及已提交生命周期字段；UI 事务中拒普通关闭。旧 startup pending-delete 有界观察不覆盖未知归属。MOTW 扫描/用户确认解除只限旧 Portable 当前 runtime 文件，不扩到用户文档。

维护决定：保持这些已发布协议/策略/SCM 清理边界，直到明确停止支持旧 Service Portable 及其持久设置；没有已核实的统一退休版本。当前单文件只暂停服务、读取/转换可信旧 Data，不调用上述自动移除/自启动事务。

## 验证

ServiceLifecycleTests、FrontendControlClientTests、PortableServiceTransitionTests 保护策略/身份/超时。真实 VM 另验 UAC 同/跨账户、SCM Running+Ping、停止/缺席/过渡/拒绝、其它路径副本、MMC 持句柄、WTS/RDP、隐藏图标与重启 Explorer、单实例竞争、关闭在途写及系统 shutdown。启动/提交日志只证明各自阶段，不能替代窗口、通知、物理停止或 SCM absent。
