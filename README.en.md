[简体中文](README.md) | English

# Qihang · Startup Manager

A local-first, cross-platform startup-item manager. On Windows it brings autostart entries scattered across **services, registry Run keys, Startup folders and scheduled tasks** into one interface; from 2.0 it also ships a cross-platform CLI for Linux (systemd / SysV / OpenRC / runit / XDG / cron), macOS (launchd / Login Items / Homebrew) and BSD (rc.d / rcctl).

<div align="center">

<!-- Platform and ecosystem -->
![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20%7C%20macOS%20%7C%20BSD-0078D6?logo=linux)
![Framework](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)
![UI](https://img.shields.io/badge/UI-WPF%20(Native)%20%2B%20CLI-purple)
![Version](https://img.shields.io/badge/version-2.0.0-BUILD2651-6366F1)

<!-- License and compliance -->
![License](https://img.shields.io/badge/license-Apache%202.0-blue?logo=apache)
![Language](https://img.shields.io/badge/language-C%23%20%2F%20XAML-239120?logo=c-sharp)

<!-- Build pipeline -->
![CI](https://img.shields.io/badge/CI-GitHub%20Actions-2088FF?logo=github-actions&logoColor=white)
![Build](https://img.shields.io/github/actions/workflow/status/tianyuzpr/startup-manager/nightly.yml?style=flat)
![Cross-platform](https://img.shields.io/badge/CI-cross--platform.yml-2088FF?logo=github-actions&logoColor=white)

</div>

## Theme preview

Light mode:

![Light mode](docs/screenshot-light.png)

Dark mode:

![Dark mode](docs/screenshot-dark.png)

<details>
<summary>Add and confirmation dialogues in dark mode</summary>

![Add dialogue in dark mode](docs/add-entry-dark.png)

![Confirmation dialogue in dark mode](docs/confirm-dark.png)

</details>

## Features

### 1. Unified scan

On startup, the app reads four sources in parallel:

| Source | Description |
| --- | --- |
| Windows services | Enumerates Win32 services through SCM and shows startup type, state, PID and image path |
| Registry startup items | HKCU/HKLM, Run/RunOnce, 32-bit Wow6432Node and Policies entries |
| Startup folders | Current-user and all-users Startup folders, with `.lnk` shortcut resolution |
| Scheduled tasks | Shows only tasks with a boot or logon trigger, retaining task path and execution account |

The list shows runtime state, PID, startup method, scope, administrator requirement, and supports name/command/path search and status filters.

### 2. Stop / End

- **Windows service**: sends a stop request through Service Control Manager and waits for the state to become Stopped, rather than abruptly ending `svchost.exe`.
- **Scheduled task**: asks Task Scheduler to stop the currently running instance.
- **Registry / Startup-folder item**: matches associated processes by executable path and script command line, then ends the process tree.

### 3. Restart

- **Service**: stops the service, waits for it to stop, then starts it and waits for Running.
- **Scheduled task**: ends a running instance and re-triggers the task.
- **Ordinary startup item**: ends associated processes and re-runs the configured command or shortcut.

### 4. Enable / Disable startup

- **Windows service**: changes the service startup type to Disabled without immediately ending the current process; when re-enabled, the original startup type (Automatic/Manual) is restored first. The original startup type is recorded locally and survives an application restart.
- **Registry Run**: writes the enabled/disabled state to `Explorer\StartupApproved\Run` / `Run32`, matching Task Manager behaviour.
- **Startup-folder item**: writes to `Explorer\StartupApproved\StartupFolder` so it no longer starts automatically at the next logon.
- **Scheduled task**: sets the task's `Enabled` state directly, disabling or restoring its triggers; a running instance is not forcibly ended.
- **Critical Windows services**: disabling is blocked to avoid rendering the system unbootable; if such a service has already been disabled externally, the app still allows it to be re-enabled.
- **RunOnce / Group Policy startup items**: the action is disabled with an explanation because Windows does not guarantee that StartupApproved applies to them.

Disabling means “it will not start automatically at the next startup”. It does not automatically end currently running processes.

### 5. Delete

- Deletes registry startup values, Startup-folder files, scheduled tasks or Windows services.
- Saves a local JSON snapshot before deletion for troubleshooting.
- Deleting a Windows service requires retyping the service name; critical services are covered by a built-in protection list.
- System tasks whose path is under `\Microsoft\` also require the task name to be retyped.

### 6. Add startup item

![Add startup item](docs/add-entry.png)

Three content types are supported:

- **PowerShell script**: write it in the editor or import a `.ps1` file; it is saved as a UTF-8 with BOM script.
- **CMD script**: write or import `.cmd`/`.bat` files.
- **Executable**: choose an `.exe` and optionally add startup arguments.

If multiple PowerShell installations are detected (for example Windows PowerShell 5.1 and PowerShell 7.x), selecting the PowerShell type displays version-selection cards:

![Choose PowerShell version](docs/powershell-host-select.png)

- The detected version, installation scope and executable path are shown.
- The “Current user” startup mode can use a per-user PowerShell Core installation.
- “All users” and “System startup task” show only machine-wide installations, so `pwsh.exe` under a user profile cannot be missing in another account or a SYSTEM session.
- CMD / EXE types do not show this section; when only one PowerShell is available it is selected automatically without extra friction.

Four startup modes are supported:

| Startup mode | Location | Privileges |
| --- | --- | --- |
| Start at logon · Current user | HKEY_CURRENT_USER `Run` | Standard user |
| Start at logon · All users | HKEY_LOCAL_MACHINE `Run` | Administrator |
| System startup task · SYSTEM | Task Scheduler boot trigger | Administrator |
| Install as a Windows service | SCM creates an automatic-start service | Administrator, EXE only |

> Ordinary desktop programs usually do not implement the Windows service interface and may fail with error 1053 after installation. Such programs should use “Start at logon” or “System startup task” instead.

### 7. Settings menu

Click the gear button on the right side of the header to open Settings:

![Settings menu](docs/settings-light.png)

- **Language**: Simplified Chinese / English (United Kingdom), using British spelling (Minimise, Maximise and so on); the main window, dialogues and operation prompts update immediately.
- **Appearance**: Light / Dark / Follow system. Follow system reads `AppsUseLightTheme` and refreshes when the system appearance changes.
- **Danger Zone** (shown as “Danger mode” in the app): collapsed by default. Expand it to customise the protected system-service list and to choose whether to refuse deletion of system services.

English interface (English (United Kingdom)):

![English interface](docs/settings-english.png)

Expanded Danger Zone:

![Danger Zone](docs/settings-dark-danger.png)

- Enter one **service name** per line (not a display name); changes take effect after clicking Save.
- **Refuse deletion of system services** is enabled by default; when disabled, the protection marker remains but deletion is allowed after retyping the service name.
- The default list protects critical services such as RpcSs, DcomLaunch, Winmgmt, EventLog and WinDefend.
- Danger Zone settings affect deletion protection only. They never stop, disable or modify a service.

### 8. Dark / light appearance

The theme button is on the right side of the header, to the left of the window controls; its icon switches between a moon and a sun:

- All colours are referenced through `DynamicResource`, so switching does not require restarting the window.
- The main window, list, details panel, toast, `AddEntryWindow`, `SettingsWindow` and `ConfirmDialog` retheme together.
- Small text in the details panel (field names, description, command and source) uses light-theme text colours, with a minimum contrast of approximately 6:1 in dark mode; no black text is used.
- The theme preference is saved to `%LOCALAPPDATA%\StartupManager\settings.json` and applied automatically on the next launch.
- The dark theme uses dark grey-blue surfaces (`#0F1117` / `#171B24`) to avoid the eye strain of pure black and pure white.
- “Follow system” in Settings follows the Windows light/dark setting.

Line-by-line contrast check of the dark details panel:

![Dark details panel](docs/dark-detail.png)

### 9. CSV export

Click **Export** in the header:

- Opens the native Windows `SaveFileDialog` with the default filename `StartupItems_yyyyMMdd_HHmmss.csv`.
- Exports the **currently filtered/searched items visible in the interface**, not the complete data set.
- Fields: name, category, status, administrator required, command line, file path and startup method.
- Written as **UTF-8 with BOM**, so Chinese text opens correctly in Excel; commas, quotation marks and line breaks are escaped correctly.
- Shows an in-app toast with the exported item count on success.

### 10. AI advice (optional)

Configure it under **Settings → AI advice (optional)**:

- **Provider**: built-in DeepSeek, Moonshot, OpenAI, Anthropic, or a custom provider.
- **API format**: OpenAI, Anthropic, or a custom request template. The custom format accepts a request template, response text path, auth header and auth prefix.
- **API endpoint**: the OpenAI format appends `/chat/completions` when needed, Anthropic appends `/messages`, and the custom format uses the address as-is.
- **API key**, **model list** (one per line) and the **selected model**.

Leaving the API key blank or leaving the whole section unset does not affect any other feature and never shows a popup; the AI area in the item details is simply hidden.
Once configured, choose an item and press **Analyze this item**. The model classifies it and gives a category, advice and reason:

1. system or Windows built-in: keep enabled;
2. third-party software: may be disabled when performance requires it;
3. unwanted/bloat software: recommend disabling;
4. other: recommend manual review.

The AI only advises; it never changes a startup item automatically. Requests send the current item's name, source, scope, command line and description to the model service you configured. The API key is stored in the local settings file (Windows: `%LOCALAPPDATA%\StartupManager\ai.json`) and is never written to logs.

Once an API is configured, an **AI advice** entry appears in the sidebar; without configuration it is hidden by default. Its dedicated window splits the results for all startup items into three tabs: **cannot delete**, **optional**, and **remove**; the cannot-delete list is collapsed by default. Results are saved as JSON in `%LOCALAPPDATA%\StartupManager\ai-suggestions.json`, so closing the window or restarting the app keeps them until you choose **Analyze again**. While analyzing, the raw JSON output streams into the window with a soft ink-wash fade animation; first-token latency, tokens/s and the token cost of the run (input / output) are shown alongside. OpenAI and Anthropic formats use streaming; a custom request template currently falls back to a normal request. Provider presets track current model names: DeepSeek `deepseek-flash` / `deepseek-v4-pro`, the Kimi K3.1 Pro series, OpenAI GPT-6 / GPT-5.x, and Claude Opus/Sonnet 4.6 with Haiku 4.5.

## Cross-platform support (v2.0)

From 2.0 the project is split into a cross-platform core, one project per platform and a frontend. The Windows UI is unchanged:

| Project | TFM | Role |
| --- | --- | --- |
| `StartupManager` | `net10.0-windows` | Windows WPF UI (same look and behaviour) |
| `StartupManager.Core` | `net10.0` | Models, scan/action contracts, process and command helpers |
| `StartupManager.Platform.Windows` | `net10.0` | Services, registry Run, Startup folders, scheduled tasks |
| `StartupManager.Platform.Linux` | `net10.0` | systemd / SysV / OpenRC / runit / XDG autostart / cron @reboot / rc.local |
| `StartupManager.Platform.MacOS` | `net10.0` | launchd / Login Items / Homebrew services |
| `StartupManager.Platform.Bsd` | `net10.0` | FreeBSD rc.d / OpenBSD rcctl |
| `StartupManager.Cli` | `net10.0` | Cross-platform `qihang` command line |
| `StartupManager.Gui.Avalonia` | `net10.0` | Cross-platform `qihang-gui` desktop UI (Avalonia) |

- **Windows**: the WPF UI is the default build and needs **Windows 10 1607**; the Avalonia UI and the CLI are also available. .NET 10 does not run on Windows XP / 7 / 8.1; an XP legacy binary would have to be maintained separately.
- **macOS / Linux / BSD**: use the Avalonia `qihang-gui` desktop UI or the `qihang` CLI.

### Desktop UI and CLI

Desktop UI (Avalonia, Windows / Linux / macOS):

```powershell
dotnet run --project src/StartupManager.Gui.Avalonia
```

After publishing as a self-contained single file, Linux / macOS users extract and run `qihang-gui`; Linux needs an X11 or Wayland desktop plus `libice6`, `libsm6`, `libfontconfig1`, `fonts-noto-cjk` and similar.

### CLI

```powershell
qihang list                 # scan the current platform
qihang list --json          # machine-readable output
qihang platform             # platform and OS information

qihang info <id>
qihang enable <id>
qihang disable <id>
qihang start <id>
qihang stop <id>
qihang delete <id>
```

Publish a self-contained single file:

```powershell
dotnet publish src/StartupManager.Cli -c Release -r linux-x64  --self-contained true -p:PublishSingleFile=true -o out/linux
dotnet publish src/StartupManager.Cli -c Release -r osx-arm64  --self-contained true -p:PublishSingleFile=true -o out/macos
dotnet publish src/StartupManager.Cli -c Release -r win-x64    --self-contained true -p:PublishSingleFile=true -o out/windows
```

Changing system-level items on Linux / macOS usually needs `sudo`; Windows needs administrator rights. Protected items (critical services, Apple system plists, tasks under `\Microsoft\`) are refused.

## Privileges

### Windows

The app starts with **standard privileges** by default:

- All items can be viewed, and HKCU startup items can be managed.
- Windows services, HKLM startup items and system-level scheduled tasks require administrator privileges.
- The current privilege level is shown at the bottom left. Click **“Restart as administrator”** to request UAC; after you elevate privileges, all features are unlocked.
- You can also right-click `StartupManager.exe` → **Run as administrator**.

### Linux / macOS / BSD (CLI)

- Scanning needs no elevation, but some units or files may show “unknown” state without it.
- Changing system-level items requires `sudo qihang ...`; without it, write actions report that root is needed.
- User-level items (systemd user units, XDG autostart, Login Items, Homebrew) need no elevation but cannot manage system services.

## Security design

- A built-in protection list covers critical Windows services by default (RpcSs, DcomLaunch, LSM, Winmgmt, EventLog, Schedule, WinDefend, wscsvc and others); it can be edited under Settings → Danger Zone.
- **Refuse deletion of system services** is enabled by default; when disabled, retyping the service name is still required.
- Deleting a Windows service always requires retyping the service name; deleting a system-level scheduled task requires the task name.
- A JSON snapshot is saved to `%LOCALAPPDATA%\StartupManager\Backups` before deletion.
- Operation logs are written to `%LOCALAPPDATA%\StartupManager\Logs`.
- The app never executes commands from startup items automatically; every start/restart must be triggered by the user.
- Everything is processed locally by default; only when AI advice is configured and the user requests an analysis is the current startup item's information sent to the configured model service.
- The cross-platform CLI applies the same protection rules: critical system units, Apple system plists, `/etc/init.d` scripts and package-managed service scripts are always refused.
- Native tools are invoked with argument arrays rather than a concatenated shell string, which avoids injection; only the run-now action for cron / rc.local executes the command the user wrote through `/bin/sh -c`.
- See [SECURITY.en.md](SECURITY.en.md) for how to report vulnerabilities, response times and known boundary cases.

## Running

### Run directly

Download the latest stable version from the **Releases** page on the right, then double-click the file in File Explorer to run it.

**System Requirements:** `Microsoft Windows 10/11 64-bit`

⚠️ Not yet verified whether it can run under the Prism translation layer on Windows on ARM (WOA).

The `release` directory in this repository contains the **win-x64 self-contained single-file build**, so no separate .NET installation is required. On first launch the runtime is extracted, which may take a few seconds. Only a framework-dependent build requires the **.NET 10 Desktop Runtime**.

### Run from source

```powershell
dotnet run --project src/StartupManager/StartupManager.csproj
```

### Build and publish

```powershell
dotnet build StartupManager.slnx -c Release
dotnet publish src/StartupManager/StartupManager.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -o release
```

The self-contained single file uses `IncludeAllContentForSelfExtract=true`, which extracts the runtime to a temporary directory on first launch and avoids a blank WPF window in single-file mode. The published output is still a single `release/StartupManager.exe`. If a blank single-file window occurs, delete `src/StartupManager/bin`, `src/StartupManager/obj` and the old publish directory, then publish again.

### Version and build information (single source of truth)

The app name, version, publisher, copyright, runtime and packaging options all live in **`build/app.props`**. Change that one file; no code or XAML edits are needed:

```xml
<AppDisplayName>启航 · 开机启动管理器</AppDisplayName>
<AppDisplayNameEn>Qihang · Startup Manager</AppDisplayNameEn>
<AppProductName>启航</AppProductName>
<AppProductNameEn>Qihang</AppProductNameEn>
<AppTaglineZh>本地运行，AI 建议可选</AppTaglineZh>
<AppTaglineEn>Local by default, AI advice is opt-in</AppTaglineEn>
<AppAddTaglineZh>脚本、程序或标准 Windows 服务，都可以交给启航托管。</AppAddTaglineZh>
<AppAddTaglineEn>Scripts, programs and standard Windows services can all be managed by Qihang.</AppAddTaglineEn>
<AppReleaseChannel>prerelease</AppReleaseChannel>  <!-- stable / prerelease / dev / nightly -->
<AppVersion>2.0.0</AppVersion>        <!-- point version, without -BUILDYYWW -->
<AppBuildNumber>BUILD2651</AppBuildNumber><!-- stable/prerelease only; YYWW = ISO year/week -->
<AppFileVersion>2.0.0.0</AppFileVersion>  <!-- numeric only -->
<AppCopyright>Copyright © 2026 Xiayue. Apache License 2.0.</AppCopyright>
<AppCompany>Xiayue</AppCompany>
<AppRepositoryUrl>https://github.com/tianyuzpr/startup-manager</AppRepositoryUrl>
<AppMinimumWindows>Windows 10 1607 (build 14393) or later, x64</AppMinimumWindows>
```

### Version naming

| Type | Format | Carries build number |
|---|---|---|
| Stable | `vX.Y.Z-BUILDYYWW` | Yes |
| Pre-release | `vX.Y.0-rcZ-BUILDYYWW` | Yes |
| Nightly | `YYwWWdDZ.NIGHTLY` | No |
| Dev | `YYwWWdDZ` | No |

The automatic build workflow supports both `nightly` and `dev` channels. When calculating that day's Z, it reads existing development tags (`YYwWWdDZ`) and nightly tags (`YYwWWdDZ.NIGHTLY`), takes the highest letter and advances by one. So if `26w46d6a` already exists for the day, the nightly becomes `26w46d6b.NIGHTLY` instead of reusing the same Z.

How it takes effect:

- **Build time:** `StartupManager.csproj` imports the file, so the assembly name, title, product, version, company and copyright come from it, and the version shown in file properties follows automatically. `stable` / `prerelease` append `-BUILDYYWW`; `dev` / `nightly` never carry a build number.
- **Run time:** the same file is embedded as a resource. `Services/AppInfo.cs` reads the assembly information to drive the window title, the sidebar brand, the footer line (`v2.0.0-BUILD2651  ·  Local by default, AI advice is opt-in`), the add dialog heading, elevation messages and the scheduled-task author note.
- After editing, just run `dotnet build` / `dotnet publish` again.

> `<Task version="1.4">` in `Services/ScheduledTaskManager.cs` is the Windows Task Scheduler XML schema version, not the app version. Leave it alone.

## Directory structure

```text
build/app.props          # Version, names, publisher and other build facts (the only file to edit)
src/StartupManager/      # Windows WPF UI (net10.0-windows)
├─ Models/               # Startup-item models and operation requests/results
├─ Services/             # Scanning, actions, registry, services, scheduled tasks, process probing, CSV, protection list
├─ Localization/         # Chinese/English text, LocExtension and runtime switching
├─ Themes/               # LightTheme / DarkTheme resource dictionaries and ThemeManager
├─ Interop/              # SCM/process API P/Invoke
├─ ViewModels/           # Main-window filters and statistics
├─ Dialogs/              # Add startup item, settings and confirmation dialogues
├─ App.xaml              # Global styles and theme-resource entry point
└─ MainWindow.xaml       # Main window
src/StartupManager.Core/               # Cross-platform models, contracts and helpers (net10.0)
src/StartupManager.Core/Ai/            # AI settings and OpenAI / Anthropic / custom requests
src/StartupManager.Platform.Windows/   # Services / registry / Startup folders / scheduled tasks
src/StartupManager.Platform.Linux/     # systemd / SysV / OpenRC / runit / XDG / cron / rc.local
src/StartupManager.Platform.MacOS/     # launchd / Login Items / Homebrew services
src/StartupManager.Platform.Bsd/       # FreeBSD rc.d / OpenBSD rcctl
src/StartupManager.Cli/                # Cross-platform qihang CLI (net10.0)
src/StartupManager.Gui.Avalonia/       # Cross-platform qihang-gui UI (Avalonia)
tools/generate-icon.ps1                # Regenerate the application icon
docs/                                  # Screenshots
```

## Platform capabilities

| Capability | Windows | Linux | macOS | BSD |
| --- | --- | --- | --- | --- |
| Service management | SCM (services and start type) | systemd / SysV / OpenRC / runit | launchd | FreeBSD rc.d / OpenBSD rcctl |
| Logon autostart | Registry Run, Startup folders, scheduled tasks | XDG autostart, systemd user units | launchd LaunchAgents, Login Items | rc.conf, rcctl |
| Boot-time execution | scheduled tasks, services | cron `@reboot`, `/etc/rc.local` | LaunchDaemons | rc.local (FreeBSD) |
| Enable / disable | ✅ | ✅ (systemd, init, XDG) | ✅ (launchd, Login Items) | ✅ (rc.conf, rcctl) |
| Start / stop | ✅ | ✅ (systemd, init, XDG) | ✅ (launchd, Homebrew) | ✅ (rc.d, rcctl) |
| Delete | ✅ | only admin-added systemd units and user-level XDG entries | only custom plists under Library | ❌ package-managed |
| Protection | critical services, tasks under `\Microsoft\` | critical systemd units | Apple plists under `/System` | critical rc.d services |

The `qihang list` ID prefix shows where an item came from:

```text
service:<name>             Windows service
registry:Hive:key:name     Windows registry Run
task:<full path>           Windows scheduled task
systemd:<unit>             systemd system service
systemd-user:<unit>        systemd user service
init:<name>                SysV / OpenRC / runit
xdg:user|system:<file>     XDG autostart
cron:user|sys:<hash>       cron @reboot
rclocal:<hash>             rc.local
launchd:<label>            macOS launchd
loginitem:<name>           macOS Login Item
brew:<name>                Homebrew services
freebsd-rc:<name>          FreeBSD rc.d
openbsd-rcctl:<name>       OpenBSD rcctl
```

## Technical implementation

- .NET 10 + WPF, with no third-party UI framework.
- Theme system: `Themes/LightTheme.xaml` and `Themes/DarkTheme.xaml` maintain identical resource keys, and every UI colour is referenced through `DynamicResource`; switching only replaces the theme dictionary in `Application.Resources.MergedDictionaries`. `ThemeMode.System` reads `AppsUseLightTheme` and listens for system preference changes.
- Localisation system: `Localization/LocalizationManager.cs` maintains Chinese source strings and their British English mappings, while `LocExtension` lets XAML bind through `{loc:Loc ...}` to an indexer, so every binding updates immediately when the language changes; the preference is stored in `%LOCALAPPDATA%\StartupManager\language.json`.
- System-service protection: `Services/SystemServiceProtection.cs` initialises the default list and writes it to `%LOCALAPPDATA%\StartupManager\protection.json` when Danger Zone settings are saved; both `ManagedEntry.CanDelete` and the delete action check the “Refuse deletion of system services” setting.
- Service control uses `advapi32.dll` P/Invoke (OpenSCManager/OpenService/StartService/ControlService/DeleteService/CreateService).
- Enable/disable: the registry and Startup folder use `Explorer\StartupApproved`, scheduled tasks use `IRegisteredTask.Enabled`, and services use `ChangeServiceConfig`. The original service startup type is saved in `%LOCALAPPDATA%\StartupManager\service-start-types.json`.
- Process command lines are obtained through `System.Management`'s `Win32_Process` for script startup items' runtime state and process matching.
- Scheduled tasks are read and controlled through Task Scheduler COM (`Schedule.Service`), and SYSTEM boot tasks are created through `schtasks.exe /Create /XML`.
- Shortcuts are resolved through `WScript.Shell` COM.
- PowerShell hosts are detected by `Services/PowerShellHostDetector.cs`, which scans installation directories, PATH and the current user's WindowsApps alias, and reads the host version; the selected host is used when creating the startup item.
- CSV export is implemented by `Services/CsvExporter.cs` using `UTF8Encoding(encoderShouldEmitUTF8Identifier: true)`.

## Known limitations

- Kernel drivers are not managed; only Win32 services are supported.
- Windows service display names and descriptions come from the operating system and may still appear in the system language in the English interface; the app's own labels, buttons and prompts do switch.
- The Danger Zone controls deletion protection only; it never stops or disables a service, and disabling “Refuse deletion” still requires retyping the service name.
- Tasks that use a COM Handler can only be displayed and deleted; they cannot be run directly from this tool.
- `RunOnce` and Group Policy startup items cannot be reliably disabled through StartupApproved; the UI disables the action and explains why.
- Disabling a service only changes its startup type; a currently running process is not ended immediately.
- Runtime state depends on process path/command-line matching. Scripts wrapped by a custom launcher may not be recognised accurately.
- Deleting a Windows service is permanent; critical services are protected, but confirm before deleting any non-critical service.
- The interface is available in Simplified Chinese and British English and can be switched in Settings.
- The Windows WPF UI requires Windows 10 1607 or later; macOS / Linux / BSD are managed through the `qihang` CLI, with a cross-platform GUI planned for a later release.
- System-level changes on Linux / macOS / BSD usually require `root` / `sudo`; without elevation the CLI is read-only and write actions report that root is needed.
- Platform coverage is best-effort: non-systemd distributions may only expose a subset of SysV / OpenRC / runit entries, `/etc/rc.local` only recognises commands that are not commented out for other reasons, and custom init setups or non-standard paths are not scanned.
- Binary launchd plists rely on `plutil` to convert to XML; without it the item only shows its file name.
- Windows scheduled tasks are enumerated through PowerShell and take a few seconds on large systems; only boot and logon triggers are kept.
- The Windows GUI and the CLI currently use two separate Windows implementations that have not been merged, so behaviour should be read from each document.

## Contributing

- Read [CONTRIBUTING.en.md](CONTRIBUTING.en.md) before opening issues or sending changes.
- Participation in discussions is governed by [CODE_OF_CONDUCT.en.md](CODE_OF_CONDUCT.en.md).
- Report vulnerabilities privately as described in [SECURITY.en.md](SECURITY.en.md); do not open a public issue.
