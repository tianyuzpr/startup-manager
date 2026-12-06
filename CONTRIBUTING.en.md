<!--
  Copyright 2026 Xiayue

  Licensed under the Apache License, Version 2.0 (the "License");
  you may not use this file except in compliance with the License.
  You may obtain a copy of the License at

      http://www.apache.org/licenses/LICENSE-2.0

  Unless required by applicable law or agreed to in writing, software
  distributed under the License is distributed on an "AS IS" BASIS,
  WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
  See the License for the specific language governing permissions and
  limitations under the License.
-->

English | [简体中文](CONTRIBUTING.md)

# Contributing

Thanks for taking the time to contribute to Qihang · StartupManager. This guide explains how to raise issues, send changes, and which conventions this codebase follows.

## Contents

- [Read these first](#read-these-first)
- [Prerequisites](#prerequisites)
- [Build and run](#build-and-run)
- [Project layout](#project-layout)
- [Code conventions](#code-conventions)
- [Text and localisation](#text-and-localisation)
- [Commit messages](#commit-messages)
- [Pull requests](#pull-requests)
- [Sign-off](#sign-off)
- [Pre-submit checklist](#pre-submit-checklist)
- [What maintainers look at](#what-maintainers-look-at)

---

## Read these first

| Document | When |
| --- | --- |
| [README.en.md](README.en.md) | Understanding features, the privilege model and known limitations |
| [SECURITY.en.md](SECURITY.en.md) | **Required when you find a vulnerability**: do not open a public issue, use private advisories |
| [CODE_OF_CONDUCT.en.md](CODE_OF_CONDUCT.en.md) | Before discussions, reviews and issue threads |
| [build/app.props](build/app.props) | When changing the version, app name, publisher or other metadata |

---

## Prerequisites

| Dependency | Version | Notes |
| --- | --- | --- |
| Windows | 10 1607 (build 14393) or later, x64 | Build/run platform for the WPF UI and the Windows provider |
| .NET SDK | 10.0.400 or later within 10.0.x | `global.json` pins the SDK to the 10.0 band with `rollForward: latestFeature` so an installed .NET 11 preview is never picked up; the Windows UI targets `net10.0-windows`, every other project targets `net10.0` |
| PowerShell | 7.0 or later | Build and packaging scripts use `pwsh` |
| Inno Setup | 6.x (optional) | Only needed to build the `normal` / `runtimeless` installers locally |

The WPF UI only builds on Windows. `Core`, `Platform.Linux`, `Platform.MacOS`, `Platform.Bsd` and `Cli` build anywhere. To exercise Linux behaviour from Windows, WSL (Ubuntu) is recommended.

---

## Build and run

```powershell
# Run
dotnet run --project src/StartupManager/StartupManager.csproj

# Build
dotnet build StartupManager.slnx -c Release

# Publish a self-contained single file
dotnet publish src/StartupManager/StartupManager.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -o release
```

- Self-contained single-file publishing needs `PublishReadyToRun` enabled as well to reliably produce exactly one exe.
- If the published app shows a blank window, delete `src/StartupManager/bin`, `src/StartupManager/obj` and the old output directory, then publish again.
- `app.manifest` declares `requireAdministrator`; start it elevated when testing service and system-task behaviour.

Cross-platform CLI:

```powershell
# Run locally
dotnet run --project src/StartupManager.Cli -- list

# Publish self-contained single files
dotnet publish src/StartupManager.Cli -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -o out/linux
dotnet publish src/StartupManager.Cli -c Release -r osx-arm64 --self-contained true -p:PublishSingleFile=true -o out/macos
```

`qihang` subcommands: `list` / `info` / `enable` / `disable` / `start` / `stop` / `delete` / `platform`, with `--json` and `--platform`.

When testing under WSL, copy the Linux binary in, `chmod +x` it, and use `sudo qihang ...` for system-level actions. **Always clean up temporary units, init scripts, crontab entries and `rc.local` when finished.**

The four-variant packaging script lives in `temp/build-startupmanager.ps1`. That directory is ignored by `.gitignore`, so **never commit anything under `temp/`**.

---

## Project layout

```text
build/app.props            # every configurable value: version, names, publisher (single source of truth)
src/StartupManager/
├─ Models/                 # startup item models, action requests/results, snapshot models
├─ Services/               # scanning, actions, registry, services, tasks, process probing, snapshots, CSV
├─ Localization/           # Chinese/English strings, LocExtension, runtime switching
├─ Themes/                 # LightTheme / DarkTheme resource dictionaries and ThemeManager
├─ Interop/                # SCM / process API P/Invoke
├─ ViewModels/             # list filtering and statistics
├─ Dialogs/                # add dialog, settings, confirmations and impact preview
└─ Converters/             # XAML value converters
src/StartupManager.Core/              # cross-platform core (2.0+)
src/StartupManager.Platform.*/         # Windows / Linux / macOS / BSD providers
src/StartupManager.Cli/               # cross-platform qihang CLI
```

**Changing metadata (version, names, publisher, repository URL, minimum Windows) means editing `build/app.props` only.**
Do not hard-code these values in XAML or C#, and do not add brand-name entries to `LocalizationManager`.

---

## Code conventions

### Adding a platform or a source

- New platform: add `src/StartupManager.Platform.<Name>/` with a class deriving from `StartupPlatformBase` plus one internal provider per source.
- New source: implement that platform's `I<Platform>StartupSource` (`Key` / `IsAvailable` / `ScanAsync` / the four actions and four `Can*` checks), then register it in the platform class `_sources` array.
- A provider's `IsAvailable` must return `false` when its tool is missing; it must never throw.
- No exception may take down a whole scan; the platform class already isolates each source.
- **Item IDs must stay stable across enable/disable** (see the `CronRebootSource` and `RcLocalSource` fixes).

- C# uses file-scoped namespaces, nullable reference types and implicit usings; follow the style of the surrounding files.
- Win32/COM interaction belongs in `Interop/` or `Services/`; the UI layer never calls P/Invoke directly.
- Risky actions (deleting services, killing processes, writing to the registry) must go through `StartupActionService` so audit logging is never bypassed.
- A new action type must also update the preview in `ImpactPreviewService` and the confirmation flow in `ConfirmDialog`.
- Every user-facing string uses `L.T` / `L.F`, and the Chinese key plus English translation are added to `LocalizationManager` together.
- Avoid adding new third-party NuGet packages unless the pull request explains why and covers the size impact.
- `dotnet build` must finish with zero warnings and zero errors.

---

## Text and localisation

`LocalizationManager` uses the Chinese string as the key and English as the translation:

```csharp
["已结束 {0} 个关联进程。"] = "Ended {0} associated processes.",
```

- Keys and translations must come in pairs, and the placeholders `{0}`, `{1}` must match in order and count.
- Never hard-code the product name in a key; brand text comes from `app.props`.
- When you add a Chinese string, review that the English reads naturally rather than literally.

The cross-platform CLI currently writes its messages inline (in Chinese) and does not use `LocalizationManager` yet. When adding provider messages:

- Keep sentences short and readable so they can be localised later.
- Prefer passing through the tool output (`systemctl` / `launchctl` / `service` and so on) instead of a bare “failed”.
- Use the same “protected” wording everywhere so the UI can render it consistently.

---

## Commit messages

No single format is enforced; both of the following are accepted.

### Plain imperative subject (matches the existing history)

State what the commit does in one imperative sentence, capitalised, without a trailing period:

```text
Fix blank window after single-file publish

The self-extracting runtime was dropped because ReadyToRun was off in the
publish profile. Enable it so the output stays a single exe.
```

### Conventional Commits (optional)

Use this when the change has a clear type or you want generated changelogs:

```text
<type>(<scope>): <summary>

<body>

<footer>
```

Common types:

| Type | Use |
| --- | --- |
| `feat` | New functionality |
| `fix` | Bug fix |
| `ci` | Workflows and pipelines |
| `docs` | Documentation |
| `refactor` | Behaviour-preserving restructuring |
| `chore` | Build, dependencies, housekeeping |

```text
fix(scanner): trust Task Scheduler for scheduled-task run state

A same-path process no longer flips a ready task to Running, which
previously misled the impact preview.
```

### Applies to both

- Keep the subject under 72 characters and without a trailing period; wrap body lines at 72.
- The body explains **why** the change was made, not a restatement of the subject.
- One commit does one thing; split unrelated reformatting or renames out.
- Every commit carries `Signed-off-by` (see [Sign-off](#sign-off)).

---

## Pull requests

1. Branch off `main`; suggested names: `feat/snapshot-diff`, `fix/kill-partial-failure`.
2. Keep pull requests focused: one problem per pull request, no unrelated reformatting.
3. Describe **what the problem is, how you fixed it, and how you verified it**.
4. UI changes need screenshots in both light and dark themes.
5. Changes to risky actions must explain the failure paths and how to roll back.
6. Open as a Draft while it is still in progress.

---

## Sign-off

Commits must use `git commit -s` (a `Signed-off-by` line), certifying agreement with the [Developer Certificate of Origin](https://developercertificate.org/):

```text
Signed-off-by: Your Name <you@example.com>
```

GPG signatures are optional; `Signed-off-by` on every commit is required.

---

## Pre-submit checklist

- [ ] `dotnet build StartupManager.slnx -c Release` reports zero warnings and zero errors
- [ ] Every new Chinese string has an English translation with matching placeholders
- [ ] No hard-coded version, product name or path
- [ ] Risky actions go through `ImpactPreviewService` and write audit logs
- [ ] `bin/`, `obj/`, `release/`, `temp/` and scratch screenshots are not committed
- [ ] Commit message explains the change and its reason, and carries `Signed-off-by`
- [ ] Workflow changes parse as valid YAML and every `run` script is syntactically valid
- [ ] A new platform or source returns `false` from `IsAvailable` when its tool is missing
- [ ] New item IDs stay stable across enable/disable
- [ ] Protected items (critical services, system plists, package scripts) are in the refusal list
- [ ] A scan was run on WSL or the target system and left no temporary files behind

---

## What maintainers look at

Acceptance mainly depends on:

1. **Correctness**: can it delete the wrong startup item or kill the wrong process, and does failure give a clear reason?
2. **Security**: does it widen the elevation surface or execute unintended commands in an elevated context?
3. **Consistency**: does it follow the existing architecture (`Services/` layering, `L.T` localisation, `app.props` as the single source of truth)?
4. **Maintainability**: is the change readable, testable and reversible?

Review may ask for extra logging, a split pull request or a reverted implementation. If you disagree with a conclusion, argue the technical merits in the pull request.

---

## Contact

- Feature requests and defects: GitHub Issues
- Security vulnerabilities: GitHub Security Advisories (see [SECURITY.en.md](SECURITY.en.md))
- Code of Conduct matters: private advisory via Security Advisories, titled "Code of Conduct"

*Version: 2026-11 · Maintainer: Xiayue · Apache License 2.0*
