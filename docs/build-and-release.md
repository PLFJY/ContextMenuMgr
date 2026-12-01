# 构建、版本与 Release 自动化

本文负责源码准备、本地多目标构建、版本、GitHub Release 和 GitCode 附件同步；安装文件升级见[安装器](installer-deployment.md)，Scoop/winget 见[包管理器](package-managers.md)，ProbeHost 运行语义见[深入分析](deep-analysis-probehost.md)。

## 环境与入口

[ContextMenuMgr.slnx](../ContextMenuMgr.slnx) 包含 .NET 项目、Tests 与 native C++ ProbeHost。需要 .NET 10 SDK、Visual Studio C++ Build Tools/Windows SDK；发布 ARM64 还需 C++ ARM64 toolchain。所有 C# 项目（Frontend、Backend、Core、Contracts、TrayHost、Tests、Portable verifier 及其 fixtures）统一使用 `net10.0-windows`，不使用带 Windows SDK 版本的 TFM。Core 的 PackageManager 调用继续使用 CsWinRT Embedded 生成的局部投影；不要通过添加 Windows SDK managed projection 或独立 `WinRT.Runtime` 解决 API 缺失。原生 ProbeHost 的 Windows SDK 编译依赖与托管投影程序集是不同责任。

[.gitmodules](../.gitmodules) 当前仅有 `Installer/InnoDependencyInstaller` submodule；ProbeHost 的 nlohmann/json 是 vendored header，不是 submodule。递归初始化保证依赖安装器内容；ISCC 位于独立的 `Installer/Inno Setup 6`，不能把缺少 ISCC 一概归因到该 submodule。

```powershell
git clone --recursive https://github.com/PLFJY/ContextMenuMgr.git
# 已 clone 时，在仓库根执行：
git submodule update --init --recursive
dotnet build .\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj
```

### Windows API 投影与构建元数据

生产 Win32 API 继续由 `Microsoft.Windows.CsWin32` 生成；Core 的 PackageManager、Package/AppList 与 WinRT 异步流投影由 `Microsoft.Windows.CsWinRT` **2.3.1 Embedded Mode** 生成。Core 是唯一拥有该投影的产品程序集，生成类型、`WinRT` runtime helpers 与 ABI 仅在 Core 内部使用；Contracts、WPF ViewModel、Pipe DTO 与其它产品程序集不引用这些 WinRT 类型。最低系统要求仍为 Windows 10.0.17763.0（1809）。

`net10.0-windows` 不隐式引用完整 Windows SDK managed projection；`Directory.Build.props` 继续设置 `IncludeWindowsSDKRefFrameworkReferences=false` 作为约束，WPF 项目保留 `Microsoft.WindowsDesktop.App.WPF`。`WindowsSdkPackageVersion=10.0.28000.87` 仅固定 CsWinRT 的构建元数据版本，不指定 TFM 或部署程序集。Core 以 `Microsoft.Windows.SDK.NET.Ref` 的 metadata-only package restore 提供 `Windows.Foundation.FoundationContract.winmd` 与 `Windows.Foundation.UniversalApiContract.winmd`；该包设置 `ExcludeAssets=all`、`PrivateAssets=all`，仅将 WinMD 作为生成器输入，不引用或部署其 managed DLL。包路径由 NuGet 生成的 `PkgMicrosoft_Windows_SDK_NET_Ref` 属性解析，不依赖开发机的 Windows Kits 绝对路径。CsWinRT 仍需要系统 API 元数据；不应把“无独立运行时投影”误写成“完全不使用 Windows 元数据”。`CsWinRTProjection.props` 保留当前元数据编译所需的 293 项 include closure；新增 WinRT 用法必须从源代码和 metadata 编译错误审计闭包，不能改成整个 `Windows.*` 命名空间投影。新版元数据新增的 AppInfo、包选项及其接口/枚举只补足生成代码依赖，不新增产品的包部署调用或提高最低系统版本。

Frontend 与 Tests 均使用标准 `<PackageReference Include="CommunityToolkit.Mvvm" Version="8.4.2" />`，不再设置资产排除、包路径属性或显式 HintPath。当前无版本 Windows TFM 的 NuGet 解析自动选择 `lib/net8.0/CommunityToolkit.Mvvm.dll`，并保留 MVVM source generators；不选带 `WinRT.Runtime` AssemblyRef 的 Windows-specific assembly。Core 的 Windows API 仍由 CsWin32 或内部 CsWinRT Embedded 投影提供，不由 Toolkit 提供系统 API。

Frontend 的 Backend/TrayHost 开发复制目录和 TrayHost 输出目录同步使用 `net10.0-windows`。Core/Backend 不再设置高于该无版本 TFM 默认平台版本的 `TargetPlatformMinVersion`；产品最低系统仍为 Windows 10 1809，具体 API 的 OS 检查与原生调用边界保持不变，TFM 简化不代表支持 Windows 7。

NuGet 直接依赖采用最新稳定版本；当前 CsWin32 为 0.3.371，DependencyInjection、Drawing.Common、ServiceController、EventLog 为 11.0.0，Test SDK 为 18.12.0，VS xUnit runner 为 4.0.1。这些 11.0.0 包提供可用于当前 `net10.0-windows` 的资产，不要求把项目改为 .NET 11。xUnit 主包仍为 2.9.3；Tests 显式私有引用 `xunit.analyzers` 2.3.0，覆盖主包默认解析的旧 analyzer，支持现有 xUnit v2 测试。Toolkit、WPF-UI、CsWinRT 保持各自最新稳定版。CsWin32 上游携带的 Win32Docs/Win32Metadata/WDK 元数据包只有预发布版本，由生成器依赖约束管理，不作为产品运行时依赖。更新后应同时审计直接和传递依赖；本地审计原始输出保存在忽略的 `artifacts/nuget-*-audit*.json`，不能用一次审计结果代替未来的在线检查。

Portable 的结构化 `PortableBundleInspector` 拒绝所有 bundled managed assembly references 与 bundle entries 中的 `Microsoft.Windows.SDK.NET`、`WinRT.Runtime`，并保留其它 PE、Bundle、ProbeHost 与 PDB 检查。Installer 的 G7 Release payload 也已按程序集 AssemblyRef、`.deps.json` 和 DLL 文件清单扫描；六个 Installer 与六个 Portable 均无独立投影 DLL 或对应程序集引用。该结论来自生成的发布产物，不是仅从项目配置推断。

G7 历史验收使用官方 `Microsoft.Windows.CsWinRT` 2.3.1 Embedded Mode 和 10.0.17763.57 元数据，在 .NET 10 Windows TFM 与 .NET SDK 11.0.100 上完成 clean/parallel Release 矩阵。12 个目标的 Core 各自生成 103 个 CsWinRT 源文件（约 4.06 MB）；当时 metadata 驱动的 include closure 为 273 项。同一 Core 还在 .NET SDK 10.0.303 下 clean build 成功，生成 103 个文件，0 warning、0 error。Metadata-only `Microsoft.Windows.SDK.NET.Ref` 只供生成器读取 WinMD，不进入运行时资产。Release AssemblyRef 扫描覆盖六个 Installer payload，共 7,110 项托管引用；55 个 native DLL 按预期跳过，禁用投影引用为 0；六份 Installer `.deps.json` 和文件清单也为 0。六个 Portable structured inventory 的 bundle entry 与所有 managed AssemblyRef 禁用项均为 0。各目标生成源统计在 `artifacts/g7-verification/g7-generated-projection-inventory.csv`，严格复核在 `g7-portable-strict-recheck.csv`，SDK 10 记录在 `sdk10/`；依赖对比在 `g7-dependency-comparison.csv`，完整 JSON/CSV、构建日志和基线产物都保存在忽略目录 `artifacts/g7-verification/`。

G7 feasibility build 在生成的 CsWinRT 文件中记录了 774 条 nullable/interop compiler diagnostics，代码为 CS0618、CS8600、CS8601、CS8602、CS8603、CS8604、CS8605、CS8610、CS8615、CS8618、CS8619、CS8622、CS8625、CS8629、CS8714、CS8765、CS8767、CS8769、CS9191。`Directory.Build.targets` 仅对 Core 的 CsWinRT generated-file directory 添加这些已观察到的 pragma；不修改用户代码，也不作用于其它项目。升级 generator 或 WinMD 后要重新 clean build 并复核生成器诊断集合。

当前 10.0.28000.87 元数据还为生成的 `IQueryOptionsAdditionalSearchSources` 标注 Experimental，触发 CS8305；该项同样仅在 Core 生成目录抑制，手写代码不放宽。注入 pragma 前替换已有生成头，防止元数据或诊断集合更新时叠加旧头。当前投影生成 102 个源文件（约 4.60 MB），完整 Service 测试为 602 通过、4 个环境条件跳过、0 失败；这不替代更新后 Portable/Installer 的发布矩阵或 Windows 1809/UI 集成验收。

在 x64 Installer SC payload 中，G6→G7 托管 DLL 总字节从 173,704,960 降至 150,603,920；SDK projection 的 23,646,008-byte DLL 与 `WinRT.Runtime.dll` 的 598,840 bytes 被移除。Core 从 1,043,456 增至 2,249,216 bytes（+1,205,760）；使用 `CommunityToolkit.Mvvm` 8.4.2 的通用 `net8.0` assembly 后，该 DLL 从 184,136 降至 146,760 bytes。x64 SC Portable 中旧 projection DLL 合计 24,244,848 uncompressed bytes，实际压缩 bundle contribution 为 6,084,144 bytes；嵌入式 Core 增量的压缩贡献为 360,275 bytes，因此该 EXE 的净缩减是 5,752,623 bytes，而不是把未压缩 DLL 总量当作等值节省。各 RID/模式的 bundle 明细见 `artifacts/g7-verification/g7-portable-bundle-comparison.csv`，Installer 托管 payload 明细见 `artifacts/g7-verification/g7-installer-payload-comparison.csv`。

受控 Windows x64 运行检查用相同当前用户 SID 和 .NET 10.0.15 runtime，G6/G7 `FindForUser` 各执行五次：G6 首次/中位数为 1,982.0/1,660.7 ms，G7 为 1,808.1/1,619.7 ms；两者均返回 36 项声明、21 个包，完整序列化 JSON 的 SHA-256 相同。G7 的 Sticky Notes display lookup 首次/热调用中位数为 60.2/6.1 ms，logo bytes retrieval 为 261.2/25.9 ms，并实际得到 1,835 bytes。STA 上的 WPF `BitmapImage` decode 成功，结果为 150×150 Bgra32。G7 discovery harness managed heap 为枚举前/后 55,048/240,320 bytes，枚举后 process working set 为 75,411,456 bytes；G6 reflection harness 的对应观测值为 625,016/83,640,320 bytes，但两个 harness 的加载/反射方式不同，内存数据不作直接差值结论。冷/热 WPF 主窗体启动及图标实际显示/渲染未覆盖；当前测试 token 为 medium integrity，主窗体 manifest 要求管理员权限，本轮未直接启动 UI，留给交互式人工验收。Windows 10 1809 设备验证仍需在相应设备执行。性能原始数据见 `artifacts/g7-verification/g7-runtime-performance.csv`、`g7-package-presentation-performance.json` 与 `g7-package-logo-decode.json`。

| 入口 | 职责 |
| --- | --- |
| [build.ps1](../build.ps1)、[build-release.bat](../build-release.bat)、[build-beta.bat](../build-beta.bat) | 默认 3 RID × Installer/Portable × SC/FD，共 12 个独立目标；MaxParallel 默认 3 |
| [Build-Target.ps1](../Scripts/Build-Target.ps1) | 单目标/CI，显式 Kind/Configuration/Platform/DistributionMode |
| [Build.Common.psm1](../Scripts/Build.Common.psm1) | MSBuild 属性求值、restore/publish、隔离输出、native/ISCC、bundle 检查与 Installer inventory |
| [Frontend csproj](../ContextMenuMgr.Frontend/ContextMenuMgr.Frontend.csproj) | 普通 build 的 Backend/TrayHost 复制和 native helper 构建/验证 |
| [NuGet.Config](../NuGet.Config) | restore 源配置 |

ISCC 解析函数为 `Resolve-IsccPath`：先仓库内，再 Program Files/PATH。当前没有 build.bat。本地脚本会生成/清理指定 build workspace，文档示例不是外部发布授权。

## 版本

唯一手改来源是 [Directory.Build.props](../Directory.Build.props) 的 AppVersion。FileVersion 为 `<AppVersion>.0`，AssemblyVersion 固定 1.0.0.0；InformationalVersion 普通为 AppVersion，Beta 追加 `-Beta`，不由每个 csproj 独立维护。脚本 `Get-FrontendVersion` 通过 dotnet msbuild 求值 InformationalVersion，空时才 FileVersion；`Get-BuildVersion` 为 Debug/Beta 再追加 `+<short SHA>`。

[Resolve-Version.ps1](../Scripts/Resolve-Version.ps1) 生成 tag/name/prerelease/previous_tag/should_create_release；Release tag `v<version>`、名称 `<tag>-Release`，Beta prerelease=true，Debug 构建但不创建 Release。脚本会 fetch tags，不应作为无副作用验证命令。Beta 基础版本必须高于最新已发布 Stable，门禁查询/API 风险见[包管理器](package-managers.md#渠道与版本)。

## 本地构建与发布布局

```powershell
.\Scripts\Build-Target.ps1 -Kind installer -Configuration Release -Platform win-x64 -DistributionMode self-contained
.\Scripts\Build-Target.ps1 -Kind portable -Configuration Release -Platform win-x64 -DistributionMode self-contained
.\Scripts\Build-Target.ps1 -Kind portable -Configuration Release -Platform win-arm64 -DistributionMode framework-dependent
```

`portable` 只接受显式 `win-x86`、`win-x64`、`win-arm64`，拒绝 AnyCPU。它仅发布 Frontend + Core + Contracts 为 SDK 单文件 EXE，并在干净目录验证 PE machine、管理员 manifest、版本、Bundle 内容及 ProbeHost/许可资源后复制到带 RID 与 SC/FD 标签的 Release 文件名。SC 包含目标架构 .NET runtime；FD 依赖该架构的 Desktop Runtime。两者都为 RID-specific，不能用 AnyCPU 文件名或仿真替代。Installer 仍由前端、Backend、TrayHost、ProbeHost 与 Inno Setup 生成；其 SC/FD 文件名、AppId、服务和升级设置不变。Installer 目标不再生成 Portable ZIP。

Installer restore/publish .NET Frontend、Backend、TrayHost；Portable 只 restore/publish Frontend 项目及其 Core/Contracts 引用；native ProbeHost 由 csproj 在 Portable 的 WPF build 前构建，Installer 的 ProbeHost 仍由 MSBuild vcxproj 构建。目标使用 RID/mode 专属 artifacts、publish、native intermediate 路径，使 restore/publish 的属性保持一致。`build.ps1` 对 publish-runs 隔离、精确收齐所选目标文件并收集 dist/artifacts.txt；默认完整任务集为 12 个独立文件。目标失败停止调度并从 generic list `.ToArray()` 快照停止剩余进程。不要把 PowerShell 5.1 的 `@($genericList)` 当安全等价实现。

G7 clean Release 执行 `.\build.ps1 -Configuration Release -MaxParallel 3`，12/12 目标成功，所有 C#/analyzer 目标日志均为 0 warning、0 error，native 构建汇总也为 0 warning、0 error。下表比较 G6 与 G7 在 1.8.1 版本号下构建的十二个本地 Release EXE；SHA-256 对应 G7 测量样本。G6 和 G7 的完整双侧 hashes、字节数见 `artifacts/g7-verification/g7-release-comparison.csv`。总计 G7 EXE 减少 106,860,504 bytes。

| 分发 | RID | G6 bytes | G7 bytes | 减少 | 减少 % | G7 SHA-256 |
| --- | --- | ---: | ---: | ---: | ---: | --- |
| Portable FD | arm64 | 37,047,787 | 13,918,754 | 23,129,033 | 62.43% | `c129caf59f81954edee17b3b51660398e20a7d0e9f24b8b9cd0fc51f6980dc2c` |
| Installer FD | arm64 | 10,213,456 | 6,858,435 | 3,355,021 | 32.85% | `8aef60489558982acaefb855baa3d96dd766f0b0499ecf2d46fbee18979d2dca` |
| Portable SC | arm64 | 69,410,698 | 63,658,095 | 5,752,603 | 8.29% | `e73610b9255cdc29f6bb6cf1d3d0a80c2d2ea56579efc51458a996b590e80b0c` |
| Installer SC | arm64 | 47,790,349 | 44,428,085 | 3,362,264 | 7.04% | `608a37c616e3b0071aa3fd1a76536f615832df96e27c766cdbeb4c067d4643e4` |
| Portable FD | x64 | 36,503,015 | 13,369,374 | 23,133,641 | 63.37% | `be7fb5016df117c7af39443bafb3c77c4cdd640050ecb97e77e0e62ba1a8dd24` |
| Installer FD | x64 | 10,077,403 | 6,709,898 | 3,367,505 | 33.42% | `876fab04fb1398afd549c296ed2973515d54f3205f3264e02ef235f57e0208df` |
| Portable SC | x64 | 73,023,201 | 67,270,578 | 5,752,623 | 7.88% | `68995688bea17990d9e50e69f57e304f92473ad5b5321b225f8caedafeffca1a` |
| Installer SC | x64 | 53,099,540 | 49,720,496 | 3,379,044 | 6.36% | `2c0f5eb998d48fdd462a80351bcb9959e89421e7a197264fd4acb1eb3e7ecfc5` |
| Portable FD | x86 | 35,913,191 | 12,783,646 | 23,129,545 | 64.40% | `d5b71149424e930a77aa25effffb231966c50bae7b05a13f82e437f0b3d8c0bd` |
| Installer FD | x86 | 9,887,945 | 6,512,500 | 3,375,445 | 34.14% | `8001ea1b9bd07496efe6519b7fbbbab64abcac3fbe5cbfcd1fa050936c4cac22` |
| Portable SC | x86 | 68,232,293 | 62,480,193 | 5,752,100 | 8.43% | `61844d7f5e74fb55a7f65db78a8b3c7fe150e54c89d61287f1c73d07c6d5a8c5` |
| Installer SC | x86 | 48,924,855 | 45,553,175 | 3,371,680 | 6.89% | `27907bb377a5562346ce41b0e89558d63cb7a4050666aa63958cee8e1b6dc8f7` |

G7 的代表性 Beta x64 Portable SC 和 Installer FD 均成功生成；普通 `dotnet publish` x64 Portable SC/FD 在未传 `ArtifactsPath` 或 `ArtifactsPivots` 覆盖时也成功，两个 EXE 均通过同一 structured bundle verifier。相关输出、inventory 与日志均在 `artifacts/g7-verification/beta/` 和 `artifacts/g7-verification/direct-x64/`。这只是本地构建验收，没有发布 Release 或执行远端写入。

Installer 的 Frontend 与 Service 各自在 deps 中声明 Core，共用安装目录中的一份 `ContextMenuMgr.Core.dll`。TrayHost 的应用项目依赖为 Contracts。`Resources/GuidInfosDic.ini` 由 Core 提供，部署路径相对于应用目录。Inno 将 Core 作为应用文件复制，并在关键应用文件清单中核对其 SHA-256。

### 发布文件筛选

Installer 目标为每个 RID/mode 创建干净发布目录，依次发布 Frontend、Backend、TrayHost 并暂存 ProbeHost；Portable 目标只发布 In-process Frontend 与 Core/Contracts 引用，并把 ProbeHost 作为嵌入资源。两个目标都由根目录 [Directory.Build.targets](../Directory.Build.targets) 在 bundle/复制前筛选项目卫星元数据和发布文件。

- `SatelliteResourceLanguages` 在 NuGet 资产解析时保留中性资源以及 `en`、`en-US`、`zh`、`zh-CN`、`zh-TW`、`zh-Hans`、`zh-Hant`。该属性也传给普通开发 build 的 SDK 资产解析，影响取决于实际资产。共享目标在 publish 的 `ComputeIntermediateSatelliteAssemblies` 之后过滤项目生成的非允许 culture 项。`ComputeResolvedFilesToPublishList` 后还有一次解析资产过滤，覆盖包和其它 resolved items。规则按 `.resources.dll` 项和 culture 元数据识别。
- `CopyOutputSymbolsToPublishDirectory=false` 不复制托管项目自己的 PDB，`ResolvedFileToPublish` 过滤还排除传递资产中的独立 PDB 和非允许项目 satellite。`IncludeSymbolsInSingleFile=false` 禁止 SDK 将独立符号文件纳入 bundle。筛选先于 publish deps、bundle 和复制，普通 build 仍生成符号。G6 的 Windows-specific `CommunityToolkit.Mvvm.dll` 与 standalone `WinRT.Runtime.dll` 带有内嵌 Portable PDB；G7 移除了后者并切到通用 Toolkit assembly。通用 Toolkit assembly 仍有 `EmbeddedPortablePdb`，发布过滤保持它的原始 DLL 字节。 [G0 实测](portable-refactoring-baseline.md#g-1-发布资产与分发基线)
- ProbeHost 发布阶段只暂存目标架构的 EXE 和 `ThirdPartyNotices/nlohmann-json-LICENSE.MIT`；其原生 PDB 不复制到发布布局。发布校验只报告意外 `.pdb` 或不允许的 culture satellite，不再删除文件。
- 发布脚本每目标从空目录开始，避免增量或并行运行遗留文件污染资产。发布筛选不改写保留载荷的字节。
- `PublishReferencesDocumentationFiles=false` 阻止显式程序集引用附带的 XML API 文档进入发布目录（例如通用 `CommunityToolkit.Mvvm` 引用的同名 XML）；不按 `.xml` 扩展名删除运行时内容，也不改变普通开发 build 的文档复制。Portable 仍严格要求发布目录只有目标 EXE，校验失败不会通过删除额外文件来放行。校验子进程通过共享 `Invoke-External` 输出 stdout/stderr，使具体失败原因进入目标 transcript；结构化 JSON 仍保存到 inventory 文件。

### ProbeHost 架构与许可

| 目标 | 携带 native PE |
| --- | --- |
| win-x86 | x86 |
| win-x64 | x64、x86 |
| win-arm64 | arm64、x64、x86 |
| Portable win-x86 | x86 |
| Portable win-x64 | x86、x64 |
| Portable win-arm64 | x86、x64、arm64 |

普通 Debug 默认 NativeProbeHostPlatforms=Win32,x64；Release/Beta 默认加 ARM64。Debug 需要三架构时可配置项目属性 NativeProbeHostPlatforms 为 Win32,x64,ARM64，并安装对应 toolchain。下列命令只强制重建当前配置的架构集合：

```powershell
dotnet build .\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj -p:ForceRebuildNativeProbeHost=true
```

[Build-NativeProbeHostArtifacts.ps1](../Scripts/Build-NativeProbeHostArtifacts.ps1) 兼容 Windows PowerShell 5.1，单进程解析 MSBuild 一次，按 label 检查 vcxproj/cpp/h/json.hpp 时间戳增量构建；csproj target 全部最新时直接跳过 PowerShell。clean/rebuild 清 native 输出。OutDir/IntDir 按目标和 x86/x64/arm64 隔离，普通本地在 `artifacts/probehost-native/<Configuration>`，发布在各目标 workspace。

MSBuild 前检查对应 cl.exe；外部进程环境规范化 Path/PATH，避免 C++ ToolTask 重复 key。不能假设 5.1 有 ProcessStartInfo.ArgumentList；共享实现含旧运行时参数路径。每 label 构建后检查 PE Machine（x86 0x014C、x64 0x8664、arm64 0xAA64），随后 [Verify-ProbeHostArchitecture.ps1](../Scripts/Verify-ProbeHostArchitecture.ps1) 验证整体。

runtime 只复制 `ProbeHost/<arch>/ContextMenuMgr.ProbeHost.exe`，无 managed DLL/deps/runtimeconfig/Contracts 依赖；`ThirdPartyNotices/nlohmann-json-LICENSE.MIT` 必须发布。json.hpp 编译进 EXE；WIC/windowscodecs.lib 编码 PNG，不另分发图片库。

## G3 单文件 Portable 验证

G3 引入官方 SDK 单文件属性 `BackendHostingMode=InProcess` 与 `PortableSingleFile=true`；G5 已将其接入独立的 `Build-Target.ps1` Portable 目标和十二目标矩阵。`PortableSingleFile` 仅接受 `true/false`，开启时必须为 InProcess；单文件 publish 必须明确传 Windows RID（x86/x64/arm64），SDK 根据当前主机推断的 RID 不算显式输入。应用专属发布属性只在 Frontend 项目生效；Core/Contracts 仍作为正常程序集参与官方 SDK bundler。隔离路径将 Frontend 按 Configuration/RID/SelfContained 划分，普通 InProcess 和 Service 输出保持各自布局。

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

官方 apphost 可能在 managed startup 之前把 native bundle 内容展开到 `%TEMP%\\.net`，也可由进程启动前设置的 `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 更换根目录。G3 不改全局环境变量；启动后的 managed 设置不能改变已经发生的 native extraction。提权帐户的 temp 路径 ACL、所有权和不同权限用户的可写性属于独立部署边界；G6 的源码核对与实测结果见下文。不要把可被较低权限用户写入的共享路径设为该 native cache。

G6 对照了 [Microsoft 单文件部署说明](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)与当前目标 .NET 10.0.15 runtime 的 [extractor.cpp](https://raw.githubusercontent.com/dotnet/runtime/v10.0.15/src/native/corehost/bundle/extractor.cpp)、[dir_utils.cpp](https://raw.githubusercontent.com/dotnet/runtime/v10.0.15/src/native/corehost/bundle/dir_utils.cpp)、[pal.windows.cpp](https://raw.githubusercontent.com/dotnet/runtime/v10.0.15/src/native/corehost/hostmisc/pal.windows.cpp) 和 [pal.h](https://raw.githubusercontent.com/dotnet/runtime/v10.0.15/src/native/corehost/hostmisc/pal.h)。实现从 `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 或 Windows temp 的 `.net` 开始，最终目录为 `<base>/<实际 EXE 文件名去扩展名>/<bundle id>`；先在进程 ID 子目录中提取，再 rename 到稳定缓存。复用时只检查 manifest 中应提取文件是否存在，缺失文件会重提取，但该路径不对已有文件比较 bundle hash。`dir_utils.cpp` 的目录权限参数 `0700` 在 Windows PAL 中被忽略，Windows 侧调用 `CreateDirectoryW(path, NULL)` 并使用默认安全描述符；PAL 注释称 Windows temp 已是 user-private。源码没有为高完整性 Portable 设置独立 DACL，因此不能据源码认定 medium token 无写权限；ACL 继承、完整性标签、reparse point 和同/跨账户有效访问仍须在启用 UAC 的隔离 Windows 环境实测。这是源码行为说明；Windows 实测结果见下文。

G6 后续实际 Windows 检查确认：最终 x64 SC（SHA-256 `EA745234755BF46C00F98656FFF2CDFC99FC475B3E2428BA8E2373A6A08CBBC4`）从已提升 PowerShell 启动、显式指定专用弱 ACL `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 时，提取目录继承 Users Modify，Medium token 可创建并删除无害文本（`MEDIUM_TOKEN_WRITE=ALLOWED`）。该目录实际包含 WPF 的五个 native DLL：`D3DCompiler_47_cor3.dll`、`PenImc_cor3.dll`、`PresentationNative_cor3.dll`、`vcruntime140_cor3.dll`、`wpfgfx_cor3.dll`；不应仅凭找不到 `coreclr.dll` 判定没有提取。此场景的低权限可写缓存已实测确认，本轮保留该部署边界；维护者已确认完整清单中具备条件的项目实测正常，缺少环境的项目记录为未执行，并据此授权工程收尾。没有修改 native loader，也没有把当前行为写成已修复。观察见忽略目录 `artifacts/g6-verification/manual-final-x64/acceptance-observations.md`。

G3 首次受限环境的 SDK 10.0.303 实际 bundle 清单、资源 hash、发布日志、TRX 和 PE 输入验证保存在忽略目录 `artifacts/g3-verification/`。x86/x64/arm64 的 SC/FD 六组合均已由当前源 clean publish 成功；为适配本机只安装的 10.0.15 apphost pack，验证命令显式使用 `AppHostPackVersion=10.0.15`、`EnableAppHostPackDownload=false`、`UseAppHostFromAssetsFile=false` 和该 pack 的 `AppHostSourcePath`，每种组合使用独立 `ArtifactsPath`。NuGet.org 不可达时，缓存回退到 ILLink.Tasks 10.0.15。每个发布目录均恰含一个 EXE；所有 PE machine、管理员 manifest、bundle v6 内容及 ProbeHost 架构/哈希均已检查。Beta x64 FD 也 clean publish 成功。解除工具沙箱后，正常还原并调用 native target 的六个 Release 组合也均通过 bundle 检查，七个旧分发目标重编译后的文件路径仍与 G2 相同。精确大小、哈希、测试与 Windows 启动验收见[Portable 基线 G3](portable-refactoring-baseline.md#G3-单文件-portable)。

G4 的 In-process 验证 EXE 为 `ContextMenuManagerPlus.Portable.exe`。这是默认输出名，不是运行时身份；Portable 可以任意重命名。服务端停止前端时用预期部署 image path 与 SessionId 核验，不会只凭同名终止其它目录的 EXE。旧 Service 二进制不能回溯修复；若它按旧名称终止了重命名 Portable，用户可在该 Service 停止后重新启动 Portable。

G4 在服务暂停范围修订前重跑六个 G3 单文件 SC/FD × x86/x64/arm64 发布组合和七个既有 `Build-Target.ps1` Release 目标。单文件复核重新验证了单 EXE、PE machine 与 RID、`requireAdministrator` 和 `uiAccess=false` manifest；旧矩阵生成六个 Installer Setup、三个 SC Portable ZIP 和一个 AnyCPU FD Portable ZIP。证据及大小清单位于忽略目录 `artifacts/g4-verification/`，基线报告记录了完整命令、产物路径和限制。arm64 FD 旧目标首次在较深验证目录编译 native ProbeHost 时遇到 MSVC `PathTooLongException`；将输出根缩短后重试成功。不要通过手动 `ArtifactsPath`/`ArtifactsPivots` 覆盖掩盖正常目标行为，也不要把文件布局验证描述为 WPF/ProbeHost/UAC 端到端通过。

服务暂停范围修订后，再执行六个 In-process 单文件组合。该段为 G4 历史证据；当前发布/验证状态见下方 G5 记录。维护者曾启动最新 G4 x64 SC EXE 并报告 SpecialMenu 与 Win11 普通管理控件正常，没有提交菜单注册表更改。完整 SCM 启停、真实菜单写入/读回和其余 Windows 集成场景仍按[Portable 基线 G4](portable-refactoring-baseline.md#g4-服务暂停与遗留-data)分别核对。验证目录中的 app-local Data 不是 clean 发布输入。

## G5 发布矩阵

公开分发只包含 6 个 Inno Setup Installer 和 6 个 RID-specific 单文件 Portable EXE。Portable 文件名为 `ContextMenuMgrPlus-<assetVersion>-<arch>-<distribution>-portable.exe`；Installer 保留 `ContextMenuMgrPlus-<assetVersion>-<arch>-<distribution>-Setup.exe`。架构标签为 x86/x64/arm64，模式为 self-contained/framework-dependent。build.ps1 和 manual-release workflow 都按精确名称集合核验，不收集旧 ZIP、Data、报告或其它临时文件。

[Verify-PortableSingleFileArtifact.ps1](../Scripts/Verify-PortableSingleFileArtifact.ps1) 以 [PortableArtifactVerifier](../Scripts/PortableArtifactVerifier/PortableBundleInspector.cs) 的结构化 inventory 为唯一 bundle 清单；PowerShell wrapper 保留 RT_MANIFEST 的 `requireAdministrator` / `uiAccess=false` 核验。完整检查包括 entry 路径、范围和类型、独立符号、宿主/持久数据/报告 payload、satellite、产品程序集 PE debug directory、SC/FD runtime 差异、资源清单、ProbeHost 真实字节/PE machine/SHA-256/native 输入 hash，以及版本化 Release EXE 与 publish EXE 的字节相同。第三方程序集 EmbeddedPortablePdb 若与上游输入一致则保留原字节；常规开发 PDB 生成策略仍由 G-1 MSBuild 配置负责。Wrapper 不再恢复或调用 ILSpy，也不在 PowerShell 中维护第二份 bundle 条目解析；pinned ILSpy 工具清单已删除。bundle inventory 和日志留在忽略的 `artifacts/` 或 `build/publish-runs/`，不放进 `build/dist`。

`Ensure-PortableArtifactVerifierBuilt` 在共享输出目录使用跨进程文件锁，并在锁内根据 SDK 版本、verifier 源文件/项目及仓库级导入构建文件的 SHA-256 指纹判断是否可复用；缺少 DLL/deps/runtimeconfig、构建失败或输入指纹变化时不写成功标记。完整矩阵在启动并行目标前先确保 verifier；独立 `Build-Target.ps1` 调用同一受锁检查，防止不同 PowerShell 进程同时覆盖共享工具输出。

```powershell
.\build.ps1 -Configuration Release -MaxParallel 3
.\build.ps1 -Configuration Beta -MaxParallel 3
```

本机使用 .NET SDK 10.0.303、Visual Studio/MSBuild 18 和 Inno Setup 6.7.3。完整 Release 构建使用：

```powershell
$env:INNO_SETUP_COMPILER = '<path to ISCC.exe>'
.\build.ps1 -Configuration Release -MaxParallel 3
```

12 个独立目标全部成功；Release 是 clean 输出，最大并发为 3。六个 Installer 均通过 Inno 编译和现有运行时清单校验；G5 当时对六个 Portable 检查了单 EXE、PE/RID、版本、管理员 manifest、ILSpy bundle 识别、Core/Contracts、静态资源、许可和 ProbeHost 资源名称。G5 的 managed-entry 检查没有枚举整个 bundle，因此它不能证明无独立 PDB/其它 forbidden payload，也不能确认 ProbeHost 实际字节；这些属性由下述 G5.1 的结构化完整清单复核补足。最终十二个文件的 bytes/SHA-256 清单为忽略证据 `artifacts/g5-verification/release-artifact-inventory.json`，六个 Portable bundle 清单为 `artifacts/g5-verification/portable-bundle-inventory.jsonl`。完整构建日志在 `build/logs/`，不纳入提交。第一次执行因本机提取的 Inno 验证目录缺少 Chinese language files 而中止；补齐上游语言文件后 clean 重跑 12/12 通过，仓库安装配置没有因此改变。

代表性 Beta x64 SC 目标成功生成 `ContextMenuMgrPlus-1.8.1-Beta+9d16321-x64-self-contained-Setup.exe` 和 `ContextMenuMgrPlus-1.8.1-Beta+9d16321-x64-self-contained-portable.exe`，验证版本标签直接来自当前 Beta 元数据与提交。重复 x64 FD Portable 构建的文件长度均为 36,507,111 字节且 bundle 检查通过，但两次 SHA-256 不同（`e28673e30e18d3cbf5203842565431ff95a045df3bdc795841b0dc73d9baefc4`、`27daf45c0ca366b9925ffc0704b393fb537e5b5d235af562615bc9ff7d4bf664`）；因此记录了产物尺寸/布局一致与二进制非确定性，原因尚未确定。普通无路径覆盖 `dotnet publish .\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj -c Debug -r win-x64 --self-contained false -o <output>` 成功，0 warning、0 error，并产出 Service、TrayHost、Core/Contracts 与各自 runtime 文件。完整 Release 矩阵出现 432 条现有编译/analyzer warning（CsWinRT1032、MVVMTK0045、CS0219、CS0414），0 error。

完整 Service 测试为 571 通过、4 跳过、0 失败；InProcess 为 532 通过、4 跳过、90 失败。与 G4 保存的 TRX 按失败 test identity 比对后，仍是同一组 90 个已知 InProcess 失败，没有新增或消失；TRX 与差异清单在 `artifacts/g5-verification/tests/`。包管理器脚本 fixture、Stable/Beta winget manifest 的本机 `winget validate` 和 GitCode 同步 fixture 均通过；未触发 Release workflow 或任何远端写入。

G5.1 对 G5 的清单与 PDB 结论作了精确限定：原 G5 的 ILSpy managed-entry 检查没有独立枚举整个 bundle，也没有通过有效的 `.pdb` 搜索证明不存在独立符号；G5 的成功日志不能替代 G5.1 的完整清单检查。新 verifier 使用实际 runtime bundle manifest，解压读取托管程序集后区分 CodeView 等调试目录与 EmbeddedPortablePdb，并将每个 entry、ProbeHost 资源及来源/最终 EXE hash 写入结构化 inventory。当前 G5.1 运行证据和未验证场景见本页后续更新及 `artifacts/g5.1-verification/`。

G5.1 当前代码已在 `build.ps1` 并行矩阵开始前构建 [PortableArtifactVerifier](../Scripts/PortableArtifactVerifier/PortableBundleInspector.cs)，独立 `Build-Target.ps1` 也会检查 verifier 是否需要重建。Portable 文件先复制到版本化资产路径，再由 verifier 比较 byte length 与 SHA-256；每次目标构建先清除其旧 inventory，结构化清单保存在 publish root 而不进入 `build/dist`。G5.1 的完整矩阵、直接 WPF SC/FD 发布、六个实际清单、Beta 样本和失败注入结果在忽略证据 `artifacts/g5.1-verification/`。测试/人工验收结果与 G6 未完成项以[Portable 基线 G5.1](portable-refactoring-baseline.md#g51-分发验证加固)为准。

隔离 Scoop root 的实际安装/升级验证使用真实 Scoop CLI、本机新 x64 SC EXE 和 G4 目录中重建的旧 ZIP：旧包安装、ZIP→EXE 升级、后续 EXE→EXE 升级、SHA 校验、`current`/`Data` junction、快捷方式目标及合成设置/状态/备份持久化均已验证。该旧 ZIP 不是已发布二进制；固定已发布 v1.8.1 ZIP 下载在本机 `curl.exe` 因 Schannel TLS 握手失败（exit 35）被阻断，故官方 ZIP→EXE 真实升级仍列入 G6。当前 x64 SC 任意文件名启动成功，主窗口可响应，应用旁 `Data` 和 x86/x64 ProbeHost 已提取；没有执行菜单写入。没有执行真实 Installer 安装/升级、SC 无 .NET Runtime 启动或 elevated native extraction ACL 检查。

G6 仍须完成真实发布 ZIP 的 Scoop 升级、SC 提权提取目录 ACL 安全验收、SC 无预装 Desktop Runtime 启动、实际菜单 mutation/read-back/restore、跨账户 UAC、HKCR Classes 物理优先级、Explorer restart、额外第三方 COM、真实 Installer 安装/升级与无旧 Service 的 fresh startup。不得把本地重建 ZIP 的 Scoop 流程、bundle 检查或构建结果当作这些验收的替代。

## GitHub Release

[manual-release.yml](../.github/workflows/manual-release.yml) 只有 workflow_dispatch，输入 configuration、app_id、可选 7–40 hex commit_sha。

1. resolve-metadata 先 checkout main（完整历史），空 SHA 固定该次 main HEAD；指定 SHA 必须唯一解析且为 main 祖先，再 checkout source_sha。之后脚本、版本、release notes 与全部 build job 都取所选提交，不随 main 继续前进。
2. Resolve-Version、仅 Beta 的版本门禁、早期目的检查：分页列出 releases（含 draft），同 tag 已存在 Release 一律失败；已有 Git tag 必须解析到 source_sha，不移动 tag。
3. 十二目标矩阵：每 RID 有 Installer SC/FD 与 Portable SC/FD；每个 job 只上传其精确预期 EXE。最终 staging 对版本、架构、SC/FD、Installer/Portable 文件名逐项核验，严格接受 12 文件。
4. create-release 按 tag concurrency 串行且不 cancel-in-progress，再查目的；下载各 artifact/正文、精确 flatten 十二 EXE、New-ChecksumTable 计算 SHA256 附正文。
5. softprops/action-gh-release 创建 **draft**，target_commitish=source_sha，overwrite_files=false、fail_on_unmatched_files=true。以 Release ID 回读 draft/tag/target、资产数量/精确名称、API digest 和正文 hash 表。
6. 维护者检查并手动 publish；此时才有包管理器 release.published 下游。draft 阶段 Git tag 未必已创建；当前 YAML 没有发布后 tag 回读 job，最终 tag commit 仍需维护者核验。

[New-ReleaseNotes](../Scripts/New-ReleaseNotes.ps1) 使用当前仓库、tag 和版本生成 x64、ARM64、x86 的安装版/便携版及 FD/SC 下载表，并保留 Changes；链接指向 GitHub Release 资产，tag 和文件名按 URL 路径段编码。GitCode 同步原样复制正文，因此这些链接仍指向 GitHub。[New-ChecksumTable](../Scripts/New-ChecksumTable.ps1) 追加 SHA256 表。不要由 target_commitish 单独推断已有 tag 指向：GitHub 对已有 tag 忽略它。重复 draft/published/immutable Release 都不重写；无 Release 的同提交现存 tag 可继续。早期 guard、最终 guard、job concurrency 是当前防护，API/上传部分失败仍可能留远端对象，须查状态后决定恢复，不声称失败无副作用。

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
