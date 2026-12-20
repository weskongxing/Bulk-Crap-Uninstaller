# Optional Upstream Reference & Backend Sync Guide

**Fluent Uninstaller (`FU`) v0.7.8** (`https://github.com/weskongxing/Bulk-Crap-Uninstaller`) is an **independent WinUI 3 (Windows 11 Fluent Design)** application (`FluentUninstaller.exe`) derived under the Apache 2.0 license from the original Bulk Crap Uninstaller backend engines.

All legacy WinForms (`System.Windows.Forms`), `ObjectListView`, `NBug_custom`, `NetSettingBinder`, and community Rating features have been permanently removed, while the core C# backend engines (`UninstallTools`, `KlocTools`, `HelperTools`, `BCU-console`, CLI helpers, and `UninstallerAutomatizer/Automation`) remain at their original directory layout and namespaces.

> **Independent Project Note**: Fluent Uninstaller does **not** track or merge upstream automatically. `tools/sync-upstream-backend.ps1` is provided solely as an **optional reference / selective cherry-pick utility** in case maintainers ever wish to inspect or selectively pull upstream backend scanner fixes or localization updates without affecting `BulkCrapUninstaller.Application`, `BulkCrapUninstaller.WinUI`, or `source/Languages/Application/`.

---

## 1. Decoupled Repository Architecture

```mermaid
flowchart TD
    subgraph UpstreamLayer["Upstream-Synced Backend Layer (original paths & namespaces)"]
        UT["source/UninstallTools\n(excluding Controls/ & Dialogs/)"]
        KT["source/KlocTools\n(excluding Controls/, Sorters/, WinForms Forms/, WinForms extensions)"]
        HT["source/HelperTools"]
        CLI["source/BCU-console"]
        PSP["source/PortableSettingsProvider"]
        HELP["5 CLI Helpers:\nStoreAppHelper, SteamHelper, OculusHelper,\nWinUpdateHelper, ScriptHelper"]
        AUTO["source/UninstallerAutomatizer/\nAutomation/ & Extensions/"]
        LNCH["source/BCU-launcher"]
    end

    subgraph HybridLayer["Thinly-Adapted Sub-Apps (manual review on upstream changes)"]
        UNIV["source/UniversalUninstaller\n(headless /Q delete + delegates UI to FluentUninstaller.exe)"]
        AUTO_HOST["source/UninstallerAutomatizer/Program.cs\n(headless NamedPipe bridge to FluentUninstaller.exe)"]
        STM["source/SimpleTreeMap\n(pure layout math engine, WinForms control removed)"]
    end

    subgraph ForkLayer["Independent Application & WinUI 3 Layer (NEVER auto-modified)"]
        APP["source/BulkCrapUninstaller.Application\n(pure .NET 8 Services, ViewModels, Abstractions)"]
        LANG_APP["source/Languages/Application\n(Localisable & UiStrings 22-lang .resx)"]
        WINUI["source/BulkCrapUninstaller.WinUI\n(sole WinUI 3 Unpackaged host -> FluentUninstaller.exe)"]
        TESTS["source/BulkCrapUninstallerTests\n(decoupling & parity test suite)"]
        DEVOPS["tools/sync-upstream-backend.ps1, docs/UPSTREAM_SYNC.md,\npublish.bat, .github/workflows/ci.yaml"]
    end

    WINUI --> APP
    WINUI --> STM
    APP --> UT
    APP --> KT
    APP --> PSP
    UT --> KT
    UT -. "CLI stdout" .-> HELP
    UT -. "CLI / NamedPipe" .-> AUTO
    UT -. "CLI" .-> UNIV
    UNIV -. "interactive UI" .-> WINUI
    AUTO_HOST -. "NamedPipe UI" .-> WINUI
    CLI --> UT
    LNCH --> WINUI
    TESTS --> APP
    TESTS --> UT
    TESTS --> KT
```

### Why Merge Conflicts Stay Minimal

1. **Zero business-file edits in `UninstallTools`**: `source/KlocTools/Forms/Tools/PremadeDialogs.cs` is preserved as a **zero-WinForms static callback dispatcher** (`ErrorHandler`, `ErrorMessageHandler`, `SendErrorAction`) wired by `BulkCrapUninstaller.WinUI` at startup. Because the method signatures stay intact, core `UninstallTools` files (`ApplicationUninstallerFactory.cs`, `JunkManager.cs`, `FactoryTools.cs`, `RunProcessJunk.cs`, `StartupEntryFactory.cs`, `TaskEntry.cs`, `NoWayToUninstallException.cs`) remain unmodified from upstream.
2. **Icon extraction without WinForms**: `KlocTools` and `UninstallTools` reference `System.Drawing.Common` explicitly with `<UseWindowsForms>` removed globally. Upstream icon getters and `ApplicationUninstallerEntry.IconBitmap` stay compatible while the WinUI layer converts icons to `BitmapImage` via `IIconProvider`.
3. **Single WinUI 3 host**: `BulkCrapUninstaller.WinUI` (`FluentUninstaller.exe`) is the only project emitting PRI resources. Interactive UI for `/sm` (`StartupManager`), `--universal-uninstaller`, and `--automatizer-ui <pipe>` is routed inside `FluentUninstaller.exe`, keeping CLI helpers and `UninstallerAutomatizer/Automation` pure backend code.

---

## 2. Exact Ownership & Sync Boundaries

| Path | Category | Sync Behavior | Notes |
| :--- | :--- | :--- | :--- |
| `source/UninstallTools/` | Upstream Backend | **Auto 3-way merged** | Excludes `Controls/` and `Dialogs/`. `UninstallTools.csproj` is locally adapted (removed `ObjectListView`, added `System.Drawing.Common`, links `source/Languages/UninstallTools/`). Language `.resx` files remap automatically into `source/Languages/UninstallTools/`. |
| `source/KlocTools/` | Upstream Backend | **Auto 3-way merged** | Excludes `Controls/`, `Sorters/`, all of `Forms/` except `Forms/Tools/Buttons*.resx` & `Buttons.Designer.cs`, plus deleted WinForms extensions/subsystems. `KlocTools.csproj`, `Tools/SleepControls.cs`, and `Tools/WindowsTools.cs` are locally adapted; `Forms/Tools/PremadeDialogs.cs` is manual-review only. Language `.resx` files remap automatically into `source/Languages/KlocTools/`. |
| `source/HelperTools/` | Upstream Backend | **Auto 3-way merged** | Shared helpers (`ResultWin32`, `LogWriter`). |
| `source/BCU-console/` | Upstream Backend | **Auto 3-way merged** | Headless CLI front-end. |
| `source/StoreAppHelper/` | Upstream Backend | **Auto 3-way merged** | Independent UWP/AppX CLI helper. |
| `source/SteamHelper/` | Upstream Backend | **Auto 3-way merged** | Independent Steam CLI helper. |
| `source/OculusHelper/` | Upstream Backend | **Auto 3-way merged** | Independent Oculus CLI helper. |
| `source/WinUpdateHelper/` | Upstream Backend | **Auto 3-way merged** | Independent Windows Update CLI helper. |
| `source/ScriptHelper/` | Upstream Backend | **Auto 3-way merged** | Independent Tweaks/Script CLI helper. |
| `source/PortableSettingsProvider/` | Upstream Backend | **Auto 3-way merged** | Portable XML settings provider (`PortableSettingsProvider.cs` is locally adapted to remove `System.Windows.Forms`). |
| `source/UninstallerAutomatizer/Automation/` | Upstream Backend | **Auto 3-way merged** | UIA3 automation engine (`AutomatedUninstallManager`, `UninstallHandler`). |
| `source/UninstallerAutomatizer/Extensions/` | Upstream Backend | **Auto 3-way merged** | UIA3 element extensions. |
| `source/BCU-launcher/` | Upstream Backend | **Auto 3-way merged** | Win32 architecture launcher (`BCU-launcher.rc` / `.vcxproj` icon path is locally adapted). |
| `source/BulkCrapUninstaller/Functions/` | Upstream Logic Reference | **Checklist report only** | Permanently deleted on this fork. New upstream commits are listed with file mappings to `source/BulkCrapUninstaller.Application/` for manual porting. |
| `source/UniversalUninstaller/`, `source/UninstallerAutomatizer/Program.cs`, `source/SimpleTreeMap/`, `source/Directory.Build.props` | Hybrid / Infra | **Informational only** | Reported if changed upstream; review and cherry-pick manually so headless / WinUI adaptations are preserved. |
| `source/BulkCrapUninstaller.Application/` | Fork-Owned | **Never touched** | Pure .NET 8 ViewModels, Services, Abstractions, Settings. |
| `source/Languages/Application/` | Fork-Owned | **Never touched** | Consolidated 22-language `Localisable*.resx` & `UiStrings*.resx` for the Application/WinUI layer. |
| `source/Languages/{UninstallTools,KlocTools,UninstallerAutomatizer,UniversalUninstaller}/` | Upstream Backend (Remapped) | **Auto 3-way merged (remapped)** | Consolidated backend language `.resx` files; upstream edits at legacy project paths are automatically mapped here by `tools/sync-upstream-backend.ps1`. |
| `source/BulkCrapUninstaller.WinUI/` | Independent App | **Never touched** | WinUI 3 Fluent Design Unpackaged host (`FluentUninstaller.exe`). |
| `source/BulkCrapUninstallerTests/` | Fork-Owned | **Never touched** | Unit, decoupling, and feature-parity test suite. |
| `source/BulkCrapUninstaller/`, `source/ObjectListView/`, `source/NBug_custom/`, `source/NetSettingBinder/`, `source/SimpleTreeMapTests/` | Deleted Legacy UI | **Never restored** | Permanently removed to guarantee zero WinForms / legacy GUI remnants. |

### Unified Language Folder (`source/Languages/`) Path Remapping

All `.resx` localization files across the repository are consolidated into `source/Languages/<Project>/` while keeping original `ResourceManager` manifest names and `.Designer.cs` classes intact. During sync, `tools/sync-upstream-backend.ps1` automatically remaps upstream backend `.resx` paths to their consolidated local destinations:

| Upstream Path Pattern | Consolidated Local Destination |
| :--- | :--- |
| `source/UninstallTools/Properties/Localisation*.resx` | `source/Languages/UninstallTools/` |
| `source/KlocTools/Properties/Localisation*.resx` | `source/Languages/KlocTools/` |
| `source/KlocTools/Resources/CommonStrings*.resx` *(and `Properties/CommonStrings*.resx`)* | `source/Languages/KlocTools/` |
| `source/KlocTools/Forms/Tools/Buttons*.resx` | `source/Languages/KlocTools/` |
| `source/UninstallerAutomatizer/Properties/Localization*.resx` | `source/Languages/UninstallerAutomatizer/` |
| `source/UniversalUninstaller/Properties/Localisation*.resx` | `source/Languages/UniversalUninstaller/` |

`source/Languages/Application/` (`Localisable*.resx` and `UiStrings*.resx`) is strictly fork-owned and never modified by upstream sync.

---

## 3. Step-by-Step Upstream Sync Workflow

All commands below work in **Windows PowerShell 5.1** (as well as PowerShell 7+) from the repository root.

### Step 1: Verify the `upstream` Remote

```powershell
git remote -v
```

If `upstream` is not configured yet, add it:

```powershell
git remote add upstream https://github.com/BCUninstaller/Bulk-Crap-Uninstaller.git
```

> **Windows SSL / Corporate Proxy Note**: If `git fetch upstream` fails with an OpenSSL certificate verification error on Windows, use Windows Schannel:
>
> ```powershell
> git -c http.sslBackend=schannel fetch upstream
> # Or persist it for this repository:
> git config http.sslBackend schannel
> ```
>
> `tools\sync-upstream-backend.ps1` automatically detects SSL/TLS errors during `git fetch` and retries once with `-c http.sslBackend=schannel`.

### Step 2: Preview Changes with `-DryRun`

Always preview first — `-DryRun` fetches upstream, computes the exact file plan, and generates the `Functions/` checklist without modifying any file:

```powershell
.\tools\sync-upstream-backend.ps1 -DryRun
```

To save the preview and `Functions/` checklist as a Markdown file:

```powershell
.\tools\sync-upstream-backend.ps1 -DryRun -ReportPath bin\upstream-sync-report.md
```

To target a different branch or tag (for example a release tag):

```powershell
.\tools\sync-upstream-backend.ps1 -DryRun -UpstreamRef upstream/v6.4
```

### Step 3: Run the Selective 3-Way Backend Sync

Ensure your working tree has no uncommitted tracked changes (`git status`), then run:

```powershell
.\tools\sync-upstream-backend.ps1 -ReportPath bin\upstream-sync-report.md
```

What the script performs automatically:
1. Fetches `upstream` (with Schannel fallback if SSL fails).
2. Computes the baseline commit from `tools/.upstream-sync-state` (if present from a prior sync) or `git merge-base HEAD <UpstreamRef>`.
3. Performs a **3-way merge (`git merge-file`)** for every modified whitelisted backend file, preserving local WinForms-free adaptations while cleanly applying upstream patches.
4. Skips deleted WinForms UI folders/files and refuses to resurrect files that were intentionally deleted locally.
5. Prints and optionally saves the **`source/BulkCrapUninstaller/Functions/` diff review checklist**.
6. Runs the **zero-WinForms static check** across `source/` (`*.cs`, `*.csproj`, `*.props`).
7. Builds `BulkCrapUninstallerTests.csproj` with Visual Studio MSBuild (required because `UninstallTools.csproj` retains upstream `<COMReference Include="Scripting">`) and runs `dotnet test ... --no-build`.
8. Updates `tools/.upstream-sync-state` with the synced upstream SHA when the sync completes cleanly.

### Step 4: Resolve Any 3-Way Merge Conflicts

If a file was modified both upstream and locally (most commonly `UninstallTools.csproj`, `KlocTools.csproj`, `SleepControls.cs`, `WindowsTools.cs`, or `BCU-launcher.rc`), the script exits with code `2` and lists each conflicted file with standard Git conflict markers (`<<<<<<<`, `=======`, `>>>>>>>`).

When resolving conflicts in locally-adapted files, preserve these invariants:
- `UninstallTools.csproj`: No `ObjectListView` project reference; keep `System.Drawing.Common` package reference and `<EmbeddedResource>` links to `..\Languages\UninstallTools\`.
- `KlocTools.csproj`: No `<UseWindowsForms>`; keep `System.Drawing.Common` package reference and `<EmbeddedResource>` links to `..\Languages\KlocTools\`.
- `KlocTools/Tools/SleepControls.cs`: Keep `powrprof.dll` `SetSuspendState` P/Invoke (no `System.Windows.Forms.Application`).
- `KlocTools/Tools/WindowsTools.cs`: Keep `IntPtr hWnd` `FlashWindowEx` overload (no `Form` parameter).
- `PortableSettingsProvider/PortableSettingsProvider.cs`: Keep `AppContext.BaseDirectory` / `Environment.ProcessPath` (no `System.Windows.Forms.Application.ExecutablePath`).
- `BCU-launcher/BCU-launcher.rc` & `BCU-launcher.vcxproj`: Keep the icon path pointing to the fork's `logo.ico` (not the deleted `source/BulkCrapUninstaller/` folder).

### Step 5: Review & Port `source/BulkCrapUninstaller/Functions/` Changes

If the script reports new upstream commits under `source/BulkCrapUninstaller/Functions/`, inspect the upstream diff:

```powershell
git diff <base-sha>..<upstream-sha> -- source/BulkCrapUninstaller/Functions/
```

Port applicable pure business logic fixes into `source/BulkCrapUninstaller.Application/` using this mapping:

| Upstream File (`source/BulkCrapUninstaller/Functions/...`) | Fork Destination (`source/BulkCrapUninstaller.Application/...`) |
| :--- | :--- |
| `AppUninstaller.cs` | `Services/UninstallWorkflowService.cs`, `Services/ProcessInspectorService.cs`, `Services/JunkCleanupService.cs` |
| `AppPropertiesGatherer.cs` | `Services/AppPropertiesService.cs` |
| `ApplicationList/CertificateCache.cs` | `Services/CertificateVerificationService.cs` (or `CertificateCache.cs`) |
| `ApplicationList/UninstallerListPostProcesser.cs` | `Services/CertificateVerificationService.cs` |
| `ApplicationList/UninstallerListConfigurator.cs` | `Services/ApplicationFilterService.cs` |
| `ApplicationList/ListViewDelegates.cs`, `ApplicationListConstants.cs` | `Services/ApplicationPresentationMapper.cs` |
| `Ratings/*` | *(Removed in Fluent Uninstaller — ignore upstream rating changes)* |
| `Tracking/*` | `Services/UpdateCheckService.cs` *(points to `weskongxing/Bulk-Crap-Uninstaller` releases API)* |
| `OnlineSearchTools.cs`, `StartupArgumentTools.cs` | `Services/ExportService.cs` (and related helper services) |
| `CultureConfigurator.cs` | `Localization/LocalizationService.cs` |
| `MessageBoxes.cs` | `Abstractions/IDialogService.cs` (and WinUI dialog service) |

### Step 6: Verify Zero-WinForms, Full Build, and Tests

After resolving conflicts or porting `Functions/` updates, run the full verification commands:

```powershell
# 1. Zero-WinForms static check (must return 0 matches)
Get-ChildItem source -Recurse -File |
    Where-Object { (@('.cs', '.csproj', '.props') -contains $_.Extension.ToLowerInvariant()) -and ($_.FullName -notmatch '[\\/](obj|bin)[\\/]') } |
    Select-String -Pattern 'System\.Windows\.Forms|UseWindowsForms|BrightIdeasSoftware|ObjectListView|NBug|NetSettingBinder'

# 2. Full x64 Release build (use Visual Studio MSBuild because UninstallTools.csproj has upstream COMReference "Scripting")
msbuild source\BulkCrapUninstaller.sln /restore /t:Build /m /p:Configuration=Release /p:Platform=x64 /verbosity:minimal

# 3. Build test project with MSBuild and run full automated test suite (--no-build)
msbuild source\BulkCrapUninstallerTests\BulkCrapUninstallerTests.csproj /restore /t:Build /m /p:Configuration=Release /p:Platform=x64 /verbosity:minimal
dotnet test source\BulkCrapUninstallerTests\BulkCrapUninstallerTests.csproj -c Release -p:Platform=x64 --no-build
```

### Step 7: Commit the Sync

Record the synced upstream short SHA in the commit message (and include `tools/.upstream-sync-state` if updated):

```powershell
git status
git add -A
git commit -m "sync: merge upstream backend (<upstream-short-sha>)"
```

---

## 4. Script Reference & Common Flags

| Parameter | Default | Description |
| :--- | :--- | :--- |
| `-UpstreamRef` | `upstream/master` | Target upstream ref, branch, or tag to sync from. |
| `-UpstreamRemote` | Derived from `UpstreamRef` | Git remote name to fetch. |
| `-BaseRef` | `tools/.upstream-sync-state` or `git merge-base` | Override the baseline commit used for 3-way merge and checklist generation. |
| `-DryRun` | `false` | Preview actions and generate checklist without modifying any files. |
| `-SkipFetch` | `false` | Skip `git fetch` (use already-fetched local refs). |
| `-SkipTests` | `false` | Skip `dotnet test` (zero-WinForms static check still runs). |
| `-ReportPath` | *(none)* | Write a Markdown summary + `Functions/` review checklist to this file path. |
| `-Configuration` | `Release` | Build/test configuration (`Debug` or `Release`). |
| `-Platform` | `x64` | Build/test platform (`x64` or `ARM64`). |

---

## 5. Troubleshooting

- **Sync fails with exit code 3 (Zero-WinForms violation)**: Upstream likely introduced a `using System.Windows.Forms;` or WinForms type into a synced backend file. Remove or abstract that reference (for example through `PremadeDialogs` or P/Invoke), re-run the static check, and add/keep a note in this guide if it becomes a locally-adapted file.
- **Working tree dirty error**: Commit or `git stash` local edits before running a live sync, or use `-DryRun` to inspect changes first.
- **Offline / repeated dry-run**: Fetch once, then run `.\tools\sync-upstream-backend.ps1 -DryRun -SkipFetch`.
- **Re-syncing from a specific historical commit**: Pass `-BaseRef <commit-sha>` to override `tools/.upstream-sync-state` and `git merge-base`.
