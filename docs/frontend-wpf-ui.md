# WPF 前端与异步交互

## 所有权与就绪

[App.Services.xaml.cs](../ContextMenuMgr.Frontend/App.Services.xaml.cs) 是 DI 组合入口；[App](../ContextMenuMgr.Frontend/App.xaml.cs) 管单实例/控制 Pipe/退出；[MainWindow](../ContextMenuMgr.Frontend/MainWindow.xaml.cs) 管窗口、标题栏搜索、导航与刷新路由，不承载 registry 业务。[ShellViewModel](../ContextMenuMgr.Frontend/ViewModels/ShellViewModel.cs) 管导航/attention/全局命令，页面 VM 管各范围的呈现与操作生命周期。

`IBackendClient` 由单例 BackendClient 实现，组合列表缓存、操作 ID 和所选 transport。Service 构建用 NamedPipeBackendTransport；InProcess 构建用唯一 InProcessBackendRuntime.Transport，原用户 token 注入规则、图标、路径、应用身份等服务。Core/Contracts 及权限边界见[架构](architecture-overview.md)和[进程](process-and-privilege-flows.md)。

[ContextMenuWorkspaceService](../ContextMenuMgr.Frontend/Services/ContextMenuWorkspaceService.cs) 持有常规快照、通知、操作及 WPS 审核。`IsBackendReady` 来自真实连接/Ping；Portable 本地 ConnectAsync 成功即就绪，不依赖 SCM Running。变化传给已缓存行，新行从当前值初始化。增强菜单初始化与只读回填不发送开关请求；单项提交后先回读增强菜单状态并结束 Busy，工作区全量刷新由既有异常观察路径后台跟进，不占用该开关的完成等待。Ping 成功而快照失败是加载错误，不自动触发 UAC 重装。主列表 Apply 后结束主 IsLoading，后台审核刷新不阻塞它。

Settings 构造回填主题/语言/偏好不保存或远程写；订阅 workspace 就绪，在后端可用后单飞加载远程状态。加载失败保留意图与禁用状态，不因 finally 放开未知开关；本地语言/日志偏好可继续修改，稍后同步运行时。Portable 不启动 WPS/OpenWith 审核循环，生命周期/自启动/TrayHost 按宿主能力禁用。

Installer 的三个拦截开关由 `SettingsPageViewModel` 经 workspace/client 和认证 Pipe 读取服务偏好，默认行为和关闭语义见[状态与监控](state-and-monitoring.md#installer-拦截设置)。回填不触发写入；加载、切换与全局刷新共用独立串行 gate，首次查询成功前或断连时禁用。保存失败只查询一次权威状态，查询仍失败保持禁用至刷新，不重发 mutation；旧服务缺 DTO 时也不开放开关。收到服务 `InterceptionSettingsChanged` 时在同一 gate 内重新查询，页面销毁时拆除订阅；通知不直接覆盖在途状态。Portable 不显示。

Registry Write Protection 两宿主均显示，物理 Enabled/Disabled 才同步镜像，Partial/Unknown 显示状态与恢复入口。**设置页刷新统一由右上角全局刷新路由到 SettingsPageViewModel.RefreshAsync，并与转换串行**，没有独立写保护刷新按钮。查询失败为 Unknown；软件设置 reset 先验证物理解锁，失败停止。完整 ACL 契约只在[注册表模型](registry-model.md#registry-write-protection)。

## 导航与布局

[ModernNavigationView](../ContextMenuMgr.Frontend/Controls/Modern/Navigation/ModernNavigationView.xaml.cs) 实现 WPF-UI INavigationView，保留 INavigationService、原 MenuItems/Source、TargetPageType、binding/visibility/badge，不另造导航集合。[ModernFrame](../ContextMenuMgr.Frontend/Controls/Modern/Frame/ModernFrame.cs) 是 Page 宿主，按 DI/provider/Activator 创建。Page 不放 Border/Grid/TabItem/普通 ContentControl；嵌入内容用 UserControl，如 SpecialMenuContentView。

转场由真实 Loaded/NavigationCompleted 协调，支持 Entrance/Fade/Slide/Suppress，遵守系统动画设置。转场期间新旧内容不命中，导航仍可打断；取消必须拆旧 storyboard/Loaded 订阅/过期回调，重复当前页在创建前短路。不要用固定 Delay 猜页面就位，也不要以省略动画掩盖阻塞。INavigationPresentation 在完整转场后激活应用分组/SpecialMenu 首次请求，快速离页不加载已放弃页面。

滚动所有权显式声明：Frame 默认 ContentScrollHost；Self 页面负责内部有界 ModernScrollViewer/虚拟化 ListBox，导航经 INavigationScrollOwner/Target 回顶或恢复。经典分类使用 Recycling/Pixel 虚拟化，将页头与既有 ItemsView 组合；其专用滚动条列在轨道上下始终显示快速导航按钮，不覆盖列表内容。应用分组固定顶部搜索，下方将组头/行平铺虚拟化；SpecialMenu 普通/只读项共用有界列表。不能套无限高度 ScrollViewer 破坏虚拟化或靠嵌套 Frame 修组合。

FileTypes 批量管理是内部隐藏 UserControl，不新增导航页/tab；返回保留原 tab。按需动作组显示物理来源，弱候选初始不纳入，确认固定选中物理项，取消只停止后续项。匹配/删除事务归[注册表模型](registry-model.md)。

FileTypes 页签按 `ContextMenuSceneKind` 绑定和回读，不依赖显示顺序的索引；分析跳转先定位场景再查询。批量管理在固定说明/操作区下使用一个有界虚拟化列表，组折叠只隐藏行，不清除组或物理注册项的勾选。场景浏览器的范围、筛选和显示选项位于结果区之前；分析结果由其内部 `ModernScrollViewer` 独立滚动。

Other Rules 保留顶部页签和 `ModernNavigationSelector` 的并排列表/详情交互。增强菜单与详细编辑的详情区由 `NavigationDetailPresenter` 保留新旧两个模板实例，复用 `EntranceNavigationTransitionInfo` 的 450 ms timeline：旧内容 150 ms 淡出，新内容先隐藏 150 ms，再从 140 DIP 上移 300 ms，入场曲线 `(0.1,0.9,0.2,1)`、退场曲线 `(0.7,0,1,0.5)`；不是同时淡入。模板绑定/layout 后在 Loaded 优先级启动，转场期间内容不可点击，导航保持可中断；首次显示、重新加载、相同选择及隐藏期间回填只直接呈现，只有可见时实际切换分组才动画。卸载取消回调并释放旧内容。selector 使用视口内独立指示条，对本页等宽、同深度项按 600 ms timeline 先伸长再收拢，分界为 `0.333`，前段曲线 `(0.9,0.1,1,0.2)`、后段 `(0.1,0.9,0.2,1)`；滚动/布局变化直接定位，未实现容器时隐藏，不改变 ListBox 键盘选择与焦点语义。参数来源为 WinUI 的 [ThemeTransitions.cpp](https://github.com/microsoft/microsoft-ui-xaml/blob/main/dxaml/phone/lib/ThemeTransitions.cpp#L2826) 与 [NavigationView.cpp](https://github.com/microsoft/microsoft-ui-xaml/blob/main/controls/dev/NavigationView/NavigationView.cpp#L2019)。这是 WPF 模板与 RenderTransform 实现，不引入 WinUI/Composition 运行时；指示条用单层几何表达本页同层级等尺寸双条重合的轮廓，不实现树状导航不同深度分支。两者遵守 `SystemParameters.ClientAreaAnimation`，只影响呈现，不延迟后端请求。二级导航宽度按该页签实际内容区的 28% 计算并限制在 150–240 DIP，窄窗优先把宽度留给规则编辑区；两栏以细分隔线区分并各自滚动。导航只在同名组需要消歧时显示技术路径，所选组的完整路径仍在详情标题下。详细编辑保留原布尔异步切换、数值/字符串输入与 `ApplyCommand`，输入列伸缩，应用列自适应。

默认激活（托盘普通点击/--show-main）有待审批时转 Approvals，否则常规文件页；异步队列加载后只在用户尚未改变默认目标时跳转。显式 OpenApprovals/OpenWith/itemId 目标优先，不被默认选择覆盖。Portable 没有审批能力，不能沿旧 Service UI 分支启动后台工作流。

## 主题、本地化与独立视觉树

FrontendThemeService 在窗口创建/显示时应用保存主题。Light/Dark 停 SystemThemeWatcher，System 才 Watch/ApplySystemTheme。颜色使用 DynamicResource，不用根 Foreground 推断模板/Popup/触发器已正确。标题栏专有样式不跨用普通按钮；可交互标题栏控件设 WindowChrome.IsHitTestVisibleInChrome。

LocalizationService 支持 System/zh-CN/en-US/zh-TW，同步 Strings.resx、Strings.zh-CN.resx、Strings.zh-TW.resx；TrayHost 资源独立，切语言通知 reload。系统名称用用户 Windows UI 语言，不用 Service 语言。Portable DI/偏好前的停服/迁移提示直接按 Windows UI 语言选三语资源，不提前构造写设置服务。

IE MenuExt 的行标题由 `SpecialMenuItemViewModel.DisplayName` 去除 Win32 助记符 `&`，`&&` 显示为字面量 `&`；筛选、排序及确认提示沿用该显示名。DTO、Id、KeyName、注册表路径和编辑框仍保留原始名称，避免只编辑命令时因显示净化而重命名键。

Popup/Flyout/AutoSuggest 脱离视觉树，DataTemplate 以行 VM 为主，不能依赖 Window ancestor/错误 ElementName/TemplatedParent；需要父上下文时通过 PlacementTarget 显式桥接。binding 错误先查 Style/Template。系统保护只读说明使用动态 caution 色，不以该标签推断 ACL 已锁定。

窗口保存 normal RestoreBounds/Maximized，不保存 Minimized，恢复校验 virtual screen。顶部 service banner/InfoBar 在标题栏下 Canvas 浮层，不卡主内容测量；BannerPresenter 管入退场、反向中断和卸载清理，InfoBar 自身不抢先 Collapsed。服务 banner 最短阅读时间只延迟呈现，不延长实际安装 Busy/就绪。深分析详情默认折叠、结果限制常驻提示、关闭按钮浮层不参与滚动测量。错误诊断弹窗在 WPF-UI 首次定尺寸后恢复按内容调整高度，展开/收起详细信息时重新测量窗口；长详情在有界只读文本框内滚动并可复制。

## 列表缓存与合并

MenuListCacheService 仅存呈现 DTO；身份/路径/容量见[运行时数据](runtime-data-and-logging.md#列表缓存)。Workspace 服务普通分类/应用分组；Win11、SpecialMenu、Scene/FileTypes、子菜单各有范围缓存。恢复缓存不发 ItemDetected、不建后端 baseline，不恢复 Busy/Uncertain/ShellNew 锁状态；后端未就绪不可写。

有效零项也是已有快照。仅无缓存首载显示延迟占位；刷新保留旧列表和失败前数据，顶栏 ProgressRing 表示当前范围真实查询。同范围复用在途任务，换 Scene 范围使旧代次失效，不拼接不同 scope。空/重复 Id 诊断失败，不静默取首项覆盖完整快照。

覆盖率按经典/Win11、ShellNew 物理/包分区合并；不完整分区保留未返回项，不覆盖最后完整磁盘快照。BackendClient 后台比较 DTO（含嵌套 metadata）并复用等价对象；UI 从当前缓存代次取合并结果，只改变化行。IncrementalCollection 不发 Reset；图标后台加载/Freeze，按来源丢旧结果，不在每个卡片构造同步读盘。

图标预览仅提取 PE/ICO 资源；资源 ID 特例使用 LoadLibraryExW 的 AS_DATAFILE_EXCLUSIVE/AS_IMAGE_RESOURCE，不执行 DllMain。不使用 SHGetFileInfo/关联图标 handler 回退，动态图标无法从资源取得时显示默认图，避免提升前端激活第三方 Shell handler。

扫描版本、逐项 mutation 计数、权威结果和移除标记共用缓存锁。旧扫描/迟到消息不能覆盖新提交或复活已清理项，只读核对不能结束在途写。reset 增代次，旧任务不得再写回；永久清理按 DeletedAtUtc 核对，一 scope 一次持久化。generic ItemStateChanged 只改 workspace 已有 Id，不把 scene-only 项引入全局池；ItemDetected 才按业务加入。

MenuListTransitions 仅动画已实现且在 viewport 的容器；退出 adorner 不可交互，虚拟化复用清 transform，Unload 拆回调。物理移除由 backend 的 MENU_ITEM_REMOVED 授权，不由动画/缓存缺项推断。

Win11 应用名/logo 共用按 package full name 的异步任务，失败可重试，单搜索取消不取消共享任务。原用户 package AppList/manifest 的应用列表 targetsize 图优先，其次系统 AppDisplayInfo.GetLogo；静态路径须留包目录，不执行应用或改权限。卸载/过期任务不通知已移除行。

## 异步操作与结果

单项 Busy 在 await 前置位，按钮保留槽位，用 AsyncToggleSwitch/进度环呈现；首帧等待有界，隐藏窗口不能无限等渲染。DelayedLoadingPresentation 只管理延迟显示/最短呈现，不人为延长真实 IsLoading。筛选等本地任务不激活整页网络加载。

mutation 超时/断连/取消不等于未写。按[IPC 预算与回读](process-and-privilege-flows.md#请求通知与不确定结果)独立核对：权威目标状态成功、权威旧状态才回退、仍未知显示 Uncertain 并禁重复写，fresh notification/refresh 才解除。item version 防旧失败覆盖新结果；迟到通知按 operation ID 去重/重放。不要靠重新发 mutation 猜终态。

确认外部变化/一致性提示可以即时本地隐藏，再异步 Acknowledge；明确失败只恢复同一代次提示，超时只读核对，未知锁定至刷新。ShellNew 三态、OpenWith journal、Win11 全应用/双 CLSID、文档图标撤销各按机制文档处理，不泛化为布尔回退。

只有后端验证成功且需用户刷新 Explorer 的设置调用 ExplorerRestartStateService.MarkRequired，由用户执行 Clear；Win11 应用开关不标记，global classic tweak 依赖 Changed。错误按稳定 ErrorCode 本地化，详细路径/堆栈写日志，IPC client 不依赖 Localization/Settings，避免数据 ACL 修复依赖回环。

## 搜索与批量呈现

ContextMenuGlobalSearchService 只搜**已加载** workspace 传统分类与 Windows11ContextMenuService.CurrentItems，不覆盖 SpecialMenu、FileTypes、OtherRules、Approvals/Settings。输入只本地匹配，不访问 registry/backend/disk；最多展示 12 项，仅展示项异步取图标。索引按稳定 Id 差量更新，图标不触发文字重建，语言/设置才重建。Matcher 忽略标点，如 7zip 可匹配 7-Zip。

AutoSuggestBox 的 UserInput 事件 Handled=true 后自己更新 ItemsSource/IsSuggestionListOpen，避免控件默认过滤覆盖；SuggestionChosen 使用 SelectedItem，QuerySubmitted 使用 QueryText，Enter 打开首项，后台候选更新不重开弹层。导航通过 GlobalSearchNavigationFilterService 传页/类别/文字/Id，目标页消费；应用定位显示该组全部成员，用户编辑文字退出导航筛选，不额外扫描补救。

分类/Scene 本地筛选可取消防抖，离页取消。HideDisabled 只隐藏未删除禁用项，deleted 保持可见；排序不按 enabled，防开关跳位。Win11 紧凑/详细视图由独立的 `Windows11ContextMenuListViewMode` 保存，不读写 classic 列表模式；身份、位置和说明只在详细视图显示。行内开关右侧的更多操作提供备注编辑，以及有 COM 服务器路径时的文件位置入口。详细模板可去重与 command 完全相同的说明，但不改后端 Notes。

应用分组使用展开状态和选择状态分离的扁平虚拟化行；折叠不修改行模型的勾选，重新构造组时按稳定身份恢复展开状态。标题栏搜索按可用空间伸缩；窗口缩窄时只收起标题和刷新文字，保留搜索及主要操作，条件操作仍按其原有条件出现。WPS 文档图标说明通过信息按钮的动态主题 Popup 提供，支持悬停、焦点/键盘和点击打开，离开延时关闭、Escape/外部点击关闭，视图卸载时关闭；关闭说明按当前备份状态显示一次，修复状态错误留在开关下方，不在说明中重复。

应用分组与审批勾选由行 VM 保存，不靠 ListBox selection；可见集合头部三态全选不改隐藏项，批次仍包括已勾隐藏项并显示数量。批次固定起始成员，逐项重核当前身份/状态，不把删除隐式换恢复，不纳入后来新项。应用分组成功达到目标才清勾选，失败/跳过/未知保留；审批已尝试行取消勾选、失败可重选。Busy 防跨组/逐行重复提交。

审批用 IApprovalQueueItem 只共享呈现；regular/Win11/WPS 与 OpenWith 各走原决策语义。OpenWithReviewQueueService 在 UI Dispatcher 串行查询/决策，刷新单飞保留 invalidation，失败保队列、暂停决策。通知只触发查询，角标由真实队列汇总而非计数消息生成。WPS 刷新首延 5 秒、成功后 15 秒、失败退避至 60 秒，同时有界同步 OpenWith 队列，不创建 UI 高频全 Applications 扫描。

## 输入、清理与验证

ModernScrollViewer/ModernListScroll 共用 wheel policy：完整刻度动画、小 delta 保留分数，反向从可见 offset 起，系统 WheelScrollLines=0/page 与禁动画生效；触摸用 WPF 原生 panning/惯性，不造 TouchMove。内层实际抵边才交外层，ComboBox/Popup 独占；保持 CanContentScroll/Pixel 虚拟化，不全局改 false。输入形状不是硬件识别，真实鼠标/触板/触屏分别验。

ViewModel Dispose/Unload 取消 refresh/debounce/icon/loading/animation，拆 language/settings/workspace/filter/activation 订阅。Frontend 本地打开文件/URL/Regedit 留用户 Session，Portable 通过原用户 token；Regedit 用完整 hive LastKey，同 Session 已有实例时 -m，不杀旧窗口，启动成功不证明定位正确。

验证以 WPF 构建加真实主题/交叉语言/窄窗、Popup 键鼠、快速导航、Busy 首帧、缓存加载/不完整扫描/迟到结果、关闭清理为主。DebugTools 仅 Debug 编译；传统菜单状态预览复用分类卡片模板，模拟项仅在调试窗口内存中存在，不能执行卡片操作，状态不代表注册表或后端结果。策略测试不证明模板/触摸/Explorer；SCM 与进程退出归[生命周期](runtime-lifecycle.md)。
