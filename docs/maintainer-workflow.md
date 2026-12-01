# 维护与验证流程

## 先确定责任与证据

从 [AGENTS](../AGENTS.md) 经[任务索引](README.md)选受影响文档，再沿入口→handler→物理状态→持久化→通知/UI 检查源码。先保存 git status/diff，保留用户改动；明确 process/host、SID/hive/view、Session、权限/第三方 COM 和是否仅 UI。查相关日志或说明不可得，不能由症状直接改安全边界。

| 结论 | 所需证据 |
| --- | --- |
| 当前实现 | 当前源码/项目/配置与失败分支 |
| 设计约束 | 明确必须保持的契约，与实现未覆盖限制分开 |
| runtime 成功 | 实际部署/身份/目标、物理回读、持久提交、可见效果 |
| 外部发布 | 实际 artifact/asset/commit/PR/checks/平台状态 |
| 原因未定 | Current evidence is insufficient to determine the root cause，并列缺失日志/路径/复现 |

历史测试/验收不能继承为当前版本结果。兼容只记机制所有者中的识别条件、支持行为和维护决定；未知版本下限不猜。临时脚本/采样/报告留仓库外或忽略目录，结果留 PR/Issue，不追加长期开发日记。

## 选择自动检查

```powershell
dotnet build .\ContextMenuMgr.Frontend\ContextMenuMgr.Frontend.csproj
dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug -p:BackendHostingMode=Service
dotnet test .\ContextMenuMgr.Tests\ContextMenuMgr.Tests.csproj -c Debug -p:BackendHostingMode=InProcess
git diff --check
```

按改动风险选择现有非平凡测试，不默认全部跑全量/十二目标；共享代码考虑两宿主。两套全量顺序执行，避免共享 Windows fixture/路径干扰。no-restore 前确认依赖已还原，native 环境见[构建发布](build-and-release.md)。

| 风险 | 验证入口示例 | 仍需真实环境 |
| --- | --- | --- |
| 注册表/ACL/provenance | ShellVerbMutationTransactionIntegrationTests、RegistryProtectionTransitionTests、ProtectedRegistryMutationTests | 原目标 ACL、LocalSystem/管理员、外部安装器 |
| 状态/并发/结果 | ContextMenuStateStoreTests、ExternalChangeStateMachineTests、MutationOutcomeTests | 跨 SID、hive unload、真实 Pipe/关闭 |
| SpecialMenu/Win11 | OpenWithRegistrationTests、ShellNewOrderTransactionTests、Windows11BlockedMutationTests | Explorer、包/套件更新与恢复 |
| Portable | InProcessBackendTransportTests、PortableDataOwnershipPolicyTests、PortableArtifactVerifierTests | 跨账户 UAC、Scoop 升级、native extraction ACL |
| UI/输入 | 前端构建、WheelScrollPolicyTests | 模板/主题/窄窗、鼠标/触板/触屏 |
| 发布 | Test-PackageManagerScripts.ps1、Test-Sync-GitCodeRelease.ps1 | 实际 assets、winget CLI、token、PR/CLA/平台 |

项目引用和测试可用性以 [Tests csproj](../ContextMenuMgr.Tests/ContextMenuMgr.Tests.csproj) 为准，不在文档维护完整逐类库存。特权 token/HKLM/LocalSystem 场景仅在明确启动的 disposable testhost/VM，使用唯一临时树、清自身对象/ACL，不改真实菜单或已安装服务权限。报告 pass/fail/skip 和 skip 原因，skip 不等于通过；不为文档核查运行这些操作。

永久测试准入、临时基础设施和生产测试钩子规则只在 AGENTS，不重复另一套政策。模拟后端响应只证明调用/呈现边界，不证明注册表/部署端到端。

## mutation 与 Windows 验收

分别核请求结果、原物理 hive/view/raw value/type/ACL、fresh authoritative read、current/bak/恢复记录、重启持久性及 UI/Explorer。可用真实临时 state 文件锁定/拒 replace 验保存失败，不加生产 fault callbacks；外部修改保留并报告 conflict，不能改断言或盲重试换成功。

timeout/cancel/Pipe broken 先只读核对，仍未知保持 Uncertain。可捕获失败的回滚不保证硬杀/断电恢复；TxR、条件补偿、持久 journal 的作用域以各主文档为准，不能互相套用。

Portable 核 Service absent/确认 stop/取消/过渡/重启拒绝、旧 writer 排除、same/foreign-host Data、同/跨账户 UAC、Scoop current/persist、原用户 ProbeHost。Installer 核 SCM+Ping、WTS/RDP/隐藏图标通知、关闭策略和系统 shutdown。实际菜单/文件/安装器验收先备份，在可恢复环境执行；软件开关成功不保证 Windows 菜单兼容。

## 构建、外部发布与文档检查

脚本/项目/native 改动沿[构建](build-and-release.md)核 clean/增量/并行、三架构 PE、SC/FD、资源/notices/bundle 及 Installer inventory。真实设备启动/升级独立；外部发布按[包管理器](package-managers.md)逐步核生成、validation、upload/commit/PR、checks/review/CLA/merge/index。dry-run 不验证真实写凭据，PR 创建不代表平台接受。

文档-only 逐个检查 Markdown/HTML 本地链接、图片、source path、URL 编码与 heading anchors，排除 fenced code 示例；全仓搜索删除/改名文档/锚点/源码名称，含 README/agent/CI paths。不触发 Release、GitCode、bucket push 或外部 PR，不因链接检查修改脚本。

收尾删临时产物/测试和无兼容必要的重复实现、更新原权威文档、核无无关 diff。执行 git diff --check、git diff --stat、git status --short，并检查最终 diff。报告真实检查和待验收层；文档检查不宣称 runtime/外部发布通过。
