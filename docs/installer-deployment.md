# Inno 部署、升级与恢复

## 所有权

入口：[build_Installer.iss](../Installer/build_Installer.iss)、[UpgradeDeployment.iss](../Installer/UpgradeDeployment.iss)、[Build.Common.psm1](../Scripts/Build.Common.psm1) 的 Write-InstallerRuntimeInventory/Invoke-InstallerBuildTarget。本文负责文件部署与升级，SCM 安装修复归[生命周期](runtime-lifecycle.md)，资产命名归[构建发布](build-and-release.md)。Portable 单文件不通过 Inno 部署。

ISCC 输入 Version/AppId/publish/output/MyDistributionMode/MyArchitecture/MyUseDotNetDependencyInstaller；仅 self-contained/framework-dependent，FD 开 .NET dependency installer，SC 关，不匹配编译失败。安装包 x86/x64/arm64×SC/FD 六份，外层 Inno PE 不代表内部 payload 架构；须核实际应用/helper。

Stable/Beta 共用产品 AppId、目录及固定 Service，不支持并排安装。packageKind 决定运行时数据根，distribution mode 决定 runtime 文件归属，两者不可混用。不改变 AppId 修复手拼 uninstall key，也不在用户配置目录放部署标识。

## 部署记录

`{app}/ContextMenuMgr.deployment.ini` 由普通 Inno INI entries 保存：Deployment 下 AppId、DistributionMode、Architecture、InstallPath、RuntimeFiles（`name|SHA256;...`）、RuntimeFilesSHA256、Complete。记录绑定实际路径/架构与当前编译 AppId，不依赖 HKLM/HKCU 卸载键、unins 文件存在性或目录位于哪一用户 profile。

改文件前 Complete=0；payload、关键应用/runtime hashes、原运行服务恢复和记录读回完成后才 1。卸载只在 AppId/架构/路径仍属当前安装时删除记录，不拆字段误删另一个安装。路径限制本地非卷根、非 Windows/Program Files 根、无 reparse 祖先；检测 Portable 包要求独立目录、保 Data。

| 已有安装 | 行为 |
| --- | --- |
| 同模式、FD→SC、全新安装 | 正常替换，不额外清理旧 runtime |
| 已验证同 AppId/路径/架构、Complete=1 的 SC→FD | 按已记录 runtime inventory 清理 |
| 无记录、字段/模式/清单/hash 无效、不同归属/架构、未完成 | Unknown，清空清理名单并 /LOG 原因，保守覆盖安装，不猜删文件 |

Unknown→FD 可能保留 app-local runtime，不能称已完成转换；确需消除残留可先同架构 SC 覆盖建立可信记录再转，不强制先卸载。维护决定：无记录旧安装兼容保留到明确停止支持该格式，不能捏造最低版本/退休时间。

## runtime inventory

Write-InstallerRuntimeInventory 从最终 frontend deps 的明确 `runtimepack.Microsoft.NETCore.App.Runtime.<RID>` / `runtimepack.Microsoft.WindowsDesktop.App.Runtime.<RID>` runtime/native assets 提取实际发布文件 SHA256。只接受顶层 DLL/createdump.exe，布局变化先失败审查，不扩大递归清理范围；FD 输入出现该 runtime pack 则构建失败，不删 publish 文件放行。

应用/Core、第三方库、投影、culture 子目录/未知目录不纳入。Core 是内部 WinRT 投影所有者；覆盖升级仍可能留下旧 Microsoft.Windows.SDK.NET.dll/WinRT.Runtime.dll，它们未列入旧 runtime 清单，当前安装器不做通用包 reconciliation，不能称都已清除。inventory 编译输入在 publish 外，不进入 payload。

## 升级顺序与故障

UpgradeDeployment 仅查询/停止/恢复当前及已知旧名、且 Service EXE 属目标目录的服务；其它路径只记日志保留。Stopped/Missing 不停；Running/StopPending 有界等停止（约 30 秒），其它状态/权限/超时失败。正常升级不删除 SCM、不改 startup；原 Running 才在完整 payload/记录验证后恢复，原 StopPending 不擅自重启。SCM Running 也不等于 Pipe/application 健康。

Frontend/TrayHost 由 Inno Restart Manager 处理，并注册待删 runtime 文件；WMI 核三个 host 实际 executable path，仍运行/拒关闭/路径未知/WMI 不可用时失败，不泛用按名 kill。

runtime 清理在 Restart Manager 之后、首个 Files BeforeInstall/替换之前：先全量预检已记录文件 hash/属性/独占 read-delete，再每项重验、DeleteFile、确认缺失。已缺可跳过；外改/只读/锁/拒绝/reparse 或目录替身失败。没有 wildcard/递归删除，unins EXE/DAT、Data、用户文件、未知库、外部 ProgramData/LocalAppData 状态/备份不在范围。

安装后核 Frontend/Service/TrayHost 的 EXE/DLL/deps/runtimeconfig 与 Core 共 13 个关键应用文件 hash，加 SC runtime 和部署记录；IncomingApplicationFiles 是编译时应用证据，不写 runtime 清理名单。postinstall 启动只在 DeploymentFinished。

清理**不是事务**。文件阶段前取消/准备失败可尝试恢复原服务；进入文件阶段后即使 BeforeInstall 抛错也可能被 Inno 忽略，不能假定 payload 未改，不启动未核实服务。验证不完 Complete=0、GetCustomSetupExitCode 返回 1，完成页提示 Installation incomplete、禁止启动项。Inno 引擎自己的 Installation process succeeded 不是部署校验成功。

中断/部分删除后保 /LOG 与物理清单，用原架构 SC 重装恢复再重试，必要时检查服务是否仍停止；不盲删未知 DLL。未运行旧 uninstaller，不改变原 uninstall log append/快捷方式。交互卸载按当前安装语言询问是否删除 LocalAppData 与 CommonAppData 下原有的 `ContextMenuMgr` 数据目录，默认选择“否”；静默卸载跳过询问并保留数据。用户确认删除后分别检查两个 `DelTree` 结果，未完整清理时写卸载日志并显示本地化提示，不扩大目录范围或修改 ACL。

## 验证

独立检查三架构 SC/FD clean install、同模式/双向转换、Unknown 旧安装、重复升级后卸载、自定义/Unicode 路径。核 INI/Complete、实际 runtime hashes、Data/未知文件、服务原状态与最终 Pipe/Frontend/TrayHost；SC 在无全局 Desktop Runtime、FD 在正确架构 runtime 下启动。

故障涵盖 hash 变化/锁/拒绝、WMI/SCM 不可用、其它路径服务、不同架构、Portable 目录、坏记录、取消/硬中断/文件阶段异常；预检失败不删不确定文件，开始后不能称原子恢复。普通 Inno 编译/harness 不证明真实提升安装/升级。验证方法见[维护流程](maintainer-workflow.md)。
