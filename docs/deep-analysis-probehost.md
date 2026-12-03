# Deep Analysis 与 ProbeHost

## 隔离与 token

[ContextMenuDeepAnalysisService](../ContextMenuMgr.Frontend/Services/ContextMenuDeepAnalysisService.cs) 仅在用户主动分析时启动 native [ProbeHost](../ContextMenuMgr.ProbeHost/src/main.cpp)。普通扫描只读注册/包元数据；第三方 Shell Extension 的 CoCreateInstance、IShellExtInit、IContextMenu.QueryContextMenu 只在子进程，不进入 Frontend/Backend。

ProbeHost 不常驻、不参与正常管理、不写本产品注册表或执行菜单命令。第三方代码本身可能有外部副作用，因此这是崩溃/卡死/架构隔离，**不是安全沙箱**。空结果、不支持接口、超时/crash 是预期分析限制，不等于开关/删除失败。

两种宿主共享 [ExecutionToken](../ContextMenuMgr.Frontend/Services/ExecutionToken.cs) 的按需获取、降权与挂起子进程验证；[身份与执行策略](process-and-privilege-flows.md#portable-原交互用户)分离。Portable 复用启动时保留的桌面身份，Installer 在分析时解析本桌面身份。普通调用方独立验证当前进程 SID/Session/INTERACTIVE；其 token 已满足策略时使用挂起 CreateProcessW，否则从调用方 token 派生并验证限制副本后使用 CreateProcessAsUserW，避免普通用户任意赋予 Explorer 派生 token 所需的 privilege。提升调用方使用 CreateProcessWithTokenW（限定同 Session）；环境来自目标用户 token。创建、环境、desktop 或实际 token 验证失败不回退提升执行，详细 API 错误进入诊断。

人工 restricted token 的管理员组为 deny-only、非必要 privilege 被删除，并检查实际子进程的 SID/Session/INTERACTIVE/Medium/UIAccess/组/privilege。它不是原生 UAC token，也不是安全沙箱；UAC 关闭、内置 Administrator、跨账户与各架构 COM 兼容不能从进程创建成功推断。handler 初始化/QueryContextMenu 失败仍为分析限制，不能提升重试。

## 架构与缓存

按 handler DLL PE machine 选 x86/x64/arm64 helper，未知时用当前进程架构；普通多文件布局可按现有 resolver 找旧 root helper，单文件分支只用已验证缓存、不回退旁置松散 EXE。ARM64 Windows 可能需要全部三架构，目录名必须与实际 PE 一致。发布包含集合见[构建发布](build-and-release.md#probehost-与发布筛选)。

Portable 构建将 RID 所需 native EXE 作为明确命名 Frontend resource。[ProbeHostCacheService](../ContextMenuMgr.Frontend/Services/ProbeHostCacheService.cs) 仅在获取执行能力后，使用原身份 token 提取至 `Data/ProbeHost/<arch>/ContextMenuMgr.ProbeHost.exe`，复用 bootstrap 已验证物理 Data 目标，固定目录句柄，拒错误类型/reparse/硬链接，比较嵌入 SHA-256 和 PE machine。缺失/普通损坏首次分析时使用唯一临时文件 flush、验证后替换；失败保旧文件。准备阶段可修复嵌入缓存，选择及运行前再验证；无效/不含架构 fail closed，不用外部文件。

单架构缓存失败不阻普通菜单管理；后续分析可重新准备。Data ACL 仍决定谁可改文件，不把 hash/prelaunch 检查夸大为抵御一切同机竞争者。它与 managed startup 前的官方 .NET native extraction 是两个边界，后者限制只在[构建文档](build-and-release.md#单文件原生提取限制)说明。

## 请求与结果

[ContextMenuDeepAnalysisContracts](../ContextMenuMgr.Contracts/ContextMenuDeepAnalysisContracts.cs) 与 native [Protocol](../ContextMenuMgr.ProbeHost/src/Protocol.cpp) 定义 JSON；[ShellProbe](../ContextMenuMgr.ProbeHost/src/ShellProbe.cpp) 执行探测。

| 模式 | 语义 |
| --- | --- |
| SpecificHandler | 只创建目标 CLSID 并初始化/QueryContextMenu；受 handler 上下文/接口支持影响 |
| WholeContextMenu | 创建示例目标完整 Shell 菜单，可能含系统和其它扩展，不证明单 handler 成功 |

操作生成 OperationId，写私有目录 request.json，传 `--request`/`--result`，WorkingDirectory 为 helper 所在目录。Installer 使用桌面用户 LocalAppData/Temp/ContextMenuMgr.DeepAnalysis；Portable 使用 Data/DeepAnalysis。操作目录仅给原 SID/SYSTEM/Administrators，继承 Medium mandatory label；不扩大至 Everyone。两种宿主均不重定向 stdout/stderr，以结果文件为主。原生 launcher 会将启动描述中的重定向标志规范化为 false，管线据该描述判断流归属；不得读取附加 Process 对象不具备的 StartInfo。

默认 5 秒/调用指定预算，取消/超时尝试结束进程并清本次目录，失败也保留诊断和 operation ID。结果优先文件，其次普通模式 stdout JSON；结果文件以 overlapped/no-follow handle 读取，拒目录/reparse，至多 4 MiB，不能拿同步句柄做异步 FileStream。启动失败即 ProbeHostStartFailed，表示未执行分析，不误报 JSON 错；拿不到进程句柄也尝试清目录。

菜单项 `iconPngBase64` 可选，旧 JSON 缺字段兼容。只 best-effort 转标准 hbmpItem HBITMAP 为 PNG；owner-draw、HBMMENU_* / CALLBACK、过大或无法安全转换跳过。单图标失败不使整次 QueryContextMenu 失败。

## 错误与验证

| 类别 | 诊断 |
| --- | --- |
| helper/架构 | MissingX86ProbeHost、MissingX64ProbeHost、MissingArm64ProbeHost、ProbeHostExecutableArchitectureMismatch、ArchitectureMismatch |
| 激活/接口 | CoCreateHandlerFailed、CoCreateHandlerNoIUnknown、ShellExtInitNotSupported、IContextMenuNotSupported、QueryContextMenuFailed |
| 正常无项 | SpecificHandlerReturnedNoItems |
| 隔离能力 | InteractiveUserUnavailable、ExecutionTokenUnavailable（本次分析友好错误，普通管理继续） |
| 执行失败 | ProbeHostStartFailed、Timeout、ProbeHostNativeCrash、ProbeHostNativeAccessViolation、ProbeHostStackBufferOverrun |
| 协议 | InvalidProbeHostJson、InvalidProbeHostOutput |

日志核选择原因、原 handler machine、helper 实际路径、API/native error、exit code、result/输出来源，不能用 WholeContextMenu 成功覆盖 SpecificHandler 失败。结果窗口解释不完整/空结果，详细路径/CLSID 默认折叠。

DeepAnalysisLifecycleTests 与 PortableEmbeddedResourceTests 保护启动失败清理、结果读取、资源/缓存边界；native build/PE 检查不执行第三方 DLL。真实同/跨账户 UAC、各架构 COM、超时清理、Explorer 依赖和不同 Windows build 仍须在可恢复环境验证，不能用历史单 handler 成功泛化。普通管理不得为解决分析失败改成进程内加载 DLL。
