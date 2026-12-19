// ExplorerTabs: makes File Explorer behave like a browser.
//  - Every new Explorer window opens as a tab in the Explorer window you already have.
//  - Your open tabs are remembered and come back the next time you open Explorer.
//  - "Recently closed" in the tray menu reopens folders you closed.
// Tray icon: Pause/Resume, Restore tabs, Recently closed, Start with Windows, Exit.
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
        public const string Version = "1.3.2"; // bump for each release
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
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

        public static bool RestoreTabs
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Key))
                {
                    object v = k == null ? null : k.GetValue("RestoreTabs");
                    return v == null || (v is int && (int)v != 0); // on by default
                }
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                    k.SetValue("RestoreTabs", value ? 1 : 0, RegistryValueKind.DWord);
            }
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
            if (string.Equals(p, HomePath, StringComparison.OrdinalIgnoreCase)) return; // Home is not worth listing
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
        const string ThisPcPath = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";

        readonly WinEventProc proc;
        readonly IntPtr hook;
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
            snapshotTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            snapshotTimer.Tick += (s, e) => Snapshot();
            snapshotTimer.Start();
            Snapshot();
            Log("started, hook=" + hook + ", saved tabs=" + Session.Tabs.Count);
        }

        public void Dispose()
        {
            snapshotTimer.Stop();
            if (hook != IntPtr.Zero) UnhookWinEvent(hook);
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
            if (!Enabled || leaveAlone.Contains(hwnd)) return;
            if ((GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0) { leaveAlone.Add(hwnd); return; } // Shift = own window

            IntPtr target = FindTargetWindow(hwnd);
            Log((evt == EVENT_OBJECT_CREATE ? "create " : "show ") + hwnd + " target=" + target);
            if (target == IntPtr.Zero)
            {
                // The first Explorer window: it stays, and gets the saved tabs back if Explorer had been closed.
                leaveAlone.Add(hwnd);
                if (Settings.RestoreTabs && Session.AllClosed && Session.Tabs.Count > 0 && !OtherExplorerWindowExists(hwnd))
                {
                    // Keep it see-through while the saved tabs are added, so they all appear at once.
                    MakeTransparent(hwnd);
                    RestoreAsync(hwnd);
                }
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

        // See-through but still a normal window (taskbar button kept), for restoring tabs out of sight.
        void MakeTransparent(IntPtr hwnd)
        {
            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            savedExStyle[hwnd] = ex;
            SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_LAYERED);
            SetLayeredWindowAttributes(hwnd, 0, 0, LWA_ALPHA);
        }

        // Show a see-through window again, all at once.
        void Reveal(IntPtr hwnd)
        {
            int ex;
            if (!savedExStyle.TryGetValue(hwnd, out ex)) return;
            savedExStyle.Remove(hwnd);
            if (!IsWindow(hwnd)) return;
            SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
            SetWindowLong(hwnd, GWL_EXSTYLE, ex);
            BringToFront(hwnd);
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
            restoring = true;
            await tabLock.WaitAsync();
            try
            {
                dynamic first = await WaitForFolder(win, false);
                if (first == null) return;
                string requested = PathOf(first);
                await Task.Delay(120);
                List<string> selected = SelectionOf(first);

                // Opened plainly (Home / This PC): just bring the saved tabs back.
                // Opened on a specific folder: saved tabs first, then that folder as the last (active) tab.
                bool plainOpen = SameFolder(requested, Session.HomePath) || SameFolder(requested, ThisPcPath);
                if (!plainOpen) saved.RemoveAll(p => SameFolder(p, requested));
                saved = saved.Where(StillExists).ToList();
                if (saved.Count == 0) return;
                Log("restoring " + saved.Count + " tabs" + (plainOpen ? "" : " + " + requested));

                // The window is see-through: add every tab out of sight, then show them all at once.
                var opened = new List<object> { first };
                first.Navigate2(ToNavigable(saved[0]));
                for (int i = 1; i < saved.Count; i++)
                {
                    dynamic t = await OpenNewTab(win);
                    if (t == null) { Log("restore stopped: new tab did not appear"); return; }
                    t.Navigate2(ToNavigable(saved[i]));
                    opened.Add((object)t);
                }
                dynamic last = null;
                if (!plainOpen)
                {
                    last = await OpenNewTab(win);
                    if (last != null) { last.Navigate2(ToNavigable(requested)); opened.Add((object)last); }
                }
                await WaitUntilLoaded(opened, 700); // so no tab still says "Home" when the window appears
                Reveal(win);
                Log("restored, shown at once");
                if (last != null && selected.Count > 0) await Reselect(last, requested, selected);
            }
            catch (Exception ex) { Log("restore error: " + ex.Message); }
            finally
            {
                Reveal(win); // never leave the window invisible, whatever happened
                tabLock.Release();
                restoring = false;
            }
        }

        // Tray "Recently closed": reopen a folder as a tab (or a window, if Explorer is closed).
        public async void OpenFolder(string path)
        {
            Session.RemoveRecent(path);
            IntPtr target = FindTargetWindow(IntPtr.Zero);
            if (target == IntPtr.Zero)
            {
                Process.Start("explorer.exe", "\"" + ToNavigable(path) + "\"");
                return;
            }
            await tabLock.WaitAsync();
            try
            {
                dynamic t = await OpenNewTab(target);
                if (t != null) { t.Navigate2(ToNavigable(path)); BringToFront(target); }
            }
            catch (Exception ex) { Log("reopen error: " + ex.Message); }
            finally { tabLock.Release(); }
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

        // Wait (up to a limit) until every tab has finished arriving at its folder.
        async Task WaitUntilLoaded(List<object> tabs, int maxMs)
        {
            for (int waited = 0; waited < maxMs; waited += 20)
            {
                bool all = true;
                foreach (object t in tabs) if (PathOf((dynamic)t) == null) { all = false; break; }
                if (all) return;
                await Task.Delay(20);
            }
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
