# ExplorerTabs

Make Windows 11 File Explorer behave like a browser: every folder that would open in a **new window** opens as a **new tab** in the Explorer window you already have.

Works for anything that opens a folder: "Open in File Explorer" in apps, "Show in folder" in browsers, desktop folders, `Win+E`, `explorer.exe <path>`, and so on. If the new window had a file selected (for example "Show in folder"), that file is selected in the new tab too.

## Usage

1. Download `ExplorerTabs.exe` from [Releases](../../releases), or build it yourself (see below).
2. Run it. A File Explorer icon appears in the system tray.
3. Open folders as usual. The first Explorer window opens normally; later ones become its tabs.

| Action | How |
| --- | --- |
| Keep a folder as its own window | Hold **Shift** while it opens |
| Pause / resume | Right-click the tray icon → **Pause** |
| Start automatically when you sign in | Right-click the tray icon → **Start with Windows** (click again to turn off) |
| Quit | Right-click the tray icon → **Exit** |

Put `ExplorerTabs.exe` in a permanent folder (for example `%LOCALAPPDATA%\Programs\ExplorerTabs`) before turning on **Start with Windows**: the option remembers the exe's current location. It adds a per-user entry to `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`; no admin rights needed.

A log of each merge is written to `ExplorerTabs.log` next to the exe.

## How it works

- `SetWinEventHook(EVENT_OBJECT_SHOW)` watches for new top-level `CabinetWClass` (File Explorer) windows.
- The new window is hidden immediately, and its folder and selection are read through the `Shell.Application` COM object.
- Explorer's internal new-tab command (`WM_COMMAND 0xA21B`, same as Ctrl+T) is sent to the existing window; the new tab is navigated to the folder with `Navigate2`, and the selection is restored with `SelectItem`.
- The separate window is closed. If any step fails, the original window is shown again, so a folder never disappears.

## Build

No SDK needed; the C# compiler that ships with Windows (.NET Framework 4.x) is enough:

```powershell
& C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /optimize /out:ExplorerTabs.exe /r:Microsoft.CSharp.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll ExplorerTabs.cs
```

## Requirements

Windows 11 with tabbed File Explorer (22H2 or later).

## License

[MIT](LICENSE)
