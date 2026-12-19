# ExplorerTabs

Make Windows 11 File Explorer behave like a browser: every folder that would open in a **new window** opens as a **new tab** in the Explorer window you already have.

![Folders opened from other apps land as new tabs in one Explorer window, including "Show in folder" with the file selected](docs/demo.gif)

*Three folders opened the way apps open them (`explorer.exe <folder>` and "Show in folder"): each one arrives as a new tab instead of a new window, and notepad.exe stays selected.*

Works for anything that opens a folder: "Open in File Explorer" in apps, "Show in folder" in browsers, desktop folders, `Win+E`, `explorer.exe <path>`, and so on. If the new window had a file selected (for example "Show in folder"), that file is selected in the new tab too. The new window is hidden the moment it is created, so nothing flickers.

**Continue where you left off:** your open tabs are remembered. Close Explorer, open it again later (even after a restart), and all your tabs come back, like a browser restoring its session. If you opened a specific folder, it is added as the newest tab after the restored ones. Folders you closed are listed under **Recently closed** in the tray menu.

## Install

1. Download **`ExplorerTabsSetup.exe`** from the [latest release](../../releases/latest).
2. Double-click it and press **Install**. No admin rights needed; it installs for your account only.

   <img src="docs/setup.png" alt="ExplorerTabs Setup window with options Start with Windows, Add to Start menu, Start ExplorerTabs now" width="420">

3. A File Explorer icon appears in the system tray (it may be under the **^** arrow). Open folders as usual: the first Explorer window opens normally, later ones become its tabs.

> **"Windows protected your PC"?** The installer isn't code-signed, so SmartScreen may warn you. Click **More info → Run anyway**. The full source is in this repo if you prefer to [build it yourself](#build).

Setup adds a Start menu shortcut and (optionally) starts ExplorerTabs with Windows. To update, run a newer `ExplorerTabsSetup.exe` over the old one; your saved tabs are kept.

**Uninstall:** Settings → Apps → Installed apps → **ExplorerTabs** → Uninstall. This removes the app, its startup entry, shortcut, settings and saved tabs.

**Portable instead:** download `ExplorerTabs.exe` from the same release and run it from any folder.

**Silent install** (for scripts): `ExplorerTabsSetup.exe /silent`

## Usage

| Action | How |
| --- | --- |
| Keep a folder as its own window | Hold **Shift** while it opens |
| Pause / resume | Right-click the tray icon → **Pause** |
| Turn tab restore on/off | Right-click the tray icon → **Restore tabs when Explorer opens** |
| Reopen a closed folder | Right-click the tray icon → **Recently closed** → pick a folder |
| Start automatically when you sign in | Right-click the tray icon → **Start with Windows** (click again to turn off) |
| Quit | Right-click the tray icon → **Exit** |

If you use the portable exe, put it in a permanent folder before turning on **Start with Windows**: the option remembers the exe's current location. It adds a per-user entry to `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`; no admin rights needed.

Next to the exe, `session.txt` holds your open tabs, `recent.txt` the recently closed folders, and `ExplorerTabs.log` a log of each merge and restore.

## How it works

- `SetWinEventHook(EVENT_OBJECT_CREATE…SHOW)` watches for new top-level `CabinetWClass` (File Explorer) windows.
- The new window is made transparent and hidden the moment it is created, and its folder and selection are read through the `Shell.Application` COM object.
- Explorer's internal new-tab command (`WM_COMMAND 0xA21B`, same as Ctrl+T) is sent to the existing window; the new tab is navigated to the folder with `Navigate2`, and the selection is restored with `SelectItem`.
- The separate window is closed. If any step fails, the original window is shown again, so a folder never disappears.
- Once a second, the folders of all open tabs are saved. When the first Explorer window opens after all were closed, the saved tabs are reopened in it with the same new-tab command. Deleted folders and missing drives are skipped.

## Build

No SDK needed; the C# compiler that ships with Windows (.NET Framework 4.x) is enough:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This creates `dist\ExplorerTabs.exe` (the app) and `dist\ExplorerTabsSetup.exe` (the installer, with the app embedded). The source is `ExplorerTabs.cs` and `Setup.cs`; the version number lives in `AppInfo.Version` in `ExplorerTabs.cs` and `AssemblyFileVersion` in `Setup.cs`.

## Requirements

Windows 11 with tabbed File Explorer (22H2 or later).

## License

[MIT](LICENSE)
