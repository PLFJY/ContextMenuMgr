<div align="center">
  <p align="center">
      <img src="./ContextMenuMgr.Frontend/Assets/AppIcon.png" style="height: 100px; width: 100px" />
  </p>
  <h1 align="center">
    <span>Context Menu Manager Plus</span>
  </h1>
  <p align="center">
    <span align="center">Context Menu Manager Plus is a powerful utility that helps you manage your Windows context menu and prevent third-party software from filling it with unwanted entries.</span>
  </p>

  <a href="https://trendshift.io/repositories/78311?utm_source=trendshift-badge&amp;utm_medium=badge&amp;utm_campaign=badge-trendshift-78311" target="_blank" rel="noopener noreferrer"><img src="https://trendshift.io/api/badge/trendshift/repositories/78311/daily?language=C%23" alt="PLFJY%2FContextMenuMgr | Trendshift" width="250" height="55"/></a>

  ![GitHub Repo stars](https://img.shields.io/github/stars/PLFJY/ContextMenuMgr?style=?style=flat-square)
  ![GitHub License](https://img.shields.io/github/license/PLFJY/ContextMenuMgr)
  ![GitHub Release](https://img.shields.io/github/v/release/PLFJY/ContextMenuMgr)
  ![GitHub Issues or Pull Requests](https://img.shields.io/github/issues/PLFJY/ContextMenuMgr)
  ![GitHub Issues or Pull Requests](https://img.shields.io/github/issues-pr/PLFJY/ContextMenuMgr)
  ![GitHub forks](https://img.shields.io/github/forks/PLFJY/ContextMenuMgr?style=flat-square)

  ![GitHub Release](https://img.shields.io/github/v/release/PLFJY/ContextMenuMgr)
  ![GitHub Release](https://img.shields.io/github/v/release/PLFJY/ContextMenuMgr?include_prereleases&label=beta&color=orange)

  ![WinGet Package Version](https://img.shields.io/winget/v/PLFJY.ContextMenuMgrPlus)
  ![Scoop Version](https://img.shields.io/scoop/v/contextmenumgrplus?bucket=https%3A%2F%2Fgithub.com%2FPLFJY%2Fscoop-bucket)
  ![WinGet Package Version](https://img.shields.io/winget/v/PLFJY.ContextMenuMgrPlus.Beta?label=winget%20Beta&color=orange)
  ![Scoop Version](https://img.shields.io/scoop/v/contextmenumgrplus-beta?bucket=https%3A%2F%2Fgithub.com%2FPLFJY%2Fscoop-bucket&label=scoop%20beta&color=orange)
</div>

[中文版 README](./README.md)

> [!WARNING]
> A significant portion of this project was generated with AI assistance and then continuously revised, tested, and reshaped by hand. It may still contain gaps, edge-case regressions, or behavior that does not fully match expectations.
> If you hit bugs, compatibility issues, missing documentation, or surprising behavior, please open an Issue. Reproduction steps, logs, screenshots, and Windows version details are especially helpful.

## 🚀 Overview

`Context Menu Manager Plus` is a Windows context menu management tool.

It is designed around the following goals:

- **Continuously detect and quarantine new items that can be safely disabled, then send them for review (Installer)**
- Manage classic Windows context menu items
- Manage Windows 11 modern context menu items
- Detect new context menu entries added by third-party software (Installer)
- Protect context-menu-related registry locations to reduce unwanted entries
- Provide global search, page-level filtering, and in-depth menu analysis
- Use the Installer service, frontend, and tray host for continuous operation; use elevated Portable for on-demand management

The project is built with:

- `.NET 10`
- `WPF`
- `Windows Service`
- Native Win32 tray host
- Isolated ProbeHost analysis process

---

## 📦 Installation

Choose one of the installation methods below:

<details open>
<summary><strong>Download the .exe file from GitHub</strong></summary>

Go to [GitHub Releases](https://github.com/PLFJY/ContextMenuMgr/releases), scroll down and expand **Assets**, then choose the file that matches your architecture and distribution mode:

- **Installer Setup**: a traditional multi-file installation using Windows Service and TrayHost, with background monitoring, protection, and notifications. For most devices, choose _x64-self-contained-Setup.exe_.
- **Portable**: one EXE for each architecture and runtime mode. It requests administrator elevation at startup and stores persistent data in a `Data` folder beside the EXE. It does not install or run the Service and has no continuous background monitoring, automatic interception, approvals, tray host, or startup integration. Standalone Registry Write Protection is supported and remains effective after exit. If an existing Service is running, Portable asks to stop it before continuing. For most devices, choose _x64-self-contained-portable.exe_.

`self-contained` includes the .NET runtime; `framework-dependent` requires the matching architecture of .NET 10 Desktop Runtime. Both distributions offer x86, x64, and ARM64 builds.

</details>

<details>
<summary><strong>WinGet</strong></summary>

Install Context Menu Manager Plus with [WinGet](https://github.com/microsoft/winget-cli#installing-the-client) by running one of these commands in Command Prompt or PowerShell:

- Latest release (default)

```powershell
winget install PLFJY.ContextMenuMgrPlus
```

- Beta version

```powershell
winget install PLFJY.ContextMenuMgrPlus.Beta
```
</details>

<details>
<summary><strong>Scoop</strong></summary>

Install Context Menu Manager Plus with [Scoop](https://scoop.sh/) by running one of these commands in Command Prompt or PowerShell:

You need to add our Scoop bucket first:

```
scoop bucket add PLFJY https://github.com/PLFJY/scoop-bucket.git
```

- Latest release (default)

```powershell
scoop install PLFJY/ContextMenuMgrPlus
```

- Beta version

```powershell
scoop install PLFJY/ContextMenuMgrPlus-Beta
```
</details>

## 📚 Table of Contents

- [Overview](#-overview)
- [Installation](#-installation)
- [Core Features](#-core-features)
- [Features](#-features)
- [Documentation - Chinese Only](#-documentation---chinese-only)
- [Notes](#️-notes)
- [Reporting Issues](#-reporting-issues)
- [Contribution Guide](#-contribution-guide)
- [License](#-license)
- [References And Acknowledgements](#-references-and-acknowledgements)
- [Stargazers over time](#-stargazers-over-time)
- [Other Git mirrors](#other-git-mirrors)

## ✨ Core Features

- Intercept New Items, Then Review

  This is an Installer background capability. With an established runtime baseline, new regular items that can be safely disabled are disabled and verified before Pending Review. The first run and a reset adopt the current state; offline regular-menu additions are reported as changes only. Manageable new or changed OpenWith registrations also require verified quarantine before review; continuous automatic protection needs separate authorization. Portable does not provide these background workflows.

  Actions for regular menu items:

  - `Allow`: allow and enable the item
  - `Keep disabled`: keep the item but leave it disabled
  - `Remove`: remove the item from the registry or from the review queue

  This approval-first workflow is the main difference between this project and ordinary context menu managers.

- **Classic and Windows 11 menu support**: handles classic `shell` / `shellex` entries and Windows 11 Packaged COM / AppX entries separately.
- **Installer backend service, frontend, and tray host**: the frontend handles interaction, the backend service handles scanning and registry operations, and TrayHost provides notifications and tray access.
- **Global search and page filtering**: search by title, command, registry path, file path, CLSID, Windows 11 package information, and related fields.
- **Shell Extension Deep Analysis**: probes third-party Shell Extensions through an isolated ProbeHost; failures usually do not affect normal menu management.
- **Standalone Registry Write Protection**: supported in both Installer and Portable. Exiting the app or stopping the Service does not unlock existing protection. **Temporarily disable it and confirm it is off before installing drivers or software that writes menu entries.**
- **Special menu support**: covers New, Send To, Win + X, and other entries that differ from ordinary `shell` / `shellex` items.

## 🧩 Features

- **Classic context menu management**: browse file, folder, directory background, desktop background, drive, library, This PC, Recycle Bin, and other scenarios; enable, disable, delete, undo deletion, edit some display names, inspect commands, and open related locations.
- **Windows 11 modern menu management**: enumerate modern entries, inspect package name, publisher, context type, and COM Server path, and enable or disable user-level entries.
- **Review queue and notifications (Installer)**: new entries appear on the Pending Review page and are grouped by logical item; runtime items that support disabling can be quarantined, and TrayHost can notify the user and open the frontend.
- **Continuous external change detection (Installer)**: distinguishes runtime and offline additions, modifications, and re-enabling. Confirmed missing entries leave the monitoring baseline; deletion backups are kept separately for recovery.
- **File types and rule pages**: covers shortcuts, UWP shortcuts, executables, custom extensions, perceived types, directory types, Enhance Menu, Detailed Edit, and custom registry paths.
- **Settings page**: language, theme, log level, start with Windows, service install / repair / uninstall, Explorer restart, logs / state / configuration folders, and the registry protection switch. Service, tray, and startup settings are Installer-only.

## 📖 Documentation - Chinese Only

For architecture, menu mechanisms, frontend, runtime, build/release, and troubleshooting, use the [Maintainer Documentation Index](./docs/README.md). Detailed technical documents are in Simplified Chinese. Contributors should start with [AGENTS.md](./AGENTS.md).

## ⚠️ Notes

- This project modifies the registry. Use it carefully.
- Delete, disable, ACL protection, and restore operations may be affected by system permissions, security software, or Windows protection mechanisms.
- Some protected registry roots cannot have their ACL changed through ordinary means. This is a Windows limitation.
- **Some security software may block deletion, restoration, registry writes, or Shell Extension probing.**
- Icon, display-name, command-text, and CLSID metadata resolution are best-effort and may not cover every third-party item.
- Shell Extension Deep Analysis is best-effort; failures are often expected.
- User-level and machine-level items, PackagedCom, ShellEx, and CLSID entries do not all behave the same way.
- **Registry Write Protection may prevent software or driver installers, including NVIDIA/Intel installation scenarios, from writing menu-related entries. Temporarily disable it before installing or updating them. Exiting Portable or stopping the Service does not remove ACL protection.**
- Logs are usually more useful than UI messages when diagnosing edge cases.

## 💬 Reporting Issues

When opening an issue, it is very helpful to include:

- Windows version
- affected menu item name or registry path
- frontend log
- backend log
- trayhost log if the issue involves tray behavior
- reproduction steps
- screenshot or screen recording

## 🤝 Contribution Guide

This project includes development documentation in the `docs/` directory, along with `AGENTS.md` and `CLAUDE.md`. You can use popular Agent tools to contribute to the project.

## 📄 License

This project is licensed under GPL v3.0. See [LICENSE](./LICENSE).

## 🙏 References And Acknowledgements

This project draws heavily from the following repositories:

- https://github.com/BluePointLilac/ContextMenuManager
- https://github.com/branhill/windows-11-context-menu-manager
- https://github.com/iNKORE-NET/UI.WPF.Modern


## ⭐ Stargazers over time
[![Stargazers over time](https://starchart.cc/PLFJY/ContextMenuMgr.svg?variant=adaptive)](https://starchart.cc/PLFJY/ContextMenuMgr)

## Other Git mirrors

[![AtomGitStars](https://gitcode.com/PLFJY/ContextMenuMgr/star/new_badge.svg)](https://gitcode.com/PLFJY/ContextMenuMgr)

https://gitcode.com/PLFJY/ContextMenuMgr
