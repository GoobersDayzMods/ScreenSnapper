using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("ScreenSnapper")]
[assembly: System.Reflection.AssemblyProduct("ScreenSnapper")]
[assembly: System.Reflection.AssemblyDescription("Quick screenshots for wiki pages")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.0.0")]

namespace ScreenSnapper
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Per-monitor DPI awareness: all coordinates are real pixels on every monitor.
            bool dpiOk = false;
            try { dpiOk = Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            if (!dpiOk) { try { Native.SetProcessDpiAwareness(2); } catch { try { Native.SetProcessDPIAware(); } catch { } } }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool created;
            using (var mutex = new Mutex(true, "Local\\ScreenSnapper.SingleInstance", out created))
            {
                if (args.Contains("--uninstall"))
                {
                    if (!created) { Signal(App.QuitEventName); try { mutex.WaitOne(6000); } catch (AbandonedMutexException) { } }
                    Installer.Uninstall();
                    return;
                }
                if (!created && args.Contains("--after-install"))
                {
                    // The copy that ran the installer is closing; wait for it.
                    try { created = mutex.WaitOne(6000); } catch (AbandonedMutexException) { created = true; }
                }
                if (!created && !Installer.IsRunningInstalled && Installer.IsInstalled && !args.Contains("--portable"))
                {
                    // A new download was started while the installed copy runs: offer to update it.
                    var up = MessageBox.Show("Screen Snapper is already running.\r\n\r\nUpdate it to this version? (The running copy closes, this version gets installed and started.)",
                        "Update Screen Snapper", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (up == DialogResult.Yes)
                    {
                        Signal(App.QuitEventName);
                        bool got;
                        try { got = mutex.WaitOne(8000); } catch (AbandonedMutexException) { got = true; }
                        if (!got) { MessageBox.Show("The running copy did not close. Quit it from the tray icon and try again.", "Screen Snapper"); return; }
                        mutex.ReleaseMutex();
                        Installer.RunInstallDialog(null);
                        return;
                    }
                }
                if (!created)
                {
                    // Already running: bring up its window instead.
                    if (!Signal(App.ShowEventName))
                        MessageBox.Show("Screen Snapper is already running. Look for its icon in the system tray.", "Screen Snapper");
                    return;
                }

                // First run of a downloaded copy: offer to install.
                if (!Installer.IsRunningInstalled && !args.Contains("--portable") && !args.Contains("--tray") && !args.Contains("--area"))
                {
                    var marker = System.IO.Path.Combine(Settings.DataDir, "install-asked");
                    if (!System.IO.File.Exists(marker))
                    {
                        try { System.IO.Directory.CreateDirectory(Settings.DataDir); System.IO.File.WriteAllText(marker, DateTime.Now.ToString("s")); } catch { }
                        var r = MessageBox.Show("Install Screen Snapper on this PC?\r\n\r\nYes = install (Start Menu shortcut, uninstaller, optional start with Windows).\r\nNo = just run it from here.\r\n\r\nYou can install later from the ScreenSnapper window.",
                            "Screen Snapper", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                        if (r == DialogResult.Yes)
                        {
                            mutex.ReleaseMutex();
                            if (Installer.RunInstallDialog(null)) return;
                            mutex.WaitOne(0);
                        }
                    }
                }

                var app = new App(args);
                Application.Run(app);
                GC.KeepAlive(mutex);
            }
        }

        static bool Signal(string name)
        {
            try
            {
                using (var ev = EventWaitHandle.OpenExisting(name)) ev.Set();
                return true;
            }
            catch { return false; }
        }
    }
}
