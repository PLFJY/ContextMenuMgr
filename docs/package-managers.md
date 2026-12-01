# Scoop 与 winget 发布

## 阶段与触发

[publish-package-managers.yml](../.github/workflows/publish-package-managers.yml) 监听 release.published，或手动输入 published tag 与 dry_run（默认 true）。上游只创建 draft，tag push/draft 不替代公开发布；完整源 pin/资产矩阵见[构建发布](build-and-release.md)。

```text
Release metadata/channel → 精确资产下载/SHA256
→ Scoop/winget manifest generation → staging validation
→ package-manager-manifests-<channel> artifact
→ Scoop bucket diff/可选 push
→ 启用时 winget 最终路径 validation/可选 fork push + PR
→ 平台 checks/review/CLA/merge/index/安装
```

各阶段独立。artifact 步骤 if:always 可含前面失败的部分输出，且在外部写入**之前**，不包含后来 fork/PR 失败证明。创建 PR 不等于平台接受，脚本不替维护者签 CLA/处理 review。

## 渠道与资产

[Resolve-PackageRelease](../Scripts/PackageManagers/Resolve-PackageRelease.ps1) 仅按 Release prerelease：true→beta，false→stable，不跨渠道 override。Stable PackageVersion=tag 去 v；Beta=`<基础版本>-beta.<published_at UTC yyyyMMddHHmmss>`，assetVersion 仍来自 tag（含 Beta+SHA），不能用包版本拼资产名。Beta 基础版本高于 latest published stable 的门禁在上游，API 失败不当无 stable。

| 渠道 | Scoop app | winget ID |
| --- | --- | --- |
| stable | contextmenumgrplus | PLFJY.ContextMenuMgrPlus |
| beta | contextmenumgrplus-beta | PLFJY.ContextMenuMgrPlus.Beta |

两渠道 Installer 共用 AppId `45156332-3408-47B7-B5D2-2567E5888F64`、ContextMenuManagerPlusService 和安装目录，不并排。Scoop pre_install 互查另一 app，persist=Data；各自包名持久目录独立，不共享 stable/beta 数据。

[Get-ReleaseAssetHashes](../Scripts/PackageManagers/Get-ReleaseAssetHashes.ps1) 用 GH_TOKEN 查询真实 assets，每个预期名必须唯一，下载实际 bytes 算 SHA256，只给 manifests 选择 SC：

| 平台 | 精确文件（arch=x64/x86/arm64） |
| --- | --- |
| Scoop | `ContextMenuMgrPlus-<assetVersion>-<arch>-self-contained-portable.exe` |
| winget | `ContextMenuMgrPlus-<assetVersion>-<arch>-self-contained-Setup.exe` |

不能替换 FD、Setup/Portable 或旧 ZIP。Scoop `#/ContextMenuManagerPlus.Portable.exe` 是本地文件名 fragment，不参与远端匹配/hash；validator 同时核 URL path/fragment/架构/SC/hash。历史缺 EXE 或混合新旧 assets 的 Release 生成失败，不 ZIP fallback、不按猜测版本 cutoff。旧公开 ZIP 数据支持见[运行时数据](runtime-data-and-logging.md#迁移与遗留-portable-data)，无需保留旧资产尺寸/hash表。

Scoop 直接保存单 EXE/建原显示名 shortcut，不运行 Inno/install/post-install、不注册 Service。安装本身不需提权，Portable 启动需管理员；Data 由 Scoop current/版本/persist junction 维持。Notes 明确已有 Service 先停、独立 ACL 写保护退出仍生效、持续监控/审批只 Installer，Beta 附回归提示，license 保留 GPL-3.0-only。

输出 build/package-managers 包含 release event/metadata/assets、scoop JSON、winget 五 YAML 和 staging winget-validation-output。hash 来自下载，不是 fixture；这些脚本不重新验证 PE/name 映射，仍需上游 artifact verifier 和实际安装。

## Scoop 生成与 bucket

[New-ScoopManifest](../Scripts/PackageManagers/New-ScoopManifest.ps1) 只生成当前渠道；[Test-ScoopManifest](../Scripts/PackageManagers/Test-ScoopManifest.ps1) 传 expected app/version/assetVersion/tag/channel，严格核三架构 64bit/32bit/arm64、PLFJY/ContextMenuMgr HTTPS Release URL、精确 SC EXE/fragment、64 hex SHA256、license、唯一 Data persist、互斥 pre_install 和 shortcut。

shortcuts 必须恰一个双字段嵌套数组，目标/渠道显示名精确，不接受额外条目/字段。ConvertFrom-Json 单对象/数组和管道枚举有差异：validator 用 -NoEnumerate、IList 检查并重新序列化确认，不能只查 Count。workflow 明确 **pwsh**；Requires 5.1 不证明 -NoEnumerate 存在或中文无 BOM 脚本可在 Windows PowerShell 5.1 端到端运行。

[Update-ScoopBucket](../Scripts/PackageManagers/Update-ScoopBucket.ps1) clone→复制当前 manifest→status/diff；DryRun 到此返回，real-run 才 add/commit/push，token 仅真实写要求。当前 bucket 不是 sparse/partial clone，体积或长路径可失败。push 只证明 bucket 提交，不证明 Scoop install/upgrade、数据迁移或运行健康；另一渠道 manifest 保留。

## winget 生成、最终路径与 PR

[New-WingetManifest](../Scripts/PackageManagers/New-WingetManifest.ps1) 生成 version、installer、locale.zh-CN（DefaultLocale）、locale.zh-TW、locale.en-US 五文件；所有 PackageName=Context Menu Manager Plus，三架构 SC Inno installer，保 schema header。

[Test-WingetManifest](../Scripts/PackageManagers/Test-WingetManifest.ps1) 先静态核 SC/架构，再 `winget validate --manifest <dir> --ignore-warnings`，记录 CLI 版本、完整输出/exit code；非零失败，不靠成功字样。默认验证日志在 manifest 父目录，可能污染 Git status；最终路径验证必须显式把日志放 staging 外。

| 渠道 | 官方目录 |
| --- | --- |
| stable | `manifests/p/PLFJY/ContextMenuMgrPlus/<PackageVersion>/` |
| beta | `manifests/p/PLFJY/ContextMenuMgrPlus/Beta/<PackageVersion>/` |

[Submit-WingetPr](../Scripts/PackageManagers/Submit-WingetPr.ps1) 从 fork `--filter=blob:none --no-checkout`，core.longpaths=true，fetch 官方 upstream/master --depth=1，再 cone sparse checkout **仅目标版本路径**，基于 upstream 建渠道/版本分支。避免 checkout 整个巨型仓库，不保证 Windows 所有路径限制消失。

仅复制五 YAML，核 ID/version/type/精确文件集合，最终官方目录再 validate，日志在 workRoot 外围；所有 changed path 必须在该版本目录。无 diff 不发 PR。real-run commit 后 force-with-lease push fork，查同 head open PR，有则复用，无则按 [New-WingetPrMessage](../Scripts/PackageManagers/New-WingetPrMessage.ps1) 正文创建。

脚本不等 upstream checks/review/CLA/merge/index。失败可已 push 或已发 PR，重跑前核 fork branch/commit/PR，不能把该链当远端事务。平台实际要求由维护者在 PR 上确认；token 权限不代表 CLA 已满足。

## 变量、secret 与权限

以下仅 YAML 默认/使用点，**不证明仓库已配置**：

| 类型 | 名称 | 默认/用途 |
| --- | --- | --- |
| variable | SCOOP_BUCKET_REPOSITORY | PLFJY/scoop-bucket |
| variable | ENABLE_SCOOP_PUSH | true |
| variable | WINGET_FORK_REPOSITORY | 无；启用 winget PR 必需 |
| variable | ENABLE_WINGET_PR | false |
| variable | PACKAGE_MANAGER_DRY_RUN | false；release 事件使用 |
| secret | SCOOP_BUCKET_TOKEN | real bucket push 写权限 |
| secret | WINGET_PR_TOKEN | real fork push/upstream PR 权限 |
| runtime | github.token → GH_TOKEN | 当前 workflow contents:read 的 Release 查询/下载 |

确认 token scope/有效期/组织策略/fork 访问，日志不泄露 token。dry-run 公开 clone 与 real authenticated clone/push 是不同路径，前者成功不证明真实写权限。

## Dry-run 与失败恢复

手动 dry_run=true 仍下载/hash、生成/验证、上传 artifact、Scoop clone/copy/diff；winget final-target preflight 仅 ENABLE_WINGET_PR=true 才执行。不 push/PR，仍有网络与本地输出，不验证写凭据。

workflow 用 hashtable splatting 条件添加 DryRun switch；Git string[] 按 `& git @Arguments` 传，不拼整条命令重新解析。不要把 `-DryRun false` 当关闭 switch 的可靠写法。实测 binder、路径空格、JSON 形状、退出码、status，并区分 real/dry 分支，fixture 不能替代。

当前无跨 Scoop/winget 远端事务/自动撤回，也无以 tag 串行整个 package-manager job 的 concurrency；一个平台可成功另一个失败，同 tag 并发可能相撞。失败后分别核 bucket commit、fork/PR/平台状态，定位网络、权限、资产名、channel 或 SC/FD 错配，不盲重跑覆盖。

## 验证

[package-manager-script-tests.yml](../.github/workflows/package-manager-script-tests.yml) 在匹配 PR/dev paths 运行离线 fixture：

```powershell
pwsh .\Scripts\PackageManagers\Test-PackageManagerScripts.ps1
```

假 URL/hash 仅验证生成/拒绝规则，不调用 winget CLI、不证真实下载/权限。真实链须逐步核发布类型与十二 assets、下载/hash、两 staging validator、artifact、bucket diff/push、最终 winget validate/fork commit/PR、checks/reviews/CLA/merge/索引及用户安装；stable/beta 和三架构分别验。旧公开 ZIP→EXE 迁移需用真实旧资产/真实 Data，合成重建包和仅 junction fixture 不替代。本文路径被 CI paths 引用，重命名必须同步调用方。
