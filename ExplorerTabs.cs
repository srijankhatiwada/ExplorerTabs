// ExplorerTabs: makes File Explorer behave like a browser.
//  - Every new Explorer window opens as a tab in the Explorer window you already have.
//  - Your open tabs are remembered and come back the next time you open Explorer.
//  - "Recently closed" in the tray menu, or Ctrl+Shift+T in Explorer, reopens folders you closed.
//  - A folder that is already open in a tab is switched to instead of opened twice.
// Tray icon: Pause/Resume, Restore tabs, Switch to open tab, Recently closed, Start with Windows, Exit.
// Hold Shift while a folder opens to keep it as its own window.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("ExplorerTabs")]
[assembly: AssemblyProduct("ExplorerTabs")]
[assembly: AssemblyVersion(ExplorerTabs.AppInfo.Version + ".0")]
[assembly: AssemblyFileVersion(ExplorerTabs.AppInfo.Version)]

namespace ExplorerTabs
{
    static class AppInfo
    {
        public const string Version = "1.5.0"; // bump for each release
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            // Real screen pixels everywhere (mouse hook, window positions, UI Automation), also on scaled displays.
            try { if (!SetProcessDpiAwarenessContext(new IntPtr(-4))) SetProcessDPIAware(); } catch { try { SetProcessDPIAware(); } catch { } }
            bool created;
            using (var m = new Mutex(true, "ExplorerTabs_SingleInstance_7f3a", out created))
            {
                if (!created) return;
                Application.EnableVisualStyles();
                Application.Run(new TrayContext());
            }
        }
    }

    class TrayContext : ApplicationContext
    {
        readonly NotifyIcon tray;
        readonly Merger merger;
        readonly ToolStripMenuItem recentMenu;

        public TrayContext()
        {
            merger = new Merger();
            var menu = new ContextMenuStrip();

            var pause = new ToolStripMenuItem("Pause");
            pause.Click += (s, e) =>
            {
                merger.Enabled = !merger.Enabled;
                pause.Text = merger.Enabled ? "Pause" : "Resume";
                tray.Text = merger.Enabled ? "ExplorerTabs: on" : "ExplorerTabs: paused";
            };

            var restore = new ToolStripMenuItem("Restore tabs when Explorer opens") { Checked = Settings.RestoreTabs };
            restore.Click += (s, e) => { Settings.RestoreTabs = !Settings.RestoreTabs; restore.Checked = Settings.RestoreTabs; };

            var switchTab = new ToolStripMenuItem("Switch to a folder's tab if it's already open") { Checked = Settings.SwitchToOpenTab };
            switchTab.Click += (s, e) => { Settings.SwitchToOpenTab = !Settings.SwitchToOpenTab; switchTab.Checked = Settings.SwitchToOpenTab; };

            var dragOut = new ToolStripMenuItem("Tabs dragged out of a window get their own window") { Checked = Settings.DragTabOut };
            dragOut.Click += (s, e) => { Settings.DragTabOut = !Settings.DragTabOut; dragOut.Checked = Settings.DragTabOut; };

            recentMenu = new ToolStripMenuItem("Recently closed");
            recentMenu.DropDownItems.Add("(none)"); // filled in when the menu opens
            menu.Opening += (s, e) => BuildRecentMenu();

            var startup = new ToolStripMenuItem("Start with Windows") { Checked = Startup.IsEnabled() };
            startup.Click += (s, e) =>
            {
                try
                {
                    Startup.Set(!startup.Checked);
                    startup.Checked = Startup.IsEnabled();
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Could not change the startup setting:\n" + ex.Message, "ExplorerTabs");
                }
            };

            var exit = new ToolStripMenuItem("Exit");
            exit.Click += (s, e) => { tray.Visible = false; merger.Dispose(); ExitThread(); };

            menu.Items.Add(pause);
            menu.Items.Add(restore);
            menu.Items.Add(switchTab);
            menu.Items.Add(dragOut);
            menu.Items.Add(recentMenu);
            menu.Items.Add(startup);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exit);

            Icon icon;
            try { icon = Icon.ExtractAssociatedIcon(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")); }
            catch { icon = SystemIcons.Application; }
            tray = new NotifyIcon { Icon = icon, Text = "ExplorerTabs: on", ContextMenuStrip = menu, Visible = true };
        }

        void BuildRecentMenu()
        {
            recentMenu.DropDownItems.Clear();
            var items = merger.Session.RecentlyClosed;
            if (items.Count == 0)
            {
                recentMenu.DropDownItems.Add(new ToolStripMenuItem("(none)") { Enabled = false });
                return;
            }
            foreach (string p in items)
            {
                string path = p;
                var mi = new ToolStripMenuItem(Label(path)) { ToolTipText = path };
                if (recentMenu.DropDownItems.Count == 0) mi.ShortcutKeyDisplayString = "Ctrl+Shift+T"; // the one the shortcut reopens
                mi.Click += (s, e) => merger.OpenFolder(path);
                recentMenu.DropDownItems.Add(mi);
            }
            recentMenu.DropDownItems.Add(new ToolStripSeparator());
            var clear = new ToolStripMenuItem("Clear list");
            clear.Click += (s, e) => merger.Session.ClearRecent();
            recentMenu.DropDownItems.Add(clear);
        }

        static string Label(string path)
        {
            string name = path.StartsWith("::") ? path : Path.GetFileName(path.TrimEnd('\\'));
            string text = string.IsNullOrEmpty(name) || name == path ? path : name + "    " + path;
            return text.Replace("&", "&&");
        }
    }

    // Settings kept in HKCU\Software\ExplorerTabs.
    static class Settings
    {
        const string Key = @"Software\ExplorerTabs";

        public static bool RestoreTabs { get { return Get("RestoreTabs"); } set { Set("RestoreTabs", value); } }
        public static bool SwitchToOpenTab { get { return Get("SwitchToOpenTab"); } set { Set("SwitchToOpenTab", value); } }
        public static bool DragTabOut { get { return Get("DragTabOut"); } set { Set("DragTabOut", value); } }

        static bool Get(string name)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Key))
            {
                object v = k == null ? null : k.GetValue(name);
                return v == null || (v is int && (int)v != 0); // on by default
            }
        }

        static void Set(string name, bool value)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
                k.SetValue(name, value ? 1 : 0, RegistryValueKind.DWord);
        }
    }

    // "Start with Windows": a per-user entry in HKCU\...\Run pointing at this exe.
    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "ExplorerTabs";

        static string Command { get { return "\"" + Application.ExecutablePath + "\""; } }

        public static bool IsEnabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
            {
                var v = key == null ? null : key.GetValue(ValueName) as string;
                return v != null && string.Equals(v, Command, StringComparison.OrdinalIgnoreCase);
            }
        }

        public static void Set(bool on)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) key.SetValue(ValueName, Command);
                else key.DeleteValue(ValueName, false);
            }
        }
    }

    // Remembers open tabs (session.txt) and recently closed folders (recent.txt) next to the exe.
    class Session
    {
        public const string HomePath = "::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}";
        public const string ThisPcPath = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
        const int MaxRecent = 15;

        readonly string sessionFile, recentFile;
        public List<string> Tabs;            // tabs open right now, or when Explorer was last closed
        public List<string> RecentlyClosed;  // newest first
        public bool AllClosed = true;        // true while no Explorer window is open

        public Session()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            sessionFile = Path.Combine(dir, "session.txt");
            recentFile = Path.Combine(dir, "recent.txt");
            Tabs = Load(sessionFile);
            RecentlyClosed = Load(recentFile);
        }

        static List<string> Load(string file)
        {
            try { return File.Exists(file) ? File.ReadAllLines(file).Where(l => l.Trim().Length > 0).ToList() : new List<string>(); }
            catch { return new List<string>(); }
        }

        static void Save(string file, List<string> lines)
        {
            try { File.WriteAllLines(file, lines.ToArray()); } catch { }
        }

        // Called about once a second with the folders of all open tabs.
        public void Update(List<string> current)
        {
            if (current.Count == 0)
            {
                // Everything was closed: keep Tabs for the next restore, and list them as recently closed.
                if (!AllClosed)
                {
                    for (int i = Tabs.Count - 1; i >= 0; i--) AddRecent(Tabs[i]);
                    Save(recentFile, RecentlyClosed);
                    AllClosed = true;
                }
                return;
            }
            AllClosed = false;
            if (current.SequenceEqual(Tabs, StringComparer.OrdinalIgnoreCase)) return;

            var stillOpen = new List<string>(current);
            foreach (string p in Tabs)
            {
                int i = stillOpen.FindIndex(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) stillOpen.RemoveAt(i); else AddRecent(p); // a tab was closed
            }
            foreach (string p in current) RecentlyClosed.RemoveAll(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase));

            Tabs = current;
            Save(sessionFile, Tabs);
            Save(recentFile, RecentlyClosed);
        }

        void AddRecent(string p)
        {
            if (string.Equals(p, HomePath, StringComparison.OrdinalIgnoreCase) || string.Equals(p, ThisPcPath, StringComparison.OrdinalIgnoreCase))
                return; // start pages are not worth listing (or reopening with Ctrl+Shift+T)
            RecentlyClosed.RemoveAll(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase));
            RecentlyClosed.Insert(0, p);
            while (RecentlyClosed.Count > MaxRecent) RecentlyClosed.RemoveAt(RecentlyClosed.Count - 1);
        }

        public void RemoveRecent(string p)
        {
            RecentlyClosed.RemoveAll(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase));
            Save(recentFile, RecentlyClosed);
        }

        public void ClearRecent()
        {
            RecentlyClosed.Clear();
            Save(recentFile, RecentlyClosed);
        }
    }

    class Merger : IDisposable
    {
        // ---- Win32 ----
        delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr hmod, WinEventProc proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);

        // Keyboard: a low-level hook that only acts on Ctrl+Shift+T while Explorer is the active window.
        delegate IntPtr KeyboardProc(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, KeyboardProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100;

        // Mouse: a low-level hook that only notes left-button presses and releases; all checks happen elsewhere.
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        const int WH_MOUSE_LL = 14, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, VK_LBUTTON = 0x01;
        const uint GA_ROOT = 2, WM_QUIT = 0x12;
        const int VK_CONTROL = 0x11, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_T = 0x54;

        // Each Explorer tab has its own ShellTabWindowClass window; the active tab's is the first child of the Explorer window.
        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IComServiceProvider { [PreserveSig] int QueryService(ref Guid service, ref Guid iid, out IntPtr obj); }
        [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellBrowser { [PreserveSig] int GetWindow(out IntPtr hwnd); }
        static readonly Guid SID_STopLevelBrowser = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");

        const uint EVENT_OBJECT_CREATE = 0x8000, EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002;
        const int GWL_EXSTYLE = -20;
        const int WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
        const uint LWA_ALPHA = 0x2;
        const uint WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
        const int SW_HIDE = 0, SW_SHOW = 5, SW_RESTORE = 9;
        const uint WM_COMMAND = 0x0111, WM_CLOSE = 0x0010;
        const int NEW_TAB_COMMAND = 0xA21B; // Explorer's internal "new tab" command (same as Ctrl+T)
        const int VK_SHIFT = 0x10, VK_MENU = 0x12;
        const int DWMWA_CLOAKED = 14;
        const string ThisPcPath = Session.ThisPcPath;

        readonly WinEventProc proc;
        readonly IntPtr hook;
        readonly KeyboardProc keyProc, mouseProc;
        IntPtr keyHook, mouseHook;
        uint hookThreadId;
        readonly Control invoker = new Control(); // runs work on the app's thread, asked for from the input hooks

        // Tab drags (see "dragging a tab out of its window").
        bool pressInTabStrip;
        POINT pressAt;
        DateTime dragEndedAt = DateTime.MinValue;
        readonly dynamic shell;
        readonly HashSet<IntPtr> merging = new HashSet<IntPtr>();    // new windows being turned into tabs
        readonly HashSet<IntPtr> leaveAlone = new HashSet<IntPtr>(); // windows that stay as their own window
        readonly Dictionary<IntPtr, int> savedExStyle = new Dictionary<IntPtr, int>();
        readonly SemaphoreSlim tabLock = new SemaphoreSlim(1, 1);    // one "open a tab" job at a time
        readonly System.Windows.Forms.Timer snapshotTimer;
        readonly string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ExplorerTabs.log");
        public readonly Session Session = new Session();
        public bool Enabled = true;
        bool restoring;

        public Merger()
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            proc = OnEvent; // keep delegate alive
            hook = SetWinEventHook(EVENT_OBJECT_CREATE, EVENT_OBJECT_SHOW, IntPtr.Zero, proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            IntPtr created = invoker.Handle; // create it now, on this thread
            keyProc = OnKey;
            mouseProc = OnMouse;
            StartInputHooks();
            snapshotTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            snapshotTimer.Tick += (s, e) => Snapshot();
            snapshotTimer.Start();
            Snapshot();
            Log("started, hook=" + hook + ", key hook=" + keyHook + ", mouse hook=" + mouseHook + ", saved tabs=" + Session.Tabs.Count);
        }

        public void Dispose()
        {
            snapshotTimer.Stop();
            if (hook != IntPtr.Zero) UnhookWinEvent(hook);
            if (hookThreadId != 0) PostThreadMessage(hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero); // unhooks and ends
        }

        // The keyboard and mouse hooks get their own thread, so a busy moment in the app (or in Explorer)
        // can never make the mouse or keyboard lag anywhere on the PC.
        void StartInputHooks()
        {
            var ready = new ManualResetEvent(false);
            var t = new Thread(() =>
            {
                IntPtr mod = GetModuleHandle(null);
                keyHook = SetWindowsHookEx(WH_KEYBOARD_LL, keyProc, mod, 0);
                mouseHook = SetWindowsHookEx(WH_MOUSE_LL, mouseProc, mod, 0);
                hookThreadId = GetCurrentThreadId();
                ready.Set();
                Application.Run(); // message loop the hooks need; ends on WM_QUIT
                if (keyHook != IntPtr.Zero) UnhookWindowsHookEx(keyHook);
                if (mouseHook != IntPtr.Zero) UnhookWindowsHookEx(mouseHook);
            });
            t.IsBackground = true;
            t.Name = "input hooks";
            t.Start();
            ready.WaitOne(3000);
        }

        // ---------- Ctrl+Shift+T: reopen the last closed tab ----------

        // Runs for every key press on the PC, so it decides fast and hands the real work to the app's thread.
        IntPtr OnKey(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0 && w.ToInt32() == WM_KEYDOWN && Marshal.ReadInt32(l) == VK_T
                && Down(VK_CONTROL) && Down(VK_SHIFT) && !Down(VK_MENU) && !Down(VK_LWIN) && !Down(VK_RWIN))
            {
                IntPtr fg = GetForegroundWindow();
                if (ClassOf(fg) == "CabinetWClass")
                {
                    invoker.BeginInvoke((Action)(() => ReopenClosed(fg)));
                    return new IntPtr(1); // Explorer has no use for this key; other apps never see it swallowed
                }
            }
            return CallNextHookEx(keyHook, code, w, l);
        }

        static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        void ReopenClosed(IntPtr win)
        {
            Snapshot(); // notice a tab that was closed a moment ago, before the next once-a-second check
            string path = Session.RecentlyClosed.FirstOrDefault(StillExists);
            if (path == null) { Log("Ctrl+Shift+T: nothing to reopen"); return; }
            Log("Ctrl+Shift+T: " + path);
            OpenFolderIn(IsWindow(win) ? win : FindTargetWindow(IntPtr.Zero), path);
        }

        // ---------- dragging a tab out of its window ----------
        // Explorer itself opens a tab dragged out of its window in a new window. Without this, that new
        // window would look like any other folder being opened and be merged straight back as a tab.
        // So: watch for a drag that starts in an Explorer window's tab strip, and leave alone the window it makes.

        IntPtr OnMouse(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0)
            {
                int msg = w.ToInt32();
                if (msg == WM_LBUTTONDOWN || msg == WM_LBUTTONUP)
                {
                    var pt = new POINT { X = Marshal.ReadInt32(l), Y = Marshal.ReadInt32(l, 4) };
                    if (msg == WM_LBUTTONDOWN) invoker.BeginInvoke((Action)(() => OnPress(pt)));
                    else invoker.BeginInvoke((Action)(() => OnRelease(pt)));
                }
            }
            return CallNextHookEx(mouseHook, code, w, l);
        }

        // A press in the tab strip at the top of an Explorer window (the small XAML window that holds it).
        void OnPress(POINT pt)
        {
            pressInTabStrip = false;
            IntPtr root = GetAncestor(WindowFromPoint(pt), GA_ROOT);
            if (root == IntPtr.Zero || merging.Contains(root) || ClassOf(root) != "CabinetWClass") return;
            IntPtr strip = FindWindowEx(root, IntPtr.Zero, "Microsoft.UI.Content.DesktopChildSiteBridge", null);
            RECT r;
            if (strip == IntPtr.Zero || !GetWindowRect(strip, out r) || !Inside(r, pt)) return;
            pressInTabStrip = true;
            pressAt = pt;
        }

        void OnRelease(POINT pt)
        {
            if (pressInTabStrip && Math.Abs(pt.X - pressAt.X) + Math.Abs(pt.Y - pressAt.Y) >= 40)
                dragEndedAt = DateTime.Now; // a drag, not a click
            pressInTabStrip = false;
        }

        static bool Inside(RECT r, POINT p) { return p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom; }

        // Is a new Explorer window the one a tab drag is making? (During the drag, or just after the drop.)
        bool FromTabDrag()
        {
            if (!Settings.DragTabOut) return false;
            if (pressInTabStrip && (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0) return true;
            return (DateTime.Now - dragEndedAt).TotalMilliseconds < 2000;
        }

        // ---------- window events ----------

        void OnEvent(IntPtr h, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero) return;
            if (evt == EVENT_OBJECT_DESTROY) { merging.Remove(hwnd); leaveAlone.Remove(hwnd); savedExStyle.Remove(hwnd); return; }
            if (ClassOf(hwnd) != "CabinetWClass") return;

            // A window we are merging: keep it hidden if Explorer tries to show it.
            if (merging.Contains(hwnd))
            {
                if (evt == EVENT_OBJECT_SHOW) ShowWindow(hwnd, SW_HIDE);
                return;
            }
            if (leaveAlone.Contains(hwnd)) return;

            // A tab dragged out of a window: Explorer gives it a window of its own, and it stays that way.
            if (FromTabDrag())
            {
                leaveAlone.Add(hwnd);
                dragEndedAt = DateTime.MinValue; // one window per drag
                Log("tab dragged out into its own window: " + hwnd);
                return;
            }
            if (!Enabled) return;
            if ((GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0) { leaveAlone.Add(hwnd); return; } // Shift = own window

            IntPtr target = FindTargetWindow(hwnd);
            Log((evt == EVENT_OBJECT_CREATE ? "create " : "show ") + hwnd + " target=" + target);
            if (target == IntPtr.Zero)
            {
                // The first Explorer window: it stays, and gets the saved tabs back if Explorer had been closed.
                leaveAlone.Add(hwnd);
                if (Settings.RestoreTabs && Session.AllClosed && Session.Tabs.Count > 0 && !OtherExplorerWindowExists(hwnd))
                    RestoreAsync(hwnd);
                return;
            }

            merging.Add(hwnd);
            MakeInvisible(hwnd);
            if (evt == EVENT_OBJECT_SHOW) ShowWindow(hwnd, SW_HIDE);
            MergeAsync(hwnd, target);
        }

        // ---------- merging a new window into a tab ----------

        async void MergeAsync(IntPtr newWin, IntPtr target)
        {
            bool locked = false;
            try
            {
                dynamic newTab = await WaitForFolder(newWin, true);
                if (newTab == null) { Log("gave up: no folder for new window"); Restore(newWin); return; }
                string path = PathOf(newTab);
                await Task.Delay(120); // "Show in folder" selects the file just after opening
                List<string> selected = SelectionOf(newTab);

                await tabLock.WaitAsync();
                locked = true;

                // Already open in a tab? Go there instead of opening it twice.
                if (await SwitchToOpenTab(path, newWin, selected))
                {
                    try { newTab.Quit(); } catch { PostMessage(newWin, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); }
                    Log("already open, switched to its tab: " + path);
                    return;
                }

                dynamic added = await OpenNewTab(target);
                if (added == null) { Log("new tab did not appear"); Restore(newWin); return; }

                // Send the new tab to its folder first, then close the separate window and bring the tab forward.
                added.Navigate2(ToNavigable(path));
                try { newTab.Quit(); } catch { PostMessage(newWin, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); }
                BringToFront(target);
                Log("merged: " + path + (selected.Count > 0 ? " (select " + string.Join(", ", selected.ToArray()) + ")" : ""));
                if (selected.Count > 0) await Reselect(added, path, selected);
            }
            catch (Exception ex)
            {
                Log("merge error: " + ex.Message);
                try { Restore(newWin); } catch { }
            }
            finally
            {
                if (locked) tabLock.Release();
            }
        }

        // Fully transparent and off the taskbar, so nothing flashes on screen while we work.
        void MakeInvisible(IntPtr hwnd)
        {
            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            savedExStyle[hwnd] = ex;
            SetWindowLong(hwnd, GWL_EXSTYLE, (ex | WS_EX_LAYERED | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW);
            SetLayeredWindowAttributes(hwnd, 0, 0, LWA_ALPHA);
        }

        // Merge failed: give the window back exactly as it was.
        void Restore(IntPtr hwnd)
        {
            merging.Remove(hwnd);
            leaveAlone.Add(hwnd);
            if (!IsWindow(hwnd)) return;
            int ex;
            if (savedExStyle.TryGetValue(hwnd, out ex)) { SetWindowLong(hwnd, GWL_EXSTYLE, ex); savedExStyle.Remove(hwnd); }
            ShowWindow(hwnd, SW_SHOW);
        }

        // ---------- restoring saved tabs ----------

        async void RestoreAsync(IntPtr win)
        {
            var saved = new List<string>(Session.Tabs);
            var clock = Stopwatch.StartNew();
            restoring = true;
            await tabLock.WaitAsync();
            try
            {
                // Start as soon as Explorer names its first tab's folder, without waiting for it to load.
                dynamic first = await WaitForFirstTab(win);
                if (first == null) return;
                string requested = RawPathOf(first);

                // Opened plainly (Home / This PC): just bring the saved tabs back.
                // Opened on a specific folder: saved tabs first, then that folder as the last (active) tab.
                bool plainOpen = SameFolder(requested, Session.HomePath) || SameFolder(requested, ThisPcPath);
                var selected = new List<string>();
                if (!plainOpen)
                {
                    first = await WaitForFolder(win, false); // a real folder: let it settle so its selection can be kept
                    if (first == null) return;
                    requested = PathOf(first);
                    await Task.Delay(120); // "Show in folder" selects its file just after opening
                    selected = SelectionOf(first);
                    saved.RemoveAll(p => SameFolder(p, requested));
                }
                saved = saved.Where(StillExists).ToList();
                if (saved.Count == 0) return;
                var rest = saved.Skip(1).ToList();
                if (!plainOpen) rest.Add(requested);
                Log("restoring " + saved.Count + " tabs" + (plainOpen ? "" : " + " + requested) + ", first folder ready at " + clock.ElapsedMilliseconds + " ms");

                // Each new tab is sent to its folder the moment it exists, and the next one is asked for right away.
                first.Navigate2(ToNavigable(saved[0]));
                dynamic last = null;
                int count = 1;
                foreach (string p in rest)
                {
                    last = await OpenNewTab(win);
                    if (last == null) { Log("restore stopped: new tab did not appear"); break; }
                    last.Navigate2(ToNavigable(p));
                    count++;
                }
                Log("restored " + count + " tabs at " + clock.ElapsedMilliseconds + " ms");
                if (!plainOpen && last != null && count == rest.Count + 1 && selected.Count > 0)
                    await Reselect(last, requested, selected);
            }
            catch (Exception ex) { Log("restore error: " + ex.Message); }
            finally
            {
                tabLock.Release();
                restoring = false;
            }
        }

        // Tray "Recently closed": reopen a folder as a tab (or a window, if Explorer is closed).
        public void OpenFolder(string path)
        {
            OpenFolderIn(FindTargetWindow(IntPtr.Zero), path);
        }

        async void OpenFolderIn(IntPtr target, string path)
        {
            Session.RemoveRecent(path);
            if (target == IntPtr.Zero)
            {
                Process.Start("explorer.exe", "\"" + ToNavigable(path) + "\"");
                return;
            }
            await tabLock.WaitAsync();
            try
            {
                if (await SwitchToOpenTab(path, IntPtr.Zero, null)) return;
                dynamic t = await OpenNewTab(target);
                if (t != null) { t.Navigate2(ToNavigable(path)); BringToFront(target); }
            }
            catch (Exception ex) { Log("reopen error: " + ex.Message); }
            finally { tabLock.Release(); }
        }

        // ---------- switching to a tab that is already open ----------

        // If a real folder is already open in a tab, make that tab active and bring its window forward.
        async Task<bool> SwitchToOpenTab(string path, IntPtr exclude, List<string> selected)
        {
            if (!Settings.SwitchToOpenTab || string.IsNullOrEmpty(path) || path.StartsWith("::")) return false; // Home, This PC: always a new tab
            dynamic wins = shell.Windows();
            int n = wins.Count;
            for (int i = 0; i < n; i++)
            {
                object tab = null;
                IntPtr win = IntPtr.Zero;
                try
                {
                    dynamic w = wins.Item(i);
                    if (w == null) continue;
                    win = new IntPtr((long)w.HWND);
                    tab = (object)w;
                }
                catch { continue; }
                if (win == exclude || merging.Contains(win) || ClassOf(win) != "CabinetWClass" || !IsWindowVisible(win) || IsCloaked(win)) continue;
                if (!SameFolder(RawPathOf((dynamic)tab), path)) continue;

                IntPtr tabWindow = TabWindowOf(tab);
                string title = "";
                try { title = (string)((dynamic)tab).LocationName ?? ""; } catch { }
                IntPtr targetWin = win;
                bool ok = await Task.Run(() => ActivateTab(targetWin, tabWindow, title, path));
                if (!ok) { Log("could not switch to the open tab of " + path); continue; }
                BringToFront(win);
                if (selected != null && selected.Count > 0) await Reselect((dynamic)tab, path, selected);
                return true;
            }
            return false;
        }

        static IntPtr TabWindowOf(object tab)
        {
            try
            {
                var sp = (IComServiceProvider)tab;
                Guid service = SID_STopLevelBrowser, iid = typeof(IShellBrowser).GUID;
                IntPtr p;
                if (sp.QueryService(ref service, ref iid, out p) != 0 || p == IntPtr.Zero) return IntPtr.Zero;
                try
                {
                    var browser = (IShellBrowser)Marshal.GetObjectForIUnknown(p);
                    IntPtr h;
                    return browser.GetWindow(out h) == 0 ? h : IntPtr.Zero;
                }
                finally { Marshal.Release(p); }
            }
            catch { return IntPtr.Zero; }
        }

        static IntPtr ActiveTabWindow(IntPtr win)
        {
            return FindWindowEx(win, IntPtr.Zero, "ShellTabWindowClass", null);
        }

        // Click the tab in Explorer's tab strip (through UI Automation) and check that the right one became active.
        // Runs off the app's thread; only tabs whose label matches are tried, so other tabs never flash.
        static bool ActivateTab(IntPtr win, IntPtr tabWindow, string title, string path)
        {
            if (tabWindow == IntPtr.Zero) return false;
            if (ActiveTabWindow(win) == tabWindow) return true;
            try
            {
                foreach (AutomationElement item in TabItemsOf(win))
                {
                    string name = item.Current.Name ?? "";
                    if (!SameFolder(name, title) && !SameFolder(name, path)) continue;
                    object pattern;
                    if (!item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern)) continue;
                    ((SelectionItemPattern)pattern).Select();
                    for (int i = 0; i < 25; i++)
                    {
                        if (ActiveTabWindow(win) == tabWindow) return true;
                        Thread.Sleep(10);
                    }
                }
            }
            catch { }
            return false;
        }

        // The tab strip lives in a small XAML child window, so search there first: much faster than the whole window.
        static List<AutomationElement> TabItemsOf(IntPtr win)
        {
            var isTab = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem);
            var list = new List<AutomationElement>();
            IntPtr bridge = IntPtr.Zero;
            while ((bridge = FindWindowEx(win, bridge, "Microsoft.UI.Content.DesktopChildSiteBridge", null)) != IntPtr.Zero)
            {
                foreach (AutomationElement e in AutomationElement.FromHandle(bridge).FindAll(TreeScope.Descendants, isTab)) list.Add(e);
                if (list.Count > 0) return list;
            }
            foreach (AutomationElement e in AutomationElement.FromHandle(win).FindAll(TreeScope.Descendants, isTab)) list.Add(e);
            return list;
        }

        // ---------- remembering open tabs ----------

        void Snapshot()
        {
            if (restoring || tabLock.CurrentCount == 0) return; // tabs are changing right now; look again next tick
            try
            {
                var current = new List<string>();
                dynamic wins = shell.Windows();
                int n = wins.Count;
                for (int i = 0; i < n; i++)
                {
                    dynamic w = wins.Item(i);
                    if (w == null) continue;
                    IntPtr hw = new IntPtr((long)w.HWND);
                    if (merging.Contains(hw) || ClassOf(hw) != "CabinetWClass") continue;
                    string p = RawPathOf(w);
                    if (p == null) return; // a tab is mid-navigation; look again next tick
                    current.Add(p);
                }
                Session.Update(current);
            }
            catch { }
        }

        // ---------- shared helpers ----------

        // Wait until a window's first tab has settled on a folder (same answer twice in a row).
        async Task<dynamic> WaitForFolder(IntPtr win, bool keepHidden)
        {
            string last = null;
            for (int i = 0; i < 120; i++)
            {
                if (!IsWindow(win)) return null;
                if (keepHidden && IsWindowVisible(win)) ShowWindow(win, SW_HIDE);
                var tabs = TabsOf(win);
                if (tabs.Count > 0)
                {
                    dynamic tab = tabs[0];
                    string p = PathOf(tab);
                    if (p != null && p == last) return tab;
                    last = p;
                }
                await Task.Delay(25);
            }
            return null;
        }

        // The window's first tab, as soon as Explorer can say which folder it is opening (it may still be loading).
        async Task<dynamic> WaitForFirstTab(IntPtr win)
        {
            for (int i = 0; i < 300; i++)
            {
                if (!IsWindow(win)) return null;
                var tabs = TabsOf(win);
                if (tabs.Count > 0 && RawPathOf((dynamic)tabs[0]) != null) return tabs[0];
                await Task.Delay(10);
            }
            return null;
        }

        // Ask Explorer for a new tab in a window and return it (null if it never appears).
        async Task<dynamic> OpenNewTab(IntPtr win)
        {
            IntPtr tabHost = FindWindowEx(win, IntPtr.Zero, "ShellTabWindowClass", null);
            if (tabHost == IntPtr.Zero) return null;
            var before = TabsOf(win);
            PostMessage(tabHost, WM_COMMAND, new IntPtr(NEW_TAB_COMMAND), IntPtr.Zero);
            for (int i = 0; i < 200; i++)
            {
                await Task.Delay(15); // check often: the new tab shows "Home" until we navigate it
                var now = TabsOf(win);
                foreach (object t in now)
                {
                    bool old = false;
                    foreach (object b in before) if (ReferenceEquals(b, t)) { old = true; break; }
                    if (!old) return t;
                }
                if (now.Count > before.Count) return now[now.Count - 1];
            }
            return null;
        }

        // Select the given files once the tab has arrived at the folder.
        async Task Reselect(dynamic tab, string path, List<string> names)
        {
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(50);
                if (PathOf(tab) == path) break;
            }
            await Task.Delay(100);
            dynamic doc = tab.Document;
            bool first = true;
            foreach (string name in names)
            {
                try
                {
                    dynamic item = doc.Folder.ParseName(name);
                    if (item == null) continue;
                    doc.SelectItem(item, first ? 1 | 4 | 8 | 16 : 1); // select (+ deselect others, scroll to, focus)
                    first = false;
                }
                catch { }
            }
        }

        // All tab objects (IWebBrowser2) that belong to a top-level Explorer window.
        List<object> TabsOf(IntPtr hwnd)
        {
            var list = new List<object>();
            dynamic wins = shell.Windows();
            int n = wins.Count;
            for (int i = 0; i < n; i++)
            {
                try
                {
                    dynamic w = wins.Item(i);
                    if (w != null && new IntPtr((long)w.HWND) == hwnd) list.Add((object)w);
                }
                catch { }
            }
            return list;
        }

        static string PathOf(dynamic tab)
        {
            try
            {
                if (tab.ReadyState != 4) return null;
                return RawPathOf(tab);
            }
            catch { return null; }
        }

        static string RawPathOf(dynamic tab)
        {
            try
            {
                dynamic doc = tab.Document;
                if (doc == null) return null;
                string p = doc.Folder.Self.Path;
                return string.IsNullOrEmpty(p) ? null : p;
            }
            catch { return null; }
        }

        static List<string> SelectionOf(dynamic tab)
        {
            var names = new List<string>();
            try
            {
                dynamic items = tab.Document.SelectedItems();
                int n = items.Count;
                for (int i = 0; i < n; i++)
                {
                    string p = items.Item(i).Path;
                    if (!string.IsNullOrEmpty(p)) names.Add(Path.GetFileName(p));
                }
            }
            catch { }
            return names;
        }

        static bool SameFolder(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        // Skip folders that were deleted or whose drive is gone, so restore doesn't show errors.
        static bool StillExists(string path)
        {
            if (path.StartsWith("::") || path.StartsWith(@"\\")) return true; // virtual or network: don't block on it
            try { return Directory.Exists(path); } catch { return false; }
        }

        static string ToNavigable(string path)
        {
            return path.StartsWith("::") ? "shell:" + path : path; // virtual folders like This PC
        }

        static string ClassOf(IntPtr hwnd)
        {
            var sb = new StringBuilder(64);
            GetClassName(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        static bool IsCloaked(IntPtr hwnd)
        {
            int v;
            return DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out v, 4) == 0 && v != 0;
        }

        // Topmost visible Explorer window other than the new one (EnumWindows goes in z-order).
        IntPtr FindTargetWindow(IntPtr exclude)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((w, l) =>
            {
                if (w != exclude && !merging.Contains(w) && IsWindowVisible(w) && !IsCloaked(w) && ClassOf(w) == "CabinetWClass")
                {
                    found = w;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        // Any other Explorer window at all (also minimized or on another virtual desktop).
        bool OtherExplorerWindowExists(IntPtr exclude)
        {
            bool any = false;
            EnumWindows((w, l) =>
            {
                if (w != exclude && IsWindowVisible(w) && ClassOf(w) == "CabinetWClass") { any = true; return false; }
                return true;
            }, IntPtr.Zero);
            return any;
        }

        static void BringToFront(IntPtr hwnd)
        {
            if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
            // A tap of Alt lets a background app hand focus to another window.
            keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
            keybd_event(VK_MENU, 0, 2, UIntPtr.Zero);
            SetForegroundWindow(hwnd);
        }

        void Log(string msg)
        {
            try { File.AppendAllText(logPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + Environment.NewLine); }
            catch { }
        }
    }
}
