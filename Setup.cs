// ExplorerTabsSetup: one-click installer for ExplorerTabs. No admin rights needed.
//   ExplorerTabsSetup.exe              show the install window
//   ExplorerTabsSetup.exe /silent      install with default options, no window
//   Uninstall.exe /uninstall           remove everything (used by Settings > Apps)
//   ExplorerTabsUninstall.exe          the same file under another name: uninstalls when double-clicked
// ExplorerTabs.exe is embedded in this file as a resource (see build.ps1).
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("ExplorerTabs Setup")]
[assembly: AssemblyProduct("ExplorerTabs")]
[assembly: AssemblyFileVersion("1.3.2")] // keep in step with AppInfo.Version in ExplorerTabs.cs

namespace ExplorerTabsSetup
{
    static class Installer
    {
        public const string AppName = "ExplorerTabs";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ExplorerTabs";
        const string SettingsKey = @"Software\ExplorerTabs";

        public static string InstallDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\ExplorerTabs"); } }
        public static string AppExe { get { return Path.Combine(InstallDir, "ExplorerTabs.exe"); } }
        static string UninstallExe { get { return Path.Combine(InstallDir, "Uninstall.exe"); } }
        static string ShortcutPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "ExplorerTabs.lnk"); } }

        public static bool IsInstalled { get { return File.Exists(AppExe); } }

        public static void Install(bool startWithWindows, bool shortcut, bool startNow)
        {
            StopRunningApp();
            Directory.CreateDirectory(InstallDir);

            // 1. The app itself, unpacked from this setup file.
            using (Stream src = Assembly.GetExecutingAssembly().GetManifestResourceStream("ExplorerTabs.exe"))
            using (FileStream dst = File.Create(AppExe))
                src.CopyTo(dst);

            // 2. A copy of this setup as the uninstaller.
            string self = Application.ExecutablePath;
            if (!string.Equals(self, UninstallExe, StringComparison.OrdinalIgnoreCase))
                File.Copy(self, UninstallExe, true);

            // 3. Start with Windows (same entry the app's tray option uses).
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (startWithWindows) k.SetValue(AppName, "\"" + AppExe + "\"");
                else k.DeleteValue(AppName, false);
            }

            // 4. Start menu shortcut.
            if (shortcut) CreateShortcut(ShortcutPath, AppExe);
            else if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath);

            // 5. Show up in Settings > Apps with an Uninstall button.
            string version = FileVersionInfo.GetVersionInfo(AppExe).FileVersion ?? "";
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayVersion", version);
                k.SetValue("Publisher", "ExplorerTabs");
                k.SetValue("DisplayIcon", AppExe);
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + UninstallExe + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + UninstallExe + "\" /uninstall /silent");
                k.SetValue("URLInfoAbout", "https://github.com/srijankhatiwada/ExplorerTabs");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)Math.Max(1, new FileInfo(AppExe).Length / 1024), RegistryValueKind.DWord);
            }

            if (startNow) Process.Start(AppExe);
        }

        // Anything of ours on this PC: the program folder, the Apps entry, or "Start with Windows".
        public static bool AnythingToRemove()
        {
            if (Directory.Exists(InstallDir)) return true;
            using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey)) { if (k != null) return true; }
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) { if (k != null && k.GetValue(AppName) != null) return true; }
            return false;
        }

        public static void Uninstall()
        {
            StopRunningApp();
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) { if (k != null) k.DeleteValue(AppName, false); }
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            Registry.CurrentUser.DeleteSubKeyTree(SettingsKey, false);
            if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath);

            // This uninstaller lives in the folder it deletes, so remove the folder a moment after it exits.
            var psi = new ProcessStartInfo("cmd.exe",
                "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + InstallDir + "\"")
            { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden };
            Process.Start(psi);
        }

        static void StopRunningApp()
        {
            foreach (var p in Process.GetProcessesByName("ExplorerTabs"))
            {
                try { p.Kill(); p.WaitForExit(3000); } catch { }
            }
            Thread.Sleep(300);
        }

        static void CreateShortcut(string lnk, string target)
        {
            dynamic wsh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic sc = wsh.CreateShortcut(lnk);
            sc.TargetPath = target;
            sc.WorkingDirectory = Path.GetDirectoryName(target);
            sc.Description = "Open new File Explorer windows as tabs";
            sc.IconLocation = target + ",0";
            sc.Save();
        }
    }

    class SetupForm : Form
    {
        readonly CheckBox startup, shortcut, runNow;

        public SetupForm()
        {
            bool update = Installer.IsInstalled;
            Text = "ExplorerTabs Setup";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);
            try { Icon = Icon.ExtractAssociatedIcon(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")); } catch { }

            // Everything auto-sizes from the font, so the layout holds at any display scaling.
            float scale;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            int textWidth = (int)(420 * scale);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var stack = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding((int)(16 * scale))
            };
            var title = new Label { Text = "Install ExplorerTabs", Font = new Font("Segoe UI", 15f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, (int)(8 * scale)) };
            Func<string, Label> Para = text =>
                new Label { Text = text, AutoSize = true, MaximumSize = new Size(textWidth, 0), Margin = new Padding(0, 0, 0, (int)(10 * scale)) };
            var about = Para("Opens new File Explorer windows as tabs in the window you already have, " +
                             "and brings your tabs back when you reopen Explorer, like a browser.");
            var where = Para((update ? "ExplorerTabs is already installed; this updates it and keeps your saved tabs. " : "") +
                             "Installs for your account only. No admin rights needed.");
            startup = new CheckBox { Text = "Start with Windows", Checked = true, AutoSize = true };
            shortcut = new CheckBox { Text = "Add to Start menu", Checked = true, AutoSize = true };
            runNow = new CheckBox { Text = "Start ExplorerTabs now", Checked = true, AutoSize = true };

            var buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Width = textWidth, MinimumSize = new Size(textWidth, 0), Margin = new Padding(0, (int)(14 * scale), 0, 0)
            };
            var cancel = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size((int)(90 * scale), 0), DialogResult = DialogResult.Cancel };
            var install = new Button { Text = update ? "Update" : "Install", AutoSize = true, MinimumSize = new Size((int)(90 * scale), 0) };
            install.Click += (s, e) => DoInstall();
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(install);
            AcceptButton = install; CancelButton = cancel;

            stack.Controls.AddRange(new Control[] { title, about, where, startup, shortcut, runNow, buttons });
            Controls.Add(stack);
        }

        void DoInstall()
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                Installer.Install(startup.Checked, shortcut.Checked, runNow.Checked);
                Cursor = Cursors.Default;
                MessageBox.Show(this,
                    "ExplorerTabs is installed." + (runNow.Checked ? "\n\nLook for the File Explorer icon in the system tray (it may be under the ^ arrow)." : "") +
                    "\n\nTo remove it later: Settings > Apps > Installed apps > ExplorerTabs > Uninstall.",
                    "ExplorerTabs Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                MessageBox.Show(this, "Setup failed:\n" + ex.Message, "ExplorerTabs Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    static class Program
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            bool uninstall = false, silent = false;
            foreach (string a in args)
            {
                string x = a.ToLowerInvariant().TrimStart('/', '-');
                if (x == "uninstall") uninstall = true;
                if (x == "silent" || x == "s" || x == "quiet") silent = true;
            }
            // The same file named ExplorerTabsUninstall.exe (or the installed Uninstall.exe) is the uninstaller.
            if (Path.GetFileNameWithoutExtension(Application.ExecutablePath).IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0)
                uninstall = true;
            SetProcessDPIAware(); // sharp text on scaled displays
            Application.EnableVisualStyles();
            try
            {
                if (uninstall)
                {
                    if (!Installer.AnythingToRemove())
                    {
                        if (!silent) MessageBox.Show("ExplorerTabs isn't installed on this PC, so there is nothing to remove.",
                            "Uninstall ExplorerTabs", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return 0;
                    }
                    if (!silent && MessageBox.Show("Remove ExplorerTabs from this PC?\n\nYour saved tabs and settings are removed too.",
                            "Uninstall ExplorerTabs", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                        return 1;
                    Installer.Uninstall();
                    if (!silent) MessageBox.Show("ExplorerTabs was removed.", "Uninstall ExplorerTabs", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                if (silent) { Installer.Install(true, true, true); return 0; }
                Application.Run(new SetupForm());
                return 0;
            }
            catch (Exception ex)
            {
                if (!silent) MessageBox.Show("Setup failed:\n" + ex.Message, "ExplorerTabs Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 2;
            }
        }
    }
}
