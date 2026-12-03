# 构建、版本与 Release

## 环境与入口

需要 .NET 10 SDK、Visual Studio C++ Build Tools/Windows SDK；ARM64 另需 C++ ARM64 toolchain，Installer 需 Inno Setup。[.gitmodules](../.gitmodules) 只有 Installer/InnoDependencyInstaller；ProbeHost 的 nlohmann/json 是 vendored header。ISCC 不在该 submodule，Resolve-IsccPath 从环境 INNO_SETUP_COMPILER、仓库 Installer/Inno Setup 6、Program Files/PATH 解析。

```powershell
git clone --recursive https://github.com/PLFJY/ContextMenuMgr.git
git submodule update --init --recursive
dotnet build .\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj
```

[build.ps1](../build.ps1) 是本地矩阵入口，build-release.bat/build-beta.bat 为快捷入口；[Build-Target.ps1](../Scripts/Build-Target.ps1) 管单目标/CI，[Build.Common.psm1](../Scripts/Build.Common.psm1) 管属性求值、restore/publish、native、验证及 ISCC。深路径可触发 MSVC/Windows 长路径限制，使用短 workspace，不用错架构二进制补输出。

## TFM、API 投影与依赖

所有 C# 项目（含 Tests/verifier/fixture）使用 `net10.0-windows`，不是 Windows SDK 版本化 TFM。[Directory.Build.props](../Directory.Build.props) 设 IncludeWindowsSDKRefFrameworkReferences=false；WPF 保留 WindowsDesktop framework。产品最低系统约束仍 Windows 10 1809，具体 API/Win11 功能另有 OS gate；TFM 简化不授权调用新 API。

| 机制 | 当前责任 |
| --- | --- |
| CsWin32 | 生成 Win32/PInvoke，生成器为私有依赖 |
| CsWinRT Embedded | Core 内部 PackageManager、Package/AppList、WinRT async/stream 投影与 helpers |
| Microsoft.Windows.SDK.NET.Ref | metadata-only NuGet 输入，ExcludeAssets=all/PrivateAssets=all，仅 FoundationContract/UniversalApiContract WinMD 供生成 |
| CommunityToolkit.Mvvm | 标准 PackageReference/source generators，无手工 HintPath 或 assembly-selection workaround |

[Core csproj](../ContextMenuMgr.Core/ContextMenuMgr.Core.csproj) 独占投影，DTO/Contracts/WPF VM 不暴露这些类型，不部署独立 Microsoft.Windows.SDK.NET.dll/WinRT.Runtime.dll，也不能含对应 AssemblyRef。WindowsSdkPackageVersion 在 Directory.Build.props 固定构建元数据，不指定 TFM/运行时 DLL；[CsWinRTProjection.props](../ContextMenuMgr.Core/CsWinRTProjection.props) 限定投影闭包。包路径取 NuGet 的 PkgMicrosoft_Windows_SDK_NET_Ref，不依赖 Windows Kits 绝对路径；新增 API 须审 include closure，不生成整个 Windows.*。

Core 的 `System.Drawing.Common` 保持 10.0 维护线，与 .NET 10 Desktop runtime 的绘图/剪贴板实现一致。11.0.0 的 net10.0 资产会带入 `System.Private.Windows.Core` 11，并引用未由该包声明的 `System.Reflection.Metadata`、`System.Collections.Immutable`、`System.Formats.Nrbf` 11；还原/构建成功不能证明 WPF 复制、剪切、粘贴或拖放可用。升级此依赖须核实际 AssemblyRef 闭包并执行 WPF 文本剪贴板验证。

[Directory.Build.targets](../Directory.Build.targets) 只对 Core CsWinRT 生成目录注入已观察到诊断的 pragma，替换旧头，不放宽手写代码/其它项目。升级 generator/WinMD 后 clean build 重审诊断，不扩大全局 NoWarn。

版本只以 csproj/props 为准。[NuGet.Config](../NuGet.Config) 使用 nuget.org、仓库 .nuget/packages，清 fallback；核直接/传递依赖及实际 resolved assets，包主版本不等于 TFM。当前无版本 Windows TFM 正常选择 Toolkit 通用 net8.0 资产；不能恢复 Windows-specific 手选 DLL 间接带 WinRT.Runtime。离线缓存或历史审计不代表当前依赖已在线核验。

## 宿主与 publish

BackendHostingMode 默认 Service，InProcess 编译本地宿主并隔离 artifacts。PortableSingleFile 只接受 true/false，true 必须 InProcess；publish 显式 win-x86/win-x64/win-arm64，不接受 SDK 隐式 host RID/AnyCPU。Frontend 承担 exe-only 属性，Core/Contracts 正常程序集进入官方 bundler。

```powershell
.\Scripts\Build-Target.ps1 -Kind installer -Configuration Release -Platform win-x64 -DistributionMode self-contained
.\Scripts\Build-Target.ps1 -Kind portable -Configuration Release -Platform win-x64 -DistributionMode self-contained
.\Scripts\Build-Target.ps1 -Kind portable -Configuration Release -Platform win-arm64 -DistributionMode framework-dependent

# 单文件直接发布；其它 RID/模式使用独立输出目录
dotnet publish .\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj -c Release -r win-x64 --self-contained false -p:BackendHostingMode=InProcess -p:PortableSingleFile=true -o .\artifacts\portable-win-x64-fd
```

Installer 发布 Frontend/Backend/TrayHost，共用一份 Core/Contracts；Frontend/Service deps 声明 Core，Core 提供外部 GuidInfosDic。Portable 仅 Frontend/Core/Contracts，requireAdministrator/uiAccess=false，无 Service/TrayHost，默认 ContextMenuManagerPlus.Portable.exe，可改名。

TrayHost 的图形 API 仅由既有 CsWin32 生成 Win32 COM/PInvoke，使用系统 D3D11/Direct2D/DirectWrite/DirectComposition，不新增图形运行时 DLL、Windows App SDK 或 WinRT 投影。其 `GenerateSupportedOSPlatformAttribute=false` 避免无版本 Windows TFM 自动生成的 Windows 7 标注覆盖 `Properties/AssemblyInfo.cs` 的产品最低系统标注；菜单资源与硬件不可用回退归[生命周期](runtime-lifecycle.md#trayhost-与通知)。

单文件用官方 PublishSingleFile、IncludeNativeLibrariesForSelfExtract=true、IncludeAllContentForSelfExtract=false，无 trimming/AOT/merge/PE 后处理。SC 含目标 runtime 且压缩；FD 不压缩，依赖同架构 .NET Desktop Runtime。XML 字典、图标、GUID INI、GPL/MIT notices 和 helper 在所属程序集资源中，离线 notices 可读，旁置同名字典不能覆盖嵌入定义。运行边界见[架构](architecture-overview.md)。

## 版本与十二目标矩阵

唯一手改版本为 Directory.Build.props AppVersion。FileVersion=AppVersion.0，AssemblyVersion 固定 1.0.0.0，InformationalVersion 普通 AppVersion、Beta 加 -Beta。脚本 MSBuild 求值 InformationalVersion，空时才 FileVersion；Debug/Beta 构建版本再加 +shortSHA。

| 配置 | assetVersion / tag / Release name |
| --- | --- |
| Release | `AppVersion` / `v<version>` / `<tag>-Release` |
| Beta | `AppVersion-Beta+SHA` / `v<version>` / 同 tag，prerelease=true |
| Debug | 构建版本含 +SHA；不创建 Release |

公开矩阵为 **3 RID × Installer/Portable × SC/FD=12 EXE**。每种架构 x86/x64/arm64 都有以下四名：

| 分发/模式 | 文件名 |
| --- | --- |
| Installer SC | `ContextMenuMgrPlus-<assetVersion>-<arch>-self-contained-Setup.exe` |
| Installer FD | `ContextMenuMgrPlus-<assetVersion>-<arch>-framework-dependent-Setup.exe` |
| Portable SC | `ContextMenuMgrPlus-<assetVersion>-<arch>-self-contained-portable.exe` |
| Portable FD | `ContextMenuMgrPlus-<assetVersion>-<arch>-framework-dependent-portable.exe` |

名称大小写精确，无 Portable ZIP/AnyCPU 公开目标，Installer 不顺带 ZIP。历史 Release 不删，旧数据支持归[运行时数据](runtime-data-and-logging.md#迁移与遗留-portable-data)。

```powershell
.\build.ps1 -Configuration Release -MaxParallel 3
.\build.ps1 -Configuration Beta -MaxParallel 3
```

默认并发 3，按 run/目标/RID/mode 隔离 restore/publish/native 路径；restore/publish 属性一致。每目标干净输出，build/dist 收精确预期 EXE，另写 artifacts.txt，日志 build/logs，inventory 在 publish root/artifacts。失败停止调度并按 generic list `.ToArray()` 快照停止剩余进程；PowerShell 5.1 的 `@($genericList)` 不是安全等价替换。已运行产物旁 Data 不得进入 clean 发布输入。

## ProbeHost 与发布筛选

| RID | native helper 集合（多文件/嵌入一致） |
| --- | --- |
| win-x86 | x86 |
| win-x64 | x86、x64 |
| win-arm64 | x86、x64、arm64 |

普通 Debug 默认 Win32,x64，Release/Beta 加 ARM64；NativeProbeHostPlatforms 可显式配置。强制重建：`dotnet build .\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj -p:ForceRebuildNativeProbeHost=true`。Portable 在 PrepareForBuild 前构建 helper 再编资源，防 WPF 临时项目遗漏。

[Build-NativeProbeHostArtifacts](../Scripts/Build-NativeProbeHostArtifacts.ps1) 单次解析 MSBuild，按源码/header 时间戳增量，OutDir/IntDir 按架构隔离；检查 cl.exe、规范化 Path/PATH，兼容 5.1 参数路径。SkipProbeHostArchitectureBuild 只复用已有且校验输入，不证明本轮 native rebuild。每次核 PE：x86=0x014C、x64=0x8664、arm64=0xAA64，[Verify-ProbeHostArchitecture](../Scripts/Verify-ProbeHostArchitecture.ps1) 检整体布局。

多文件只暂存 helper EXE 与 ThirdPartyNotices/nlohmann-json-LICENSE.MIT，不带 native PDB/managed runtimeconfig；json.hpp 编进 EXE，图标用 WIC/windowscodecs，无额外图像库。不得改 license/notice。

发布筛选在 bundle/deps/复制前执行，保中性及 en/en-US/zh/zh-CN/zh-TW/zh-Hans/zh-Hant，去独立 PDB/其它 satellites；普通开发符号保留，第三方 EmbeddedPortablePdb 保原 DLL 字节，不剥离。PublishReferencesDocumentationFiles=false 阻引用 API XML，不按扩展名通删运行 XML。校验报告额外文件，不靠落盘清理放行。

## 产物验证

[Verify-PortableSingleFileArtifact](../Scripts/Verify-PortableSingleFileArtifact.ps1) 核 PE/管理员 manifest，[PortableBundleInspector](../Scripts/PortableArtifactVerifier/PortableBundleInspector.cs) 是唯一结构化 bundle parser，不使用 ILSpy/第二套 PowerShell 清单。检查必须覆盖：

- publish 恰一 EXE，PE/RID、版本、manifest；entry 路径/类型/范围、重叠/尺寸/有界解压，runtimeconfig 的 SC/FD 区别。
- 无 Service/TrayHost/Test/数据/报告、独立符号、禁用投影 DLL/AssemblyRef、不允许 culture；产品 PE debug directory、第三方 payload hash 与输入相符。
- 嵌入字典/许可与精确 helper 架构集合，真实 PE bytes/hash 对 native input；最终版本化资产与 publish EXE 长度/hash 相同。

共享 verifier 输出以跨进程文件锁保护，SDK+源/项目/导入文件 SHA256 指纹决定复用；缺 DLL/deps/runtimeconfig 或失败不写成功标记。并行矩阵先准备，单目标同样检查。Installer 检内部 main/helper 架构、Core/资源/notices、SC/FD runtime inventory 和 Inno 编译；外壳 EXE 或 build exit code 不能证明内部布局。安装端验证见[安装器](installer-deployment.md)。

## 单文件原生提取限制

官方 loader 在 managed startup 前提取 native 库，Windows 默认 `%TEMP%/.net`，启动前 DOTNET_BUNDLE_EXTRACT_BASE_DIR 可改根；managed bootstrap 无法事后修正已使用缓存。较低权限主体不得写提升应用的提取根，见[官方单文件说明](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)。

**未解决部署边界：** 产品没有自定义 native loader/高完整性专用缓存 DACL。官方 Windows extractor 缓存复用检查存在性，不按本产品嵌入 hash 核已有 native DLL，目录继承默认安全描述符。因此提升账户 temp/custom root 的 DACL、完整性标签、reparse 及同/跨账户有效写权限影响执行信任，低权限可写根不能称安全；弱 ACL 缓存问题未由当前代码解决。

核对目标 runtime 的 [extractor](https://github.com/dotnet/runtime/blob/v10.0.15/src/native/corehost/bundle/extractor.cpp) / [Windows PAL](https://github.com/dotnet/runtime/blob/v10.0.15/src/native/corehost/hostmisc/pal.windows.cpp) 并实测；链接用于源码定位，不是永久 runtime pin。ProbeHost Data hash 校验是另一条边界，不覆盖官方 native extraction。不要把 bundle 静态验证当提权执行安全证明。

## GitHub Release

[manual-release.yml](../.github/workflows/manual-release.yml) 仅 workflow_dispatch，输入 configuration、app_id、可选 7–40 hex commit_sha。空 SHA 固定该次 main HEAD，指定 SHA 必须唯一解析且为 main 祖先；后续脚本/版本/notes/build 全取 source_sha。

[Resolve-Version](../Scripts/Resolve-Version.ps1) fetch tags 生成元数据，不是无副作用检查。Beta 基础版本高于 latest published stable，API/权限失败不当“无 stable”。构建前分页 guard 拒同 tag 任意 draft/published Release，已有 Git tag 必须指 source_sha，不移动 tag。

十二 job 各上传精确 EXE；create-release 按 tag concurrency（不 cancel-in-progress）再 guard，staging 严格 12 名称/无缺项重复，New-ChecksumTable 算实际 SHA256。action 创建 **draft**，target_commitish=source_sha、overwrite_files=false、fail_on_unmatched_files=true；以 Release ID 回读 draft/tag/target、资产名/数量/API digest 与正文 hash 表。已有 tag 不受 target_commitish 改写。

维护者检查后手动 publish 才触发下游。当前无发布后 tag 回读 job，最终 tag commit 仍需核实。默认 token contents:write，可选 RELEASE_TOKEN 处理特定权限；YAML 引用不证明 secret 已配置。失败可能留远端部分对象，先查 Release/tag/assets，不盲重跑覆盖。app_id 改安装身份，不是普通版本字段。

New-ReleaseNotes 生成十二资产下载表、编码 URL 路径段、保 Changes；GitCode 原样复制，正文仍指 GitHub 下载。包管理完整链路见[包管理器](package-managers.md)。

## GitCode 同步

[sync-gitcode-release.yml](../.github/workflows/sync-gitcode-release.yml) 当前仅 workflow_dispatch(tag)；脚本有 release/automatic 分支不代表 YAML 自动触发。[Sync-GitCodeRelease](../Scripts/Sync-GitCodeRelease.ps1) 仅同步实际 published Release/assets，不镜像 Actions artifacts/source archives、不重生正文，需要 GH_TOKEN/GITCODE_ACCESS_TOKEN；只用 api.atomgit.com/api/v5。

拒 draft，解析 GitHub tag 实际 commit，分页等 GitCode 同名同 commit（默认至多 15 次、间隔 12 秒），不创建/移动 tag。Release 缺则 POST，有则 PATCH name/body/status（pre/latest），不改 tag/target；409 回读更新。Git 仓库 mirror 与附件同步独立。

下载核安全名/大小/可用 SHA256，精确名补缺失，重复同名拒绝。已有附件缺大小/hash 证据只能 present，不证明字节一致。取 signed URL 后 PUT 仅传返回四 header：x-obs-meta-project-id/x-obs-acl/x-obs-callback/Content-Type，不转 API token、不记 signed URL。可重试 HTTP 状态有界，每次取新 URL，五分钟无读取进展取消；普通传输异常仍可直接失败。失败先查附件是否已出现再决定 retry，回调延迟仍有限制。

最终回读元数据/名称，summary 区分 uploaded/present/verified，不等于重下载远端 bytes。无 dry-run，失败可留元数据/部分附件，先查平台再手动重跑；token 配置/网络/schema/tag mirror 与最终平台接受需独立核实。

## 验证边界

安全离线入口为 Test-Sync-GitCodeRelease.ps1 与 package-manager fixtures。Test-BetaVersionGate 是实时 API 门禁，Resolve-Version 有 fetch，不能混作离线检查。修改构建时按需 clean/增量/并行、直接 publish、Beta、十二实际 artifacts 验证；真实 UAC、SC 无 Desktop Runtime、FD 依赖、三架构设备/Installer 升级另验。文档-only 不构建全矩阵、不触发 Release/GitCode/bucket/PR；本地构建或 dry-run 均不代表平台发布。
