// ExplorerTabs: turns every new File Explorer window into a tab of the Explorer
// window you already have open (like a browser opening a new tab).
// Tray icon: Pause/Resume, Start with Windows, Exit. Hold Shift while a folder opens to keep it as its own window.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ExplorerTabs
{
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
            menu.Items.Add(startup);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exit);

            Icon icon;
            try { icon = Icon.ExtractAssociatedIcon(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")); }
            catch { icon = SystemIcons.Application; }
            tray = new NotifyIcon { Icon = icon, Text = "ExplorerTabs: on", ContextMenuStrip = menu, Visible = true };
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
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
            {
                var v = key == null ? null : key.GetValue(ValueName) as string;
                return v != null && string.Equals(v, Command, StringComparison.OrdinalIgnoreCase);
            }
        }

        public static void Set(bool on)
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) key.SetValue(ValueName, Command);
                else key.DeleteValue(ValueName, false);
            }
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

        readonly WinEventProc proc;
        readonly IntPtr hook;
        readonly HashSet<IntPtr> merging = new HashSet<IntPtr>();    // new windows being turned into tabs
        readonly HashSet<IntPtr> leaveAlone = new HashSet<IntPtr>(); // windows that stay as their own window
        readonly Dictionary<IntPtr, int> savedExStyle = new Dictionary<IntPtr, int>();
        readonly string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ExplorerTabs.log");
        public bool Enabled = true;

        public Merger()
        {
            proc = OnEvent; // keep delegate alive
            hook = SetWinEventHook(EVENT_OBJECT_CREATE, EVENT_OBJECT_SHOW,IntPtr.Zero, proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            Log("started, hook=" + hook);
        }

        public void Dispose() { if (hook != IntPtr.Zero) UnhookWinEvent(hook); }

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
            if (target == IntPtr.Zero) { leaveAlone.Add(hwnd); return; } // first Explorer window: leave it alone

            merging.Add(hwnd);
            MakeInvisible(hwnd);
            if (evt == EVENT_OBJECT_SHOW) ShowWindow(hwnd, SW_HIDE);
            MergeAsync(hwnd, target);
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

        static dynamic NewShell()
        {
            return Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
        }

        // All tab objects (IWebBrowser2) that belong to a top-level Explorer window.
        static List<object> TabsOf(dynamic shell, IntPtr hwnd)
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

        static string ToNavigable(string path)
        {
            return path.StartsWith("::") ? "shell:" + path : path; // virtual folders like This PC
        }

        async void MergeAsync(IntPtr newWin, IntPtr target)
        {
            try
            {
                dynamic shell = NewShell();

                // 1. Wait until the new window has settled on a folder.
                dynamic newTab = null;
                string path = null, last = null;
                for (int i = 0; i < 60 && path == null; i++)
                {
                    if (!IsWindow(newWin)) return;
                    if (IsWindowVisible(newWin)) ShowWindow(newWin, SW_HIDE);
                    var tabs = TabsOf(shell, newWin);
                    newTab = tabs.Count > 0 ? (dynamic)tabs[0] : null;
                    string p = newTab != null ? PathOf(newTab) : null;
                    if (p != null && p == last) path = p; // same answer twice in a row = settled
                    last = p;
                    if (path == null) await Task.Delay(25);
                }
                if (path == null) { Log("gave up: no folder for new window"); Restore(newWin); return; }

                await Task.Delay(120); // "Show in folder" selects the file just after opening
                List<string> selected = SelectionOf(newTab);

                // 2. Open a new tab in the target window.
                IntPtr tabHost = FindWindowEx(target, IntPtr.Zero, "ShellTabWindowClass", null);
                if (tabHost == IntPtr.Zero) { Log("no tab host"); Restore(newWin); return; }
                var before = TabsOf(shell, target);
                PostMessage(tabHost, WM_COMMAND, new IntPtr(NEW_TAB_COMMAND), IntPtr.Zero);

                dynamic added = null;
                for (int i = 0; i < 200 && added == null; i++)
                {
                    await Task.Delay(15); // check often: the new tab shows "Home" until we navigate it
                    var now = TabsOf(shell, target);
                    foreach (object t in now)
                    {
                        bool old = false;
                        foreach (object b in before) if (ReferenceEquals(b, t)) { old = true; break; }
                        if (!old) { added = t; break; }
                    }
                    if (added == null && now.Count > before.Count) added = now[now.Count - 1];
                }
                if (added == null) { Log("new tab did not appear"); Restore(newWin); return; }

                // 3. Send the new tab to its folder first, then close the separate window and bring the tab forward.
                added.Navigate2(ToNavigable(path));
                try { newTab.Quit(); } catch { PostMessage(newWin, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); }
                BringToFront(target);
                Log("merged: " + path + (selected.Count > 0 ? " (select " + string.Join(", ", selected.ToArray()) + ")" : ""));

                // 4. Re-select what the original window had selected.
                if (selected.Count > 0)
                {
                    for (int i = 0; i < 60; i++)
                    {
                        await Task.Delay(50);
                        if (PathOf(added) == path) break;
                    }
                    await Task.Delay(100);
                    dynamic doc = added.Document;
                    bool first = true;
                    foreach (string name in selected)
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
            }
            catch (Exception ex)
            {
                Log("error: " + ex.Message);
                try { Restore(newWin); } catch { }
            }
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
