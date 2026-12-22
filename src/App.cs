using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading;
using System.Windows.Forms;

namespace ScreenSnapper
{
    enum TargetMode { None, Area, Window }

    partial class App : ApplicationContext
    {
        const int HK_CAPTURE = 1, HK_FULL = 2, HK_PICK = 3, HK_EDIT = 4, HK_RECORD = 5, HK_PAUSE = 6;

        public Settings Settings;
        readonly HotkeyWindow hotkeys;
        readonly NotifyIcon tray;
        readonly AreaBar bar;
        readonly Outline outline;
        readonly Control sync;
        readonly Namer namer = new Namer();
        readonly SoundPlayer click;
        readonly System.Windows.Forms.Timer followTimer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer delayTimer = new System.Windows.Forms.Timer();
        readonly ToolStripMenuItem miCapture, miFull, miPick, miEdit, miOutline;
        HomeForm home;
        ToolStripMenuItem miUpdate;
        UpdateInfo pendingUpdate;
        SettingsForm settingsForm;

        TargetMode mode = TargetMode.None;
        Rectangle area;
        IntPtr hwnd;
        string windowTitle;
        int shots;
        string lastPath;
        bool picking, quitting, hiddenTipShown;
        bool pending; bool pendingFull; DateTime pendingAt; bool pendingRestoreHome;

        public App(string[] args)
        {
            Settings = Settings.Load();
            sync = new Control();
            sync.CreateControl();

            click = new SoundPlayer(new MemoryStream(MakeClickWav()));
            try { click.Load(); } catch { }

            bar = new AreaBar();
            bar.CaptureClicked += delegate { RequestCapture(false, 0); };
            bar.PickClicked += delegate { Pick(); };
            bar.OutlineClicked += delegate { Settings.ShowOutline = !Settings.ShowOutline; Settings.Save(); UpdateOverlays(); };
            bar.EditClicked += delegate { EditLast(); };
            bar.FolderClicked += delegate { OpenFolder(); };
            bar.HomeClicked += delegate { ShowHome(); };
            bar.CloseClicked += delegate { ClearTarget(); };
            bar.ResetCount += delegate { shots = 0; UpdateCount(); };
            bar.VisibleChanged += delegate { UpdateOverlays(); };
            outline = new Outline();
            bar.WindowListClicked += delegate(object s, EventArgs e) { ShowWindowMenu((Control)s); };

            // tray
            var menu = new ContextMenuStrip();
            miCapture = new ToolStripMenuItem("Capture now", null, delegate { RequestCapture(false, 350); });
            miCapture.Font = new Font(miCapture.Font, FontStyle.Bold);
            miFull = new ToolStripMenuItem("Capture full screen", null, delegate { RequestCapture(true, 350); });
            miPick = new ToolStripMenuItem("Pick area / window…", null, delegate { Pick(); });
            miEdit = new ToolStripMenuItem("Edit last shot", null, delegate { EditLast(); });
            miOutline = new ToolStripMenuItem("Show area bar", null, delegate { ShowBar(); });
            menu.Items.Add(miCapture);
            menu.Items.Add(miFull);
            var miScreen = new ToolStripMenuItem("Full screen takes");
            miScreen.DropDownItems.Add("(loading)");
            miScreen.DropDownOpening += delegate
            {
                miScreen.DropDownItems.Clear();
                foreach (var c in Monitors.Choices())
                {
                    var key = c.Key;
                    var it = new ToolStripMenuItem(c.Value, null, delegate
                    {
                        Settings.FullScreenTarget = key; Settings.Save(); UpdateMenuText();
                        tray.ShowBalloonTip(2500, "Screen Snapper", "Full screen now takes: " + Monitors.Describe(key), ToolTipIcon.Info);
                    });
                    it.Checked = key == Settings.FullScreenTarget;
                    miScreen.DropDownItems.Add(it);
                }
            };
            menu.Items.Add(miScreen);
            menu.Items.Add(new ToolStripMenuItem("Capture in 3 seconds", null, delegate { RequestCapture(false, 3000); }));
            menu.Items.Add(miPick);
            miRecord = new ToolStripMenuItem("Record video", null, delegate { ToggleRecord(null); });
            menu.Items.Insert(2, miRecord);
            var miWin = new ToolStripMenuItem("Lock to window");
            miWin.DropDownItems.Add("(loading)");
            miWin.DropDownOpening += delegate { FillWindowMenu(miWin.DropDownItems); };
            menu.Items.Add(miWin);
            menu.Items.Add(miOutline);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miEdit);
            menu.Items.Add("Open folder", null, delegate { OpenFolder(); });
            menu.Items.Add("Open Screen Snapper window", null, delegate { ShowHome(); });
            menu.Items.Add("Settings…", null, delegate { ShowSettings(); });
            miUpdate = new ToolStripMenuItem("Check for updates…", null, delegate { CheckForUpdates(); });
            menu.Items.Add(miUpdate);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quit", null, delegate { Quit(); });

            tray = new NotifyIcon { ContextMenuStrip = menu, Text = "Screen Snapper by Goobers", Visible = true };
            try { tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { tray.Icon = SystemIcons.Application; }
            tray.MouseDoubleClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowHome(); };

            hotkeys = new HotkeyWindow();
            hotkeys.Pressed += OnHotkey;
            string failed = RegisterHotkeys();

            followTimer.Interval = 250;
            followTimer.Tick += delegate { FollowWindow(); };
            delayTimer.Interval = 100;
            delayTimer.Tick += delegate { DelayTick(); };

            StartSignalThread();
            InitRecording();
            Updater.CleanupOld();
            Installer.RefreshVersionInfo();
            tray.BalloonTipClicked += delegate { if (pendingUpdate != null) Updater.Offer(null, pendingUpdate, Quit); };
            if (Settings.CheckUpdates) Updater.CheckQuietly(sync, OnUpdateFound);
            Installer.SetStartWithWindowsIfInstalled(Settings.StartWithWindows);

            bool trayStart = args.Contains("--tray");
            string areaArg = ArgValue(args, "--area");
            Rectangle startArea;
            if (areaArg != null && TryParseRect(areaArg, out startArea)) SetArea(startArea, true);
            else if (Settings.RememberArea && !Settings.LastArea.IsEmpty && SystemInformation.VirtualScreen.IntersectsWith(Settings.LastArea))
                SetArea(Settings.LastArea, !trayStart);
            UpdateCount();
            UpdateMenuText();

            if (!trayStart && Settings.ShowHomeOnStart) ShowHome();
            if (failed != null)
                tray.ShowBalloonTip(8000, "Screen Snapper: hotkey not available", failed + "\r\nPick another one in Settings › Hotkeys.", ToolTipIcon.Warning);
            else if (trayStart || !Settings.ShowHomeOnStart)
                tray.ShowBalloonTip(3000, "Screen Snapper is ready", Hotkey.Display(Settings.HkCapture) + " = capture,  " + Hotkey.Display(Settings.HkPick) + " = pick area", ToolTipIcon.Info);
        }

        static string ArgValue(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        static bool TryParseRect(string s, out Rectangle r)
        {
            r = Rectangle.Empty;
            var p = s.Split(',');
            int x, y, w, h;
            if (p.Length != 4 || !int.TryParse(p[0], out x) || !int.TryParse(p[1], out y) || !int.TryParse(p[2], out w) || !int.TryParse(p[3], out h) || w < 1 || h < 1) return false;
            r = new Rectangle(x, y, w, h);
            return true;
        }

        // ---------------- hotkeys ----------------
        string RegisterHotkeys()
        {
            hotkeys.UnregisterAll();
            var bad = new System.Collections.Generic.List<string>();
            if (!hotkeys.Register(HK_CAPTURE, Settings.HkCapture)) bad.Add("Capture (" + Settings.HkCapture + ")");
            if (!hotkeys.Register(HK_FULL, Settings.HkFull)) bad.Add("Full screen (" + Settings.HkFull + ")");
            if (!hotkeys.Register(HK_PICK, Settings.HkPick)) bad.Add("Pick area (" + Settings.HkPick + ")");
            if (!hotkeys.Register(HK_EDIT, Settings.HkEdit)) bad.Add("Edit last (" + Settings.HkEdit + ")");
            if (!hotkeys.Register(HK_RECORD, Settings.HkRecord)) bad.Add("Record video (" + Settings.HkRecord + ")");
            if (RecBusy) hotkeys.Register(HK_PAUSE, Settings.HkPause);
            foreach (var hk in new[] { Settings.HkCapture, Settings.HkFull, Settings.HkPick, Settings.HkEdit })
            {
                uint m, v;
                if (Hotkey.TryParse(hk, out m, out v) && m == 0 && v == (uint)Keys.PrintScreen && WindowsOwnsPrintScreen())
                    bad.Add("plain PrintScreen (Windows sends it to the Snipping Tool – turn that off in Windows Settings › Accessibility › Keyboard, or use Ctrl+PrintScreen)");
            }
            string res = bad.Count == 0 ? null : "Already used by Windows or another app: " + string.Join(", ", bad.ToArray()) + ".";
            Log.Write("Hotkeys registered" + (res == null ? " (all OK)" : ": " + res));
            return res;
        }

        static bool WindowsOwnsPrintScreen()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard"))
                {
                    var v = k == null ? null : k.GetValue("PrintScreenKeyForSnippingEnabled");
                    return v == null || Convert.ToInt32(v) != 0; // on by default in Windows 11
                }
            }
            catch { return true; }
        }

        void OnHotkey(int id)
        {
            Log.Write("Hotkey " + id);
            switch (id)
            {
                case HK_CAPTURE: RequestCapture(false, 0); break;
                case HK_FULL: RequestCapture(true, 0); break;
                case HK_PICK: Pick(); break;
                case HK_EDIT: EditLast(); break;
                case HK_RECORD: ToggleRecord(null); break;
                case HK_PAUSE: TogglePause(); break;
            }
        }

        public static string ShortScreenName(string target)
        {
            if (target == Monitors.All) return "all monitors";
            if (target == Monitors.Mouse) return "monitor with the mouse";
            foreach (var sc in Screen.AllScreens)
                if (string.Equals(sc.DeviceName, target, StringComparison.OrdinalIgnoreCase)) return "monitor " + Monitors.Number(sc);
            return "monitor with the mouse";
        }

        void UpdateMenuText()
        {
            miCapture.ShortcutKeyDisplayString = Hotkey.Display(Settings.HkCapture);
            miFull.ShortcutKeyDisplayString = Hotkey.Display(Settings.HkFull);
            miFull.Text = "Capture full screen (" + ShortScreenName(Settings.FullScreenTarget) + ")";
            miPick.ShortcutKeyDisplayString = Hotkey.Display(Settings.HkPick);
            miEdit.ShortcutKeyDisplayString = Hotkey.Display(Settings.HkEdit);
            miRecord.ShortcutKeyDisplayString = Hotkey.Display(Settings.HkRecord);
            if (home != null) home.UpdateStatus();
        }

        // ---------------- target ----------------
        public string TargetDescription
        {
            get
            {
                switch (mode)
                {
                    case TargetMode.Area: return "Target: area " + area.Width + " × " + area.Height + " at " + area.X + ", " + area.Y + "      Shots this session: " + shots;
                    case TargetMode.Window:
                        return "Target: window \"" + windowTitle + "\"" + (Settings.WindowClientOnly ? " (inside only)" : "") + "      Shots this session: " + shots;
                    default: return "No area picked yet – the capture hotkey takes the monitor under the mouse. Click \"Pick area\" to set one.";
                }
            }
        }

        void SetArea(Rectangle r, bool showBar)
        {
            mode = TargetMode.Area; area = r; hwnd = IntPtr.Zero; windowTitle = null;
            followTimer.Stop();
            Settings.LastArea = r; Settings.Save();
            bar.SetTitle("Area " + r.Width + " × " + r.Height, "Area " + r.Width + " × " + r.Height + " at " + r.X + ", " + r.Y + "\r\nDrag here to move the bar.");
            bar.UserMoved = false;
            if (showBar) ShowBar(); else UpdateOverlays();
            if (home != null) home.UpdateStatus();
        }

        void SetWindow(IntPtr h, string title)
        {
            if (RecBusy) { Warn("Stop the recording first, then pick another window."); return; }
            mode = TargetMode.Window; hwnd = h; windowTitle = title ?? "window";
            string t = windowTitle.Length > 26 ? windowTitle.Substring(0, 26) + "…" : windowTitle;
            bar.SetTitle("Window: " + t, "Locked to window: " + windowTitle + "\r\nThe outline follows it when it moves.\r\nDrag here to move the bar.");
            bar.UserMoved = false;
            followTimer.Start();
            ShowBar();
            if (home != null) home.UpdateStatus();
        }

        void ClearTarget()
        {
            mode = TargetMode.None; hwnd = IntPtr.Zero; followTimer.Stop();
            Settings.LastArea = Rectangle.Empty; Settings.Save();
            bar.Hide(); outline.Hide();
            if (home != null) home.UpdateStatus();
        }

        Rectangle CurrentRect()
        {
            if (mode == TargetMode.Area) return area;
            if (mode == TargetMode.Window && Native.IsWindow(hwnd)) return Capture.WindowRect(hwnd, Settings.WindowClientOnly);
            return Rectangle.Empty;
        }

        void ShowBar()
        {
            if (RecBusy) { outline.Hide(); return; } // the recording bar is showing instead
            if (mode == TargetMode.None)
            {
                bar.SetTitle("No area – click ↻ to pick", "No area picked yet");
                var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
                if (!bar.UserMoved) bar.Location = new Point(wa.Right - bar.Width - 20, wa.Bottom - bar.Height - 20);
            }
            else PlaceBar(CurrentRect());
            bar.Show();
            bar.BringToFront();
            UpdateOverlays();
        }

        void PlaceBar(Rectangle r)
        {
            if (r.IsEmpty) return;
            var wa = Screen.FromRectangle(r).WorkingArea;
            var b = bar.Size;
            int gap = outline.Thickness + 6;
            Point p;
            if (!bar.UserMoved && Outline.FillsMonitor(r))
            {
                // The target (e.g. a full-screen game) fills its monitor: put the bar on another monitor.
                var other = Screen.AllScreens.FirstOrDefault(sc => !sc.Bounds.IntersectsWith(Rectangle.Inflate(r, -4, -4)));
                if (other != null) wa = other.WorkingArea;
                p = new Point(wa.Left + (wa.Width - b.Width) / 2, wa.Bottom - b.Height - 12);
            }
            else if (bar.UserMoved) p = bar.Location;
            else
            {
                p = new Point(r.Left, r.Bottom + gap);
                if (p.Y + b.Height > wa.Bottom) p.Y = r.Top - gap - b.Height;
                if (p.Y < wa.Top) p = new Point(r.Left + 10, r.Top + 10);
            }
            p.X = Math.Max(wa.Left, Math.Min(p.X, wa.Right - b.Width));
            p.Y = Math.Max(wa.Top, Math.Min(p.Y, wa.Bottom - b.Height));
            bar.Location = p;
        }

        void UpdateOverlays()
        {
            if (RecBusy) return;
            bar.SetOutlineShown(Settings.ShowOutline);
            var r = CurrentRect();
            bool show = Settings.ShowOutline && bar.Visible && !r.IsEmpty && !picking && !(mode == TargetMode.Window && Native.IsIconic(hwnd));
            if (show) { outline.SetTarget(r); if (!outline.Visible) outline.Show(); }
            else if (outline.Visible) outline.Hide();
        }

        // ---------------- window list ----------------
        void FillWindowMenu(ToolStripItemCollection items)
        {
            items.Clear();
            System.Collections.Generic.List<WinInfo> wins;
            try { wins = ScreenSnapper.Capture.ListWindows(false); } catch { wins = new System.Collections.Generic.List<WinInfo>(); }
            var seen = new System.Collections.Generic.HashSet<IntPtr>();
            foreach (var w in wins)
            {
                if (w.Bounds.Width < 160 || w.Bounds.Height < 120 || !seen.Add(w.Handle)) continue;
                string t = w.Title.Length > 60 ? w.Title.Substring(0, 60) + "\u2026" : w.Title;
                var ww = w;
                var it = new ToolStripMenuItem(t + "      " + w.Bounds.Width + " \u00D7 " + w.Bounds.Height, null, delegate { SetWindow(ww.Handle, ww.Title); });
                if (mode == TargetMode.Window && ww.Handle == hwnd) it.Checked = true;
                items.Add(it);
            }
            if (items.Count == 0) items.Add(new ToolStripMenuItem("No windows found") { Enabled = false });
        }

        public void ShowWindowMenu(Control anchor)
        {
            var m = new ContextMenuStrip();
            FillWindowMenu(m.Items);
            m.Closed += delegate { BeginInvokeSafe(delegate { m.Dispose(); }); };
            m.Show(anchor, new Point(0, anchor.Height));
        }

        /// <summary>Menu of monitors: click one = capture it now and remember it for the full-screen hotkey.</summary>
        public void ShowFullScreenMenu(Control anchor) { ShowFullScreenMenu(anchor, true); }

        public void ShowFullScreenMenu(Control anchor, bool captureNow)
        {
            var m = new ContextMenuStrip();
            m.Items.Add(new ToolStripLabel(captureNow ? "Capture which screen?" : "Full screen takes:  (remembered, also for " + Hotkey.Display(Settings.HkFull) + ")") { ForeColor = Color.DimGray });
            foreach (var c in Monitors.Choices())
            {
                var key = c.Key;
                var it = new ToolStripMenuItem(c.Value, null, delegate
                {
                    Settings.FullScreenTarget = key; Settings.Save(); UpdateMenuText();
                    if (captureNow) RequestCapture(true, 350);
                });
                it.Checked = key == Settings.FullScreenTarget;
                m.Items.Add(it);
            }
            m.Closed += delegate { BeginInvokeSafe(delegate { m.Dispose(); }); };
            m.Show(anchor, new Point(0, anchor.Height));
        }

        void BeginInvokeSafe(Action a) { try { sync.BeginInvoke(a); } catch { } }

        void FollowWindow()
        {
            if (mode != TargetMode.Window) { followTimer.Stop(); return; }
            if (!Native.IsWindow(hwnd))
            {
                bar.SetTitle("Window closed – pick again", "The locked window was closed.");
                outline.Hide();
                return;
            }
            UpdateOverlays();
        }

        // ---------------- pick ----------------
        public void Pick()
        {
            if (picking) return;
            if (RecBusy) { Warn("Stop the recording first, then pick a new area."); return; }
            picking = true;
            bool barWasVisible = bar.Visible;
            bar.Hide(); outline.Hide();
            bool homeWasVisible = home != null && home.Visible && home.WindowState != FormWindowState.Minimized;
            if (homeWasVisible) home.Hide();
            try
            {
                if (homeWasVisible) { Application.DoEvents(); Thread.Sleep(150); }
                using (var p = new PickerForm(Settings.WindowClientOnly))
                {
                    p.ShowDialog();
                    Log.Write("Pick result: " + p.ResultKind + " " + p.ResultRect + " hwnd=" + p.ResultHwnd + " title=" + p.ResultTitle);
                    picking = false;
                    if (p.ResultKind == PickKind.Area) SetArea(p.ResultRect, true);
                    else if (p.ResultKind == PickKind.Window) SetWindow(p.ResultHwnd, p.ResultTitle);
                    else if (barWasVisible) ShowBar();
                }
            }
            catch (Exception ex) { Warn("Could not open the picker: " + ex.Message); }
            finally
            {
                picking = false;
                if (homeWasVisible) home.Show();
                UpdateOverlays();
            }
        }

        // ---------------- capture ----------------
        public void RequestCapture(bool full, int minDelayMs)
        {
            if (picking || pending) return;
            int ms = Math.Max(Settings.DelaySeconds * 1000, minDelayMs);
            pendingRestoreHome = false;
            if (home != null && home.Visible && home.ContainsFocus)
            {
                // Clicked from the launcher: get it out of the way first
                home.Hide();
                pendingRestoreHome = true;
                ms = Math.Max(ms, 300);
            }
            if (ms <= 0) { DoCapture(full); return; }
            pending = true; pendingFull = full; pendingAt = DateTime.Now.AddMilliseconds(ms);
            delayTimer.Start();
            DelayTick();
        }

        void DelayTick()
        {
            double left = (pendingAt - DateTime.Now).TotalMilliseconds;
            if (left > 0)
            {
                if (left > 600) bar.SetStatus("Capturing in " + Math.Ceiling(left / 1000) + "…");
                return;
            }
            delayTimer.Stop();
            bar.SetStatus(null);
            pending = false;
            DoCapture(pendingFull);
            if (pendingRestoreHome && home != null) { home.Show(); pendingRestoreHome = false; }
        }

        void DoCapture(bool full)
        {
            Rectangle r;
            string winName = null;
            if (full) r = Monitors.Resolve(Settings.FullScreenTarget);
            else if (mode == TargetMode.Area) r = area;
            else if (mode == TargetMode.Window)
            {
                if (!Native.IsWindow(hwnd)) { Warn("The locked window was closed. Pick a new area or window."); return; }
                if (Native.IsIconic(hwnd)) { Warn("The locked window is minimized. Restore it first."); return; }
                r = Capture.WindowRect(hwnd, Settings.WindowClientOnly);
                winName = Native.WindowTitle(hwnd);
                if (winName.Length == 0) winName = windowTitle;
            }
            else r = Screen.FromPoint(Cursor.Position).Bounds;

            Bitmap raw;
            try { raw = Capture.Grab(r, Settings.IncludeCursor); }
            catch (Exception ex) { Warn("Capture failed: " + ex.Message); return; }
            if (raw == null) { Warn("The area is off-screen. Pick it again."); return; }

            if (Settings.Sound) try { click.Play(); } catch { }
            if (Settings.Flash) try { outline.Blink(); } catch { }

            Bitmap final = raw;
            try { final = Capture.Decorate(raw, Settings); } catch { }
            if (final != raw) raw.Dispose();

            string path;
            try { path = namer.Next(Settings, winName ?? (mode == TargetMode.Window ? windowTitle : null)); }
            catch (Exception ex) { final.Dispose(); Warn("Bad save folder or file name: " + ex.Message); return; }

            if (Settings.CopyToClipboard) try { Clipboard.SetImage(final); } catch { }

            shots++;
            lastPath = path;
            UpdateCount();
            bar.Pulse();

            var s = Settings;
            bool openEditor = s.OpenEditorAfterCapture;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = null;
                try { Capture.SaveImage(final, path, s.Format, s.JpegQuality); }
                catch (Exception ex) { err = ex.Message; }
                finally { final.Dispose(); }
                try
                {
                    sync.BeginInvoke(new Action(delegate
                    {
                        if (err != null) { Warn("Could not save " + Path.GetFileName(path) + ": " + err); return; }
                        Log.Write("Saved " + path + "  rect=" + r);
                        if (home != null) home.AddShot(path);
                        if (openEditor) OpenEditor(path);
                    }));
                }
                catch { }
            });
        }

        void UpdateCount()
        {
            bar.SetCount(shots, lastPath == null ? null : Path.GetFileName(lastPath));
            string t = "Screen Snapper – " + shots + " shot" + (shots == 1 ? "" : "s");
            tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
            if (home != null) home.UpdateStatus();
        }

        void Warn(string msg)
        {
            Log.Write("WARN " + msg);
            try { SystemSounds.Exclamation.Play(); } catch { }
            tray.ShowBalloonTip(4000, "Screen Snapper", msg, ToolTipIcon.Warning);
        }

        // ---------------- windows ----------------
        void OnUpdateFound(UpdateInfo u)
        {
            pendingUpdate = u;
            miUpdate.Text = "Update to " + u.Version + " available – install…";
            miUpdate.Font = new Font(miUpdate.Font, FontStyle.Bold);
            if (home != null) home.ShowUpdateAvailable(u.Version.ToString());
            tray.ShowBalloonTip(6000, "Screen Snapper update", "Version " + u.Version + " is out. Click here to install it.", ToolTipIcon.Info);
        }

        public void CheckForUpdates()
        {
            IWin32Window owner = home != null && home.Visible ? home : null;
            if (pendingUpdate != null) Updater.Offer(owner, pendingUpdate, Quit);
            else Updater.CheckInteractive(owner, Quit);
        }

        public void ShowHome()
        {
            if (home == null || home.IsDisposed)
            {
                home = new HomeForm(this);
                home.Renamed += delegate(string oldP, string newP)
                {
                    if (string.Equals(lastPath, oldP, StringComparison.OrdinalIgnoreCase)) lastPath = newP;
                    Log.Write("Renamed " + oldP + " -> " + newP);
                    UpdateCount();
                };
            }
            home.Show();
            if (home.WindowState == FormWindowState.Minimized) home.WindowState = FormWindowState.Normal;
            home.Activate();
            Native.SetForegroundWindow(home.Handle);
            home.UpdateStatus();
        }

        public void NotifyHiddenToTray()
        {
            if (hiddenTipShown) return;
            hiddenTipShown = true;
            tray.ShowBalloonTip(3000, "Screen Snapper is still running", "Hotkeys keep working. Right-click the tray icon to quit.", ToolTipIcon.Info);
        }

        public void ShowSettings()
        {
            if (settingsForm != null && !settingsForm.IsDisposed) { settingsForm.Activate(); return; }
            hotkeys.UnregisterAll(); // so the hotkey boxes can see the keys
            settingsForm = new SettingsForm(Settings);
            settingsForm.FormClosed += delegate
            {
                var f = settingsForm; settingsForm = null;
                if (f.DialogResult == DialogResult.OK && f.Result != null)
                {
                    f.Result.LastArea = Settings.LastArea;
                    bool folderChanged = f.Result.Folder != Settings.Folder;
                    Settings = f.Result;
                    Settings.Save();
                    namer.Reset();
                    Installer.SetStartWithWindowsIfInstalled(Settings.StartWithWindows);
                    if (folderChanged && home != null) home.RefreshRecent();
                }
                string failed = RegisterHotkeys();
                if (failed != null) MessageBox.Show(failed + "\r\nPick another hotkey in Settings › Hotkeys.", "Screen Snapper", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UpdateMenuText();
                UpdateOverlays();
            };
            settingsForm.Show();
            settingsForm.Activate();
            Native.SetForegroundWindow(settingsForm.Handle);
        }

        public void OpenEditor(string path)
        {
            if (path == null || !File.Exists(path)) { Warn("No shot to edit yet."); return; }
            if (Media.IsVideo(path)) { OpenVideo(path); return; }
            if (Media.IsGif(path)) { ShellOpen(path); return; }
            try
            {
                var ed = new Editor(path, Settings);
                ed.Saved += delegate(string saved) { if (home != null) { if (string.Equals(saved, path, StringComparison.OrdinalIgnoreCase)) home.ReloadShot(saved); else home.RefreshRecent(); } };
                ed.Show();
                ed.Activate();
                Native.SetForegroundWindow(ed.Handle);
            }
            catch (Exception ex) { Warn("Could not open the editor: " + ex.Message); }
        }

        void EditLast()
        {
            string p = lastPath;
            if (p == null || !File.Exists(p))
            {
                try
                {
                    p = new DirectoryInfo(Settings.Folder).GetFiles()
                        .Where(f => f.Extension.Equals(".png", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName).FirstOrDefault();
                }
                catch { p = null; }
            }
            OpenEditor(p);
        }

        public void OpenFolder()
        {
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                if (lastPath != null && File.Exists(lastPath)) ShowInFolder(lastPath);
                else Process.Start("explorer.exe", "\"" + Settings.Folder + "\"");
            }
            catch (Exception ex) { Warn("Could not open the folder: " + ex.Message); }
        }

        public void OpenReadme()
        {
            string p = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "README.md");
            if (!File.Exists(p)) p = Path.Combine(Installer.InstallDir, "README.md");
            if (File.Exists(p)) ShellOpen(p);
            else MessageBox.Show("README.md was not found next to the exe.", "Screen Snapper");
        }

        public static void ShellOpen(string p)
        {
            try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); } catch { }
        }

        public static void ShowInFolder(string p)
        {
            try { Process.Start("explorer.exe", "/select,\"" + p + "\""); } catch { }
        }

        public void Quit()
        {
            if (quitting) return;
            FinishRecordingNow();
            quitting = true;
            Settings.Save();
            hotkeys.Dispose();
            tray.Visible = false;
            tray.Dispose();
            foreach (Form f in Application.OpenForms.Cast<Form>().ToList())
            {
                var hf = f as HomeForm;
                if (hf != null) hf.ReallyClose = true;
                try { f.Close(); } catch { }
            }
            ExitThread();
        }

        // ---------------- second-instance signals ----------------
        public const string ShowEventName = "Local\\ScreenSnapper.Show";
        public const string QuitEventName = "Local\\ScreenSnapper.Quit";

        void StartSignalThread()
        {
            var showEv = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            var quitEv = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
            var t = new Thread(delegate()
            {
                while (true)
                {
                    int i = WaitHandle.WaitAny(new WaitHandle[] { showEv, quitEv });
                    try
                    {
                        if (i == 0) sync.BeginInvoke(new Action(ShowHome));
                        else { sync.BeginInvoke(new Action(Quit)); return; }
                    }
                    catch { return; }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        // ---------------- sound ----------------
        static byte[] MakeClickWav()
        {
            int rate = 44100, n = rate * 70 / 1000;
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write("RIFF".ToCharArray()); w.Write(36 + n * 2); w.Write("WAVE".ToCharArray());
            w.Write("fmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(n * 2);
            var rnd = new Random(7);
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate;
                double env = Math.Exp(-t * 90);
                double s = Math.Sin(2 * Math.PI * 2100 * t) * 0.45 + Math.Sin(2 * Math.PI * 1150 * t) * 0.3 + (rnd.NextDouble() - 0.5) * 0.25 * Math.Exp(-t * 300);
                w.Write((short)(s * env * 14000));
            }
            w.Flush();
            return ms.ToArray();
        }
    }
}

namespace ScreenSnapper
{
    static class Log
    {
        static readonly object gate = new object();
        public static void Write(string msg)
        {
            try
            {
                lock (gate)
                {
                    System.IO.Directory.CreateDirectory(Settings.DataDir);
                    string p = System.IO.Path.Combine(Settings.DataDir, "log.txt");
                    var fi = new System.IO.FileInfo(p);
                    if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                    System.IO.File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + "\r\n");
                }
            }
            catch { }
        }
    }
}
