# AGENTS.md

**Context Menu Manager Plus / ContextMenuMgr** is a Windows context-menu utility. Installer uses a WPF frontend, LocalSystem Service and user-session TrayHost; Portable uses an elevated InProcess runtime. Both share Core and use native ProbeHost for isolated analysis. Solution: [ContextMenuMgr.slnx](ContextMenuMgr.slnx); versions: [Directory.Build.props](Directory.Build.props).

## Read on demand

Use the canonical [task-routing index](docs/README.md) to select the affected responsibility, then inspect current production source and interfaces. Read adjacent documents only for contracts actually affected. Detailed maintenance docs are Simplified Chinese and must not be skipped; public README files are not implementation specifications. Do not preload all documentation.

## Global boundaries

- Before changing behavior establish the process/host, authenticated SID, SessionId, physical hive/view, required elevation, persistence and third-party COM exposure. Start UI/template/binding/navigation defects in Frontend; change backend behavior only with evidence.
- Privilege does not establish identity. Never substitute Service/elevated-account HKCU for the interactive user's loaded `HKEY_USERS/<SID>`. SessionId identifies a desktop, not a registry user. Strict-auth operations must not select another user on failure; cross-account UAC must retain the original interactive identity.
- Installer runtime operations use the authenticated Pipe. UAC bootstrap is for service lifecycle/startup configuration and the existing narrow data-ACL fallback. Portable uses verified local context and shared Core without falling back to Service. Keep SCM/WTS/TrayHost in their owning host.
- Never display service-session UI. Activate user processes in the intended session; restart only that session's Explorer. Tray/notification integration uses Win32/PInvoke, not Windows App SDK, WinUI or packaged activation. A hidden icon must not stop notification delivery.
- Load/probe third-party Shell Extension DLLs only in ProbeHost, without elevation. ProbeHost does not mutate registry data, execute menu commands or participate in normal scans. Expected analysis failures do not establish management failures.
- Preserve mutation provenance, exact original values/types, physical and logical read-back, persistence and conditional rollback. Preserve external changes. Timeout, cancellation, disconnection and successful API calls do not establish final outcomes; never blindly retry uncertain writes.
- Registry Write Protection is persistent physical ACL management in both hosts. Keep it distinct from Service monitoring/approval and ShellNew order locking. Do not generalize protected-machine mutation fallbacks to other hives or ordinary reads.

## Evidence and replacement

Check relevant logs or explain why unavailable. State which files need changes and why. When causation is unproven say **“Current evidence is insufficient to determine the root cause.”** and identify missing paths, logs or reproduction evidence; do not expand a patch to guess. Third-party installer/driver attribution requires timestamped denial evidence, an in-scope target and a protection-disabled comparison; stopping a process does not remove ACLs.

Refactoring replaces implementations: update all callers/resources/configuration/docs and remove superseded code, wrappers and reference copies. Search replaced names and paths before finishing. No parallel Old/New/V1/V2/Compat/Backup implementations without demonstrated compatibility need; Windows “Legacy Context Menu” is legitimate terminology.

Retain released data/behavior bridges until recognition criteria, supported behavior and a safe-removal decision are documented in the mechanism's owner. Use an existing Issue or explicit maintenance decision. Do not invent retirement versions, discard uncertain upgrade paths or create a tracking report per helper. Git history is the archive.

## Tests and completion

Permanent tests require an important, nontrivial invariant with realistic regression value. Remove temporary incident checks and redundant framework/accessor/enum/string/localization checks; WPF hardware experiments belong in manual verification. Passing or effort invested does not justify retention.

No test-only production properties, callbacks, simulation services, DI registrations, exposed methods or alternate paths. Production-useful abstractions may support tests; temporary infrastructure stays outside production. Debug tools must not affect Beta/Release.

Run applicable checks from [maintainer-workflow.md](docs/maintainer-workflow.md). Distinguish request completion, physical state, authoritative read-back, persistence and visible behavior; publication also distinguishes artifact creation/validation, remote writes and platform acceptance. Build/native changes require the build guide and actual x86/x64/arm64 PE/layout checks, never relabelled binaries.

Finish by removing temporary tests/artifacts, unused helpers/imports/resources and test hooks; search abandoned names and review unrelated diff/status. Report deletions and reasons, checks actually executed, and Windows/hardware/external checks still pending. Documentation-only changes normally need source/link/diff checks, not application execution.

## Documentation maintenance

Documentation describes current implementation. Update affected owners in place; replace obsolete explanations instead of appending corrections. Each mechanism has one authoritative owner; other documents link to it. New documents require a distinct long-term responsibility. Keep task routing, source paths and heading links valid. Use concise Simplified Chinese with exact identifiers; label design constraints, compatibility and unresolved limitations explicitly.

Temporary plans, audits, harness output and verification reports belong outside tracked maintenance documentation. Historical evidence belongs in Git history, PRs, Issues or ignored verification directories. Read documentation on demand; do not introduce mandatory repository-wide preloading.
