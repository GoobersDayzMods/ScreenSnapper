using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenSnapper
{
    /// <summary>Per-user install: no admin rights, no extra downloads.</summary>
    static class Installer
    {
        public const string AppName = "ScreenSnapper";            // folder, exe and registry names
        public const string DisplayName = "Screen Snapper by Goobers";
        const string LnkName = "Screen Snapper";
        public const string Version = "1.2.0";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ScreenSnapper";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static string InstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName); }
        }
        public static string InstalledExe { get { return Path.Combine(InstallDir, AppName + ".exe"); } }
        static string StartMenuLnk
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), LnkName + ".lnk"); }
        }
        static string DesktopLnk
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), LnkName + ".lnk"); }
        }

        public static bool IsRunningInstalled
        {
            get { return string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase); }
        }

        public static bool IsInstalled { get { return File.Exists(InstalledExe); } }

        /// <summary>Shows the install dialog. Returns true if the installed copy was started (caller should exit).</summary>
        public static bool RunInstallDialog(IWin32Window owner)
        {
            using (var f = new Form())
            {
                f.Text = "Install Screen Snapper";
                f.AutoScaleDimensions = new SizeF(96f, 96f);
                f.AutoScaleMode = AutoScaleMode.Dpi;
                f.Font = new Font("Segoe UI", 9f);
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = f.MinimizeBox = false;
                f.StartPosition = FormStartPosition.CenterScreen;
                f.ClientSize = new Size(440, 230);
                try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                var head = new Label { Text = "Install Screen Snapper " + Version, Font = new Font("Segoe UI", 13f, FontStyle.Bold), Location = new Point(16, 14), AutoSize = true };
                var info = new Label
                {
                    Text = "Installs for your Windows user only (no admin needed) to:\r\n" + InstallDir,
                    Location = new Point(18, 50), Size = new Size(410, 40)
                };
                var cStart = new CheckBox { Text = "Start Menu shortcut", Checked = true, Location = new Point(20, 96), AutoSize = true };
                var cDesk = new CheckBox { Text = "Desktop shortcut", Checked = true, Location = new Point(20, 120), AutoSize = true };
                var cRun = new CheckBox { Text = "Start with Windows (tray icon, hotkeys ready)", Checked = false, Location = new Point(20, 144), AutoSize = true };
                var ok = new Button { Text = "Install", Location = new Point(250, 188), Size = new Size(86, 28) };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(342, 188), Size = new Size(86, 28) };
                f.Controls.AddRange(new Control[] { head, info, cStart, cDesk, cRun, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                bool started = false;
                ok.Click += delegate
                {
                    try
                    {
                        Install(cStart.Checked, cDesk.Checked, cRun.Checked);
                        var s = Settings.Load(); s.StartWithWindows = cRun.Checked; s.Save();
                        Process.Start(InstalledExe, "--after-install");
                        started = true;
                        f.DialogResult = DialogResult.OK;
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(f, "Install failed:\r\n" + ex.Message, "Screen Snapper", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                };
                f.ShowDialog(owner);
                return started;
            }
        }

        public static void Install(bool startMenu, bool desktop, bool startWithWindows)
        {
            Directory.CreateDirectory(InstallDir);
            if (!IsRunningInstalled)
            {
                // Retry a few times in case an old installed copy is still closing
                for (int i = 0; ; i++)
                {
                    try { File.Copy(Application.ExecutablePath, InstalledExe, true); break; }
                    catch (IOException) { if (i >= 10) throw; System.Threading.Thread.Sleep(300); }
                }
            }
            RemoveOldShortcuts();
            if (startMenu) CreateShortcut(StartMenuLnk, InstalledExe, "", "Take lots of screenshots quickly");
            if (desktop) CreateShortcut(DesktopLnk, InstalledExe, "", "Take lots of screenshots quickly");
            SetStartWithWindows(startWithWindows, InstalledExe);

            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", DisplayName);
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", "Goobers");
                k.SetValue("DisplayIcon", InstalledExe + ",0");
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + InstalledExe + "\" --uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
            }
        }

        /// <summary>Shortcuts from the first builds were called ScreenSnapper.lnk.</summary>
        static void RemoveOldShortcuts()
        {
            foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) })
                try { var old = Path.Combine(dir, AppName + ".lnk"); if (File.Exists(old)) File.Delete(old); } catch { }
        }

        static void CreateShortcut(string lnk, string target, string args, string desc)
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            dynamic shell = Activator.CreateInstance(t);
            try
            {
                dynamic sc = shell.CreateShortcut(lnk);
                sc.TargetPath = target;
                sc.Arguments = args;
                sc.WorkingDirectory = Path.GetDirectoryName(target);
                sc.Description = desc;
                sc.IconLocation = target + ",0";
                sc.Save();
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sc);
            }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
        }

        public static void SetStartWithWindows(bool on, string exe)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(AppName, "\"" + exe + "\" --tray");
                    else if (k.GetValue(AppName) != null) k.DeleteValue(AppName, false);
                }
            }
            catch { }
        }

        /// <summary>Keeps the Windows Run entry in step with the setting, pointing at this exe.</summary>
        public static void SetStartWithWindowsIfInstalled(bool on)
        {
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SCREENSNAPPER_DATA"))) return; // test run: leave the real entry alone
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    string want = "\"" + Application.ExecutablePath + "\" --tray";
                    var cur = k == null ? null : k.GetValue(AppName) as string;
                    if (on && cur == want) return;
                    if (!on && cur == null) return;
                }
            }
            catch { }
            SetStartWithWindows(on, Application.ExecutablePath);
        }

        /// <summary>After a self-update the exe is new but the Apps list still shows the old version: fix that.</summary>
        public static void RefreshVersionInfo()
        {
            if (!IsRunningInstalled) return;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey, true))
                {
                    if (k == null) return;
                    if ((k.GetValue("DisplayVersion") as string) != Version) k.SetValue("DisplayVersion", Version);
                    if ((k.GetValue("DisplayName") as string) != DisplayName) k.SetValue("DisplayName", DisplayName);
                    if ((k.GetValue("Publisher") as string) != "Goobers") k.SetValue("Publisher", "Goobers");
                }
            }
            catch { }
        }

        public static void Uninstall()
        {
            var r = MessageBox.Show("Remove Screen Snapper from this PC?\r\n\r\nYour screenshots and videos are kept.", "Uninstall Screen Snapper",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;
            bool delSettings = MessageBox.Show("Also delete Screen Snapper's settings?", "Uninstall Screen Snapper",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

            SetStartWithWindows(false, InstalledExe);
            try { if (File.Exists(StartMenuLnk)) File.Delete(StartMenuLnk); } catch { }
            try { if (File.Exists(DesktopLnk)) File.Delete(DesktopLnk); } catch { }
            RemoveOldShortcuts();
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            if (delSettings) try { Directory.Delete(Settings.DataDir, true); } catch { }

            try { if (Directory.Exists(Ffmpeg.LocalDir)) Directory.Delete(Ffmpeg.LocalDir, true); } catch { } // FFmpeg and thumbnails

            // The exe cannot delete itself while running: let cmd remove the folder after we exit.
            if (Directory.Exists(InstallDir))
            {
                var psi = new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & rmdir /s /q \"" + InstallDir + "\"")
                {
                    CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath()
                };
                try { Process.Start(psi); } catch { }
            }
            MessageBox.Show("Screen Snapper was removed.", "Uninstall Screen Snapper", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
