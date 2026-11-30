# 构建、版本与 Release 自动化

本文负责源码准备、本地多目标构建、版本、GitHub Release 和 GitCode 附件同步；安装文件升级见[安装器](installer-deployment.md)，Scoop/winget 见[包管理器](package-managers.md)，ProbeHost 运行语义见[深入分析](deep-analysis-probehost.md)。

## 环境与入口

[ContextMenuMgr.slnx](../ContextMenuMgr.slnx) 包含 .NET 项目、Tests 与 native C++ ProbeHost。需要 .NET 10 SDK、Visual Studio C++ Build Tools/Windows SDK；发布 ARM64 还需 C++ ARM64 toolchain。Core 通过 `Microsoft.Windows.SDK.NET.Ref` 投影调用 PackageManager；Frontend/Backend/Core/TrayHost/Tests 当前 TFM 为 `net10.0-windows10.0.17763.0`，Contracts 为 net10.0。不要用直接 .winmd 的旧 SDK.Contracts 替代而引入 NETSDK1130；这与禁止为托盘引入 Windows App SDK 是不同约束。

[.gitmodules](../.gitmodules) 当前仅有 `Installer/InnoDependencyInstaller` submodule；ProbeHost 的 nlohmann/json 是 vendored header，不是 submodule。递归初始化保证依赖安装器内容；ISCC 位于独立的 `Installer/Inno Setup 6`，不能把缺少 ISCC 一概归因到该 submodule。

```powershell
git clone --recursive https://github.com/PLFJY/ContextMenuMgr.git
# 已 clone 时，在仓库根执行：
git submodule update --init --recursive
dotnet build .\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj
```

| 入口 | 职责 |
| --- | --- |
| [build.ps1](../build.ps1)、[build-release.bat](../build-release.bat)、[build-beta.bat](../build-beta.bat) | 默认所有 installer RID/mode 加 FD anycpu portable；MaxParallel 默认 3 |
| [Build-Target.ps1](../Scripts/Build-Target.ps1) | 单目标/CI，显式 Kind/Configuration/Platform/DistributionMode |
| [Build.Common.psm1](../Scripts/Build.Common.psm1) | MSBuild 属性求值、restore/publish、隔离输出、native/ISCC、package marker、zip/inventory |
| [Frontend csproj](../ContextMenuMgr.Frontend/ContextMenuMgr.Frontend.csproj) | 普通 build 的 Backend/TrayHost 复制和 native helper 构建/验证 |
| [NuGet.Config](../NuGet.Config) | restore 源配置 |

ISCC 解析函数为 `Resolve-IsccPath`：先仓库内，再 Program Files/PATH。当前没有 build.bat。本地脚本会生成/清理指定 build workspace，文档示例不是外部发布授权。

## 版本

唯一手改来源是 [Directory.Build.props](../Directory.Build.props) 的 AppVersion。FileVersion 为 `<AppVersion>.0`，AssemblyVersion 固定 1.0.0.0；InformationalVersion 普通为 AppVersion，Beta 追加 `-Beta`，不由每个 csproj 独立维护。脚本 `Get-FrontendVersion` 通过 dotnet msbuild 求值 InformationalVersion，空时才 FileVersion；`Get-BuildVersion` 为 Debug/Beta 再追加 `+<short SHA>`。

[Resolve-Version.ps1](../Scripts/Resolve-Version.ps1) 生成 tag/name/prerelease/previous_tag/should_create_release；Release tag `v<version>`、名称 `<tag>-Release`，Beta prerelease=true，Debug 构建但不创建 Release。脚本会 fetch tags，不应作为无副作用验证命令。Beta 基础版本必须高于最新已发布 Stable，门禁查询/API 风险见[包管理器](package-managers.md#渠道与版本)。

## 本地构建与发布布局

```powershell
.\Scripts\Build-Target.ps1 -Kind installer -Configuration Release -Platform win-x64 -DistributionMode self-contained
.\Scripts\Build-Target.ps1 -Kind portable -Configuration Release -Platform anycpu -DistributionMode framework-dependent
```

独立 portable Kind 只接受 FD anycpu；**SC portable zip 是 SC installer 目标额外输出**。后者先复制 publish 到 staging，将 `ContextMenuMgr.package.json` 改为 Portable 再压缩，不直接压带 Installer 标记的目录。Installer/Portable 都须带显式 packageKind，缺失会按 Installer 运行。SC 携带 runtime，FD 依赖目标 Desktop Runtime，不能互换命名或选择。

restore/publish .NET Frontend、Backend、TrayHost；native ProbeHost 用 MSBuild vcxproj，不用 dotnet publish。并行目标传专属 BaseOutputPath/--artifacts-path，helper OutputPath 从该根派生，避免 apphost/runtimeconfig/deps 互抢。`build.ps1` 对 publish-runs 隔离、收集 dist/artifacts.txt；目标失败停止调度并从 generic list `.ToArray()` 快照停止剩余进程。不要把 PowerShell 5.1 的 `@($genericList)` 当安全等价实现。

Backend 发布通过项目引用携带一份 `ContextMenuMgr.Core.dll`，并在 Service 的 deps 中声明 Core。`Resources/GuidInfosDic.ini` 由 Core 项目提供，部署路径仍相对于应用目录。Frontend 和 TrayHost 的 deps 只声明自身业务项目和 Contracts。Inno 将 Core 作为应用文件复制，并在关键应用文件清单中核对其 SHA-256。 [G1 验证](portable-refactoring-baseline.md#g1-实现与验证)

### 发布文件筛选

`Publish-Application` 为每个目标先创建干净的共享发布目录，再依次发布 Frontend、Backend、TrayHost 并暂存 ProbeHost；最后校验文件策略、TrayHost 本地化并写入包标识。Installer 和 Portable ZIP 共用该目录。根目录 [Directory.Build.targets](../Directory.Build.targets) 对三个托管入口和 Core 设置资产语言属性，两个发布目标分别筛选项目卫星元数据和发布文件。

- `SatelliteResourceLanguages` 在 NuGet 资产解析时保留中性资源以及 `en`、`en-US`、`zh`、`zh-CN`、`zh-TW`、`zh-Hans`、`zh-Hant`。该属性也传给普通开发 build 的 SDK 资产解析，影响取决于实际资产。共享目标在 publish 的 `ComputeIntermediateSatelliteAssemblies` 之后过滤项目生成的非允许 culture 项。`ComputeResolvedFilesToPublishList` 后还有一次解析资产过滤，覆盖包和其它 resolved items。规则按 `.resources.dll` 项和 culture 元数据识别。
- `CopyOutputSymbolsToPublishDirectory=false` 不复制托管项目自己的 PDB，`ResolvedFileToPublish` 过滤还排除传递资产中的独立 PDB 和非允许项目 satellite。`IncludeSymbolsInSingleFile=false` 禁止 SDK 将独立符号文件纳入 bundle。筛选先于 publish deps、bundle 和复制，普通 build 仍生成符号。现有依赖 `CommunityToolkit.Mvvm.dll`、`WinRT.Runtime.dll` 自带内嵌 Portable PDB，筛选保持 DLL 原字节。 [G0 实测](portable-refactoring-baseline.md#g-1-发布资产与分发基线)
- ProbeHost 发布阶段只暂存目标架构的 EXE 和 `ThirdPartyNotices/nlohmann-json-LICENSE.MIT`；其原生 PDB 不复制到发布布局。发布校验只报告意外 `.pdb` 或不允许的 culture satellite，不再删除文件。
- 发布脚本每目标从空目录开始，避免增量或并行运行遗留文件污染资产。过滤只排除上述两类文件，其余载荷字节不由该策略改写。

### ProbeHost 架构与许可

| 目标 | 携带 native PE |
| --- | --- |
| win-x86 | x86 |
| win-x64 | x64、x86 |
| win-arm64 | arm64、x64、x86 |
| FD anycpu portable | 非 Debug：x86/x64/arm64；Debug：默认 x86/x64 |

普通 Debug 默认 NativeProbeHostPlatforms=Win32,x64；Release/Beta 默认加 ARM64。Debug 需要三架构时可配置项目属性 NativeProbeHostPlatforms 为 Win32,x64,ARM64，并安装对应 toolchain。下列命令只强制重建当前配置的架构集合：

```powershell
dotnet build .\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj -p:ForceRebuildNativeProbeHost=true
```

[Build-NativeProbeHostArtifacts.ps1](../Scripts/Build-NativeProbeHostArtifacts.ps1) 兼容 Windows PowerShell 5.1，单进程解析 MSBuild 一次，按 label 检查 vcxproj/cpp/h/json.hpp 时间戳增量构建；csproj target 全部最新时直接跳过 PowerShell。clean/rebuild 清 native 输出。OutDir/IntDir 按目标和 x86/x64/arm64 隔离，普通本地在 `artifacts/probehost-native/<Configuration>`，发布在各目标 workspace。

MSBuild 前检查对应 cl.exe；外部进程环境规范化 Path/PATH，避免 C++ ToolTask 重复 key。不能假设 5.1 有 ProcessStartInfo.ArgumentList；共享实现含旧运行时参数路径。每 label 构建后检查 PE Machine（x86 0x014C、x64 0x8664、arm64 0xAA64），随后 [Verify-ProbeHostArchitecture.ps1](../Scripts/Verify-ProbeHostArchitecture.ps1) 验证整体。

runtime 只复制 `ProbeHost/<arch>/ContextMenuMgr.ProbeHost.exe`，无 managed DLL/deps/runtimeconfig/Contracts 依赖；`ThirdPartyNotices/nlohmann-json-LICENSE.MIT` 必须发布。json.hpp 编译进 EXE；WIC/windowscodecs.lib 编码 PNG，不另分发图片库。

## G3 单文件 Portable 验证

单文件验证使用独立的显式属性，不改变旧 `Build-Target.ps1` 目标或 Release 资产名：`BackendHostingMode=InProcess` 与 `PortableSingleFile=true`。`PortableSingleFile` 仅接受 `true/false`，开启时必须为 InProcess；单文件 publish 必须明确传 Windows RID（x86/x64/arm64），SDK 根据当前主机推断的 RID 不算显式输入。应用专属发布属性只在 Frontend 项目生效；Core/Contracts 仍作为正常程序集参与官方 SDK bundler。隔离路径将 Frontend 按 Configuration/RID/SelfContained 划分，普通 InProcess 和 Service 输出保持各自布局。

```powershell
$frontend = '.\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj'
$common = @('-p:BackendHostingMode=InProcess', '-p:PortableSingleFile=true')
foreach ($rid in @('win-x86', 'win-x64', 'win-arm64')) {
    foreach ($sc in @('true', 'false')) {
        $mode = if ($sc -eq 'true') { 'sc' } else { 'fd' }
        $output = "artifacts\g3-verification\publish\$rid-$mode"
        dotnet publish $frontend -c Release -r $rid --self-contained $sc @common -o $output
        if ($LASTEXITCODE -ne 0) { throw "Publish failed: $rid-$mode" }
    }
}
```

正式 G3 单文件采用 SDK `PublishSingleFile`，未启用 trimming、AOT、assembly merge 或 PE 后处理。SC 启用 native self-extraction 和 bundle compression；SDK 10 对 FD 开 compression 会报 `NETSDK1176`，所以 FD 明确禁用压缩，仍由官方 bundler 输出一个 apphost EXE。两个模式都关闭独立/内嵌产品 PDB。实际 EXE 需另外核验 PE Machine、RT_MANIFEST、版本、图标、runtimeconfig 和 bundle inventory，不能只看 `dotnet publish` exit code。

Native ProbeHost 在 Frontend `PrepareForBuild` 前构建并校验，再作为 stable logical-name 的嵌入资源进入编译，避免 WPF 临时项目遗漏动态资源。RID payload 规则见上表。`SkipProbeHostArchitectureBuild=true` 只适用于已存在输入的 bundle 验证；仍会校验必需文件及 PE 架构，不能用它生成缺失架构或证明 native 本轮重编译成功。

G3 实际实现将 XML 字典、Core GUID INI、图标、GPL-3.0-only 项目许可证、nlohmann/json MIT notice 和 RID 所需 ProbeHost PE 嵌入各自程序集。Frontend/Core 的资源 reader 在单文件编译分支从资源流读取，普通构建路径不变；设置页 Licenses and notices 入口可离线读取两份文本。首启按原交互用户身份在 `<exe目录>/Data/ProbeHost/<arch>` 校验并写入，后续 hash/PE 校验可复用或修复。运行路径、失败关闭及第三方 COM 令牌边界见[ProbeHost](deep-analysis-probehost.md#G3-单文件-portable)和[运行时数据](runtime-data-and-logging.md#probehost-持久缓存)。

官方 apphost 可能在 managed startup 之前把 native bundle 内容展开到 `%TEMP%\\.net`，也可由进程启动前设置的 `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 更换根目录。G3 不改全局环境变量；启动后的 managed 设置不能改变已经发生的 native extraction。尚未在同账户/跨账户 UAC 条件下核验提权帐户的 temp 路径 ACL、所有权和不同权限用户的可写性，故 elevated 公共运行仍为 release blocker。不要把可被较低权限用户写入的共享路径设为该 native cache。

G3 首次受限环境的 SDK 10.0.303 实际 bundle 清单、资源 hash、发布日志、TRX 和 PE 输入验证保存在忽略目录 `artifacts/g3-verification/`。x86/x64/arm64 的 SC/FD 六组合均已由当前源 clean publish 成功；为适配本机只安装的 10.0.15 apphost pack，验证命令显式使用 `AppHostPackVersion=10.0.15`、`EnableAppHostPackDownload=false`、`UseAppHostFromAssetsFile=false` 和该 pack 的 `AppHostSourcePath`，每种组合使用独立 `ArtifactsPath`。NuGet.org 不可达时，缓存回退到 ILLink.Tasks 10.0.15。每个发布目录均恰含一个 EXE；所有 PE machine、管理员 manifest、bundle v6 内容及 ProbeHost 架构/哈希均已检查。Beta x64 FD 也 clean publish 成功。解除工具沙箱后，正常还原并调用 native target 的六个 Release 组合也均通过 bundle 检查，七个旧分发目标重编译后的文件路径仍与 G2 相同。精确大小、哈希、测试与 Windows 启动验收见[Portable 基线 G3](portable-refactoring-baseline.md#G3-单文件-portable)。

G4 的 In-process 验证 EXE 为 `ContextMenuManagerPlus.Portable.exe`，与旧服务终止前端时使用的进程名区分。公开 Installer/ZIP 的 target 与资产名沿用原矩阵。

G4 在服务暂停范围修订前重跑六个 G3 单文件 SC/FD × x86/x64/arm64 发布组合和七个既有 `Build-Target.ps1` Release 目标。单文件复核重新验证了单 EXE、PE machine 与 RID、`requireAdministrator` 和 `uiAccess=false` manifest；旧矩阵生成六个 Installer Setup、三个 SC Portable ZIP 和一个 AnyCPU FD Portable ZIP。证据及大小清单位于忽略目录 `artifacts/g4-verification/`，基线报告记录了完整命令、产物路径和限制。arm64 FD 旧目标首次在较深验证目录编译 native ProbeHost 时遇到 MSVC `PathTooLongException`；将输出根缩短后重试成功。不要通过手动 `ArtifactsPath`/`ArtifactsPivots` 覆盖掩盖正常目标行为，也不要把文件布局验证描述为 WPF/ProbeHost/UAC 端到端通过。

服务暂停范围修订后，再执行六个 In-process 单文件组合。重建输出仍各只有一个 Portable EXE，PE machine/RID、管理员 manifest 与 G3 bundle 内容规则一致；六个组合的字节数及 SC/FD 映射见[Portable 基线 G4](portable-refactoring-baseline.md#g4-服务暂停与遗留-data)。readiness 修正后按正常 publish 命令生成 x64 SC EXE；维护者在该 EXE 上启动 Portable 并确认普通菜单开关和编辑命令控件均可用。其后当前源码又 clean publish x64 SC（73,023,896 字节，SHA-256 `1773648634FD8102DA5AF80075C48D620E339B433E4D00C680385276B43653AC`，72 条现有 analyzer/compiler warning、0 error），日志位于忽略目录 `artifacts/g4-verification/tests/g4-final-current-source-x64-sc-publish.log`；维护者随后启动此最新 EXE 并报告 SpecialMenu 与 Win11 普通管理控件正常，没有提交菜单注册表更改。完整 SCM 启停、真实菜单写入/读回和其余 Windows 集成场景仍按基线中单独列出的结果核对。启动后的 readiness 与当前源码验收目录均已生成 app-local Data；当前源码验证进程尚在运行，这些目录不再是 clean 发布输入。

## GitHub Release

[manual-release.yml](../.github/workflows/manual-release.yml) 只有 workflow_dispatch，输入 configuration、app_id、可选 7–40 hex commit_sha。

1. resolve-metadata 先 checkout main（完整历史），空 SHA 固定该次 main HEAD；指定 SHA 必须唯一解析且为 main 祖先，再 checkout source_sha。之后脚本、版本、release notes 与全部 build job 都取所选提交，不随 main 继续前进。
2. Resolve-Version、仅 Beta 的版本门禁、早期目的检查：分页列出 releases（含 draft），同 tag 已存在 Release 一律失败；已有 Git tag 必须解析到 source_sha，不移动 tag。
3. 七目标矩阵：三 RID × 两 mode installer，另 FD anycpu portable；三个 SC installer 各额外 zip，因此正常共十个 exe/zip。每目标上传 workflow artifact。
4. create-release 按 tag concurrency 串行且不 cancel-in-progress，再查目的；下载各 artifact/正文、flatten exe/zip、New-ChecksumTable 计算 SHA256 附正文。
5. softprops/action-gh-release 创建 **draft**，target_commitish=source_sha，overwrite_files=false、fail_on_unmatched_files=true。以 Release ID 回读 draft/tag/target、资产数量/精确名称、API digest 和正文 hash 表。
6. 维护者检查并手动 publish；此时才有包管理器 release.published 下游。draft 阶段 Git tag 未必已创建；当前 YAML 没有发布后 tag 回读 job，最终 tag commit 仍需维护者核验。

[New-ReleaseNotes](../Scripts/New-ReleaseNotes.ps1) 与 [New-ChecksumTable](../Scripts/New-ChecksumTable.ps1) 是正文生成入口。不要由 target_commitish 单独推断已有 tag 指向：GitHub 对已有 tag 忽略它。重复 draft/published/immutable Release 都不重写；无 Release 的同提交现存 tag 可继续。早期 guard、最终 guard、job concurrency 是当前防护，API/上传部分失败仍可能留远端对象，须查状态后决定恢复，不声称失败无副作用。

默认 github.token 需要 contents:write；可选 secret RELEASE_TOKEN 处理含 workflow 差异旧 commit 等权限需求，不能不足时静默改 main。源码只能证明 token 使用点，**不能证明 secret/权限已配置**。app_id 默认产品 GUID，修改其输入会影响安装身份，不是文档核查应执行的操作。

## GitCode Release 同步

[sync-gitcode-release.yml](../.github/workflows/sync-gitcode-release.yml) **当前仅 workflow_dispatch(tag)**，没有 release.published trigger。resolve-tag 中残留 release 事件分支、脚本支持 automatic/release Trigger 都不使事件自动发生。发布 GitHub draft 后必须维护者手动运行 Sync Release to GitCode。配置中未启用自动同步，不能从脚本分支推断触发器存在。

[Sync-GitCodeRelease.ps1](../Scripts/Sync-GitCodeRelease.ps1) 用 GitHub 已发布 Release/tag/实际 uploaded assets 为源，不重新生成正文，不镜像 Actions artifact/自动 source archives。需要 GH_TOKEN 和 GITCODE_ACCESS_TOKEN；只用 `https://api.atomgit.com/api/v5`，API Bearer 不放 query/对象存储 header，signed URL 不写日志。

流程：

- 拒绝 draft，解析 GitHub tag 实际 commit；分页查 GitCode tags 并等待同名同 commit（默认最多 15 次、间隔 12 秒），不创建/移动 tag 迁就发布。仓库 Git mirror 和附件 mirror 独立。
- 同名 Release 不存在 POST，存在 PATCH name/body/status；prerelease→pre、stable→latest。PATCH 不改 tag/target，最终不一致失败；409 创建冲突重新读并更新。
- 下载实际 GitHub assets，检查安全文件名/大小及可用 SHA256 digest；按精确名称只补缺失，重复同名状态拒绝。没有远端大小/hash 证据的已有同名附件只能跳过，不能证明字节一致。
- 取 upload_url 返回的 url/四 header，原始文件 PUT；仅 x-obs-meta-project-id、x-obs-acl、x-obs-callback、Content-Type，不转发 API token。可重试 HTTP 状态有界 retry；普通 API 传输异常可能直接失败，PUT 每次重新获取 signed URL；五分钟无读取进展取消，不限制有进展总时长。传输失败先查附件是否出现，再决定 retry，仍受远端回调延迟限制。
- 最终回读元数据/预期名称，summary 分别记录 uploaded/present/verified。它不等于再次下载远端字节 hash，也不证明 Git mirror 配置正确。

只有实际同步，没有 dry-run 参数。中途失败可留下 Release 元数据或部分附件；先检查平台同 tag/commit/名称/重复附件再手动重跑。不要将命名幂等当成远端内容完全可验证。自动配置、镜像进度、权限、API schema/网络均需真实平台核验；离线 [Test-Sync-GitCodeRelease.ps1](../Scripts/Test-Sync-GitCodeRelease.ps1) 仅覆盖判定逻辑。

## 故障与验证

| 风险 | 当前防护或限制 |
| --- | --- |
| PowerShell binding/splatting/外部参数 | 单目标有 ValidateSet；外部参数按参数数组传递，共享 wrapper 处理引号和环境；package workflows 用 hashtable splat。运行 5.1 与 pwsh 实际入口验证，不能靠同名参数或 dry-run 推断 real-run 分支 |
| JSON 单对象/数组形状 | Release/asset 处理多处显式数组归一，GitCode ConvertTo-ReleaseArray；不是全仓 universal parser，Scoop 嵌套数组约束见包管理器文档 |
| 架构/FD-SC/资产名称不符 | PE verifier、ValidateSet、精确 manifest asset match；仍需展开实际包核对 main/helper 架构和 runtime |
| checkout 体积/Windows 长路径 | 产品 source selection 用完整历史；winget 独立使用 sparse partial clone。优先短工作路径，不假设全仓开启 longpaths |
| 权限与部分远端成功 | token 不足即失败；检查 Release/tag/附件实际状态，不直接重跑覆盖已有 Release，不触发本任务范围外发布 |

安全离线验证可用 `Test-Sync-GitCodeRelease.ps1` 和包管理器 fixture；`Test-BetaVersionGate.ps1` 本身是实时 GitHub API 门禁，没有离线 fixture 开关，不能当成无网络测试；完整构建按上述入口、检查 package marker、native 布局/license、SC/FD 运行依赖和 Installer `/LOG`。不要为文档-only 检查运行 Resolve-Version 的 fetch、真实 Release、同步或 package push。

维护者端到端验证应覆盖 source pin/无效/非 main SHA、重复/并发 draft、不同提交现存 tag、token 权限、实际十资产与散列、手动发布/tag commit、GitCode 网络中断/补传，以及包管理器的 manifest/远端 PR/审核。本地生成/编译、fixture、dry-run 各仅证明自身阶段。

修改脚本、csproj copy/native target、版本或 workflow 时更新本文；更细安装与包管理行为只在对应权威文档维护。
