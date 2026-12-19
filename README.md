# ExplorerTabs

**Stop drowning in File Explorer windows.** ExplorerTabs makes File Explorer work like your web browser: folders open as **tabs** in one window, and your tabs are **saved** for next time.

![Folders opened from other apps land as new tabs in one Explorer window](docs/demo.gif)

## The problem

On Windows, every time an app opens a folder, you get **another Explorer window**:

- you click "Show in folder" in your browser → new window
- an app says "Open in File Explorer" → new window
- you double-click a folder on the desktop → new window

After a while your taskbar is full of Explorer windows.

## What ExplorerTabs does

| Without ExplorerTabs | With ExplorerTabs |
| --- | --- |
| Every folder opens a **new window** | Every folder opens as a **new tab** in your existing window |
| Close Explorer and your folders are **gone** | Close Explorer and your tabs **come back** next time |
| Closed a folder by mistake? Find it again yourself | Press **Ctrl+Shift+T** to get it back, like in a browser |
| Open a folder that's already open → a **second copy** | You're taken to the tab where it's **already open** |
| | **Drag a tab out** of the window and it becomes its own window, like in a browser |

It's like **Chrome or Brave**, but for your folders.

## How to install (1 minute)

1. **Download** `ExplorerTabsSetup.exe` from the [latest release](../../releases/latest).
2. **Double-click** it and press **Install**.

   <img src="docs/setup.png" alt="ExplorerTabs Setup window" width="420">

3. **Done.** A small folder icon appears in the bottom-right corner of your screen (the system tray; it may be hidden under the **^** arrow). Just use your PC as usual.

> **Windows says "Windows protected your PC"?** That's normal for small free apps that don't have a (paid) code-signing certificate. Click **More info**, then **Run anyway**.

No admin password needed. It only installs for you, not other users on the PC.

## How to use it

You don't need to do anything. Open folders the way you always do, and they show up as tabs.

Want more control? **Right-click the folder icon** in the tray:

| Menu option | What it does |
| --- | --- |
| **Pause** | Stop turning windows into tabs (click again to resume) |
| **Restore tabs when Explorer opens** | Turn the "bring my tabs back" feature on or off |
| **Switch to a folder's tab if it's already open** | Turn off if you'd rather get a second tab of the same folder |
| **Tabs dragged out of a window get their own window** | Turn off to have dragged-out tabs join your main window again |
| **Recently closed** | Reopen a folder you closed (the newest one is what **Ctrl+Shift+T** brings back) |
| **Start with Windows** | Start ExplorerTabs automatically when you turn on your PC |
| **Exit** | Close ExplorerTabs |

**Tip:** closed a tab by mistake? Press **Ctrl+Shift+T** while File Explorer is open, just like in Chrome or Brave. Press it again to bring back the one before.

**Tip:** want one folder in its own separate window? Hold **Shift** while you open it, or drag its tab out of the window.

**Tip:** your tabs come back fastest when File Explorer opens to **This PC**. In File Explorer, click **...** → **Options**, set **Open File Explorer to** to **This PC**, and press **OK**. (On "Home", every tab first loads your recent files, which takes a little longer.)

## Update or uninstall

- **Update:** download the newest `ExplorerTabsSetup.exe` and run it. Your saved tabs are kept.
- **Uninstall:** open **Settings → Apps → Installed apps**, find **ExplorerTabs**, click **Uninstall**. Everything is removed.
- **Or use the uninstaller:** download `ExplorerTabsUninstall.exe` from the [latest release](../../releases/latest), double-click it and press **Yes**.

## Questions

**Is it safe?** Yes. It's free and open source: all the code is right here for anyone to read. It doesn't connect to the internet and doesn't collect anything.

**Does it work on Windows 10?** No. It needs Windows 11, because Explorer tabs only exist there (version 22H2 or newer).

**Do I have to install it?** No. You can download `ExplorerTabs.exe` from the same release page and just run it.

---

## For developers

<details>
<summary><b>How it works under the hood</b></summary>

- `SetWinEventHook(EVENT_OBJECT_CREATE…SHOW)` watches for new top-level `CabinetWClass` (File Explorer) windows.
- The new window is made transparent and hidden the moment it is created, and its folder and selection are read through the `Shell.Application` COM object.
- Explorer's internal new-tab command (`WM_COMMAND 0xA21B`, same as Ctrl+T) is sent to the existing window; the new tab is navigated to the folder with `Navigate2`, and the selection is restored with `SelectItem`.
- The separate window is closed. If any step fails, the original window is shown again, so a folder never disappears.
- If the folder is already open in a tab, that tab is activated instead: each tab's `ShellTabWindowClass` window comes from `IShellBrowser::GetWindow`, the tab is clicked through UI Automation (`SelectionItemPattern` on the tab strip's `TabItem`), and the switch is confirmed by checking which tab window is now on top.
- **Ctrl+Shift+T** is caught by a low-level keyboard hook (`WH_KEYBOARD_LL`) only while an Explorer window is in front; everywhere else the key passes through untouched.
- Explorer opens a tab dragged out of its window in a new window by itself. A low-level mouse hook (`WH_MOUSE_LL`) notes left-button drags that start in an Explorer window's tab strip (its `Microsoft.UI.Content.DesktopChildSiteBridge` child), and a new Explorer window that appears during such a drag, or within 2 seconds after it, is left as its own window instead of being merged back. Both hooks run on their own thread, so the app can never make input lag.
- Once a second, the folders of all open tabs are saved. When the first Explorer window opens after all were closed, the saved tabs are reopened in it with the same new-tab command. Deleted folders and missing drives are skipped.

Files next to the exe: `session.txt` (open tabs), `recent.txt` (recently closed), `ExplorerTabs.log` (what happened and when). Settings live in `HKCU\Software\ExplorerTabs`; "Start with Windows" uses `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.

</details>

<details>
<summary><b>Build it yourself</b></summary>

No SDK needed; the C# compiler that ships with Windows (.NET Framework 4.x) is enough:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This creates `dist\ExplorerTabs.exe` (the app), `dist\ExplorerTabsSetup.exe` (the installer, with the app embedded) and `dist\ExplorerTabsUninstall.exe` (the same installer file; a name containing "Uninstall" makes it uninstall). The source is `ExplorerTabs.cs` and `Setup.cs`; the version number lives in `AppInfo.Version` in `ExplorerTabs.cs` and `AssemblyFileVersion` in `Setup.cs`.

Silent install for scripts: `ExplorerTabsSetup.exe /silent`

</details>

## License

Free to use, change and share under the [MIT license](LICENSE).
