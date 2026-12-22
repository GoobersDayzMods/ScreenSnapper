using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ScreenSnapper
{
    /// <summary>Recording side of the app: countdown, bar, outline, saving, trim window.</summary>
    partial class App
    {
        Recorder rec;
        RecordBar recBar;
        Outline recOutline;
        ToolStripMenuItem miRecord;
        readonly System.Windows.Forms.Timer recTimer = new System.Windows.Forms.Timer();
        RecOptions recOpt;           // set from countdown to stop
        DateTime recStartAt;
        bool recSaving, recRestoreHome, recBarWasVisible;
        IntPtr recHwnd;
        string recWindow, recPath;

        bool RecBusy { get { return recOpt != null || recSaving; } }

        void InitRecording()
        {
            recOutline = new Outline();
            recBar = new RecordBar();
            recBar.PauseClicked += TogglePause;
            recBar.StopClicked += StopRecording;
            recBar.DiscardClicked += AskDiscard;
            recTimer.Interval = 100;
            recTimer.Tick += delegate { RecTick(); };
            ThreadPool.QueueUserWorkItem(delegate { Recorder.CleanUp(); });
        }

        /// <summary>Start or stop. full: true = full screen, false = the area/window, null = area if there is one.</summary>
        public void ToggleRecord(bool? full)
        {
            if (recSaving || picking) return;
            if (recOpt != null) { StopRecording(); return; }

            if (!Ffmpeg.Ensure(home != null && home.Visible ? home : null)) return;
            bool whole = full ?? mode == TargetMode.None;
            Rectangle r;
            recHwnd = IntPtr.Zero; recWindow = null;
            if (whole) r = Monitors.Resolve(Settings.FullScreenTarget);
            else if (mode == TargetMode.Window)
            {
                if (!Native.IsWindow(hwnd)) { Warn("The locked window was closed. Pick a new area or window."); return; }
                if (Native.IsIconic(hwnd)) { Warn("The locked window is minimized. Restore it first."); return; }
                r = Capture.WindowRect(hwnd, Settings.WindowClientOnly);
                recHwnd = hwnd; recWindow = windowTitle;
            }
            else r = area;

            recOpt = new RecOptions
            {
                Rect = r, Fps = Settings.RecFps, Quality = Settings.RecQuality, MaxHeight = Settings.RecMaxHeight,
                PcSound = Settings.RecPcSound, Mic = Settings.RecMic, Cursor = Settings.RecCursor
            };
            recBarWasVisible = bar.Visible;
            bar.Hide(); outline.Hide();
            recRestoreHome = false;
            if (home != null && home.Visible && home.WindowState != FormWindowState.Minimized && home.Bounds.IntersectsWith(r)) { home.Hide(); recRestoreHome = true; }
            recOutline.SetTarget(r); recOutline.Show();
            PlaceRecBar(r);
            recBar.Show();
            hotkeys.Register(HK_PAUSE, Settings.HkPause);
            miRecord.Text = "Stop recording";
            Ffmpeg.WarmUp();
            recStartAt = DateTime.Now.AddSeconds(Settings.RecCountdown);
            recTimer.Start();
            RecTick();
        }

        void PlaceRecBar(Rectangle r)
        {
            var sc = Screen.FromRectangle(r);
            Point p;
            if (Outline.FillsMonitor(r))
            {
                // Another monitor if there is one; else the top corner (it is not in the video either way).
                var other = Screen.AllScreens.FirstOrDefault(x => !x.Bounds.IntersectsWith(Rectangle.Inflate(r, -4, -4)));
                var wa = (other ?? sc).WorkingArea;
                p = other != null ? new Point(wa.Left + (wa.Width - recBar.Width) / 2, wa.Bottom - recBar.Height - 12) : new Point(wa.Right - recBar.Width - 12, wa.Top + 12);
            }
            else
            {
                var wa = sc.WorkingArea;
                int gap = recOutline.Thickness + 6;
                p = new Point(r.Left, r.Bottom + gap);
                if (p.Y + recBar.Height > wa.Bottom) p.Y = r.Top - gap - recBar.Height;
                if (p.Y < wa.Top) p.Y = wa.Bottom - recBar.Height - 12;
                p.X = Math.Max(wa.Left, Math.Min(p.X, wa.Right - recBar.Width));
            }
            recBar.Location = p;
        }

        void RecTick()
        {
            if (recOpt == null) return;
            if (rec == null)
            {
                double left = (recStartAt - DateTime.Now).TotalSeconds;
                if (left > 0) { recBar.Update(Math.Ceiling(left).ToString("0"), "Get ready…", true, false, false); return; }
                if (Settings.Sound && Settings.RecCountdown > 0) try { click.Play(); } catch { }
                rec = new Recorder(recOpt, sync);
                rec.Failed += delegate(string m) { EndRecordUi(); Warn("Recording failed: " + m); };
                rec.Start();
                if (rec == null) return;
            }
            double t = rec.Elapsed;
            bool paused = rec.State == RecState.Paused;
            string info = paused ? "Paused" : rec.State == RecState.Starting ? "Starting…" : recOpt.Rect.Width + " × " + recOpt.Rect.Height + ", " + recOpt.Fps + " fps";
            if (rec.State == RecState.Recording)
            {
                if (rec.SoundError != null) info = "No sound! " + rec.SoundError;
                if (recHwnd != IntPtr.Zero)
                {
                    if (!Native.IsWindow(recHwnd)) { StopRecording(); return; }
                    var now = Capture.WindowRect(recHwnd, Settings.WindowClientOnly);
                    if (Native.IsIconic(recHwnd) || Math.Abs(now.X - recOpt.Rect.X) > 2 || Math.Abs(now.Y - recOpt.Rect.Y) > 2) info = "Window moved!";
                }
            }
            recBar.Update(Media.TimeText(t), info, DateTime.Now.Millisecond < 500, paused, rec.State == RecState.Recording || paused);
            if (Settings.RecMaxSeconds > 0 && t >= Settings.RecMaxSeconds) StopRecording();
        }

        void TogglePause()
        {
            if (rec == null) return;
            if (rec.State == RecState.Paused) rec.Resume(); else rec.Pause();
            RecTick();
        }

        void AskDiscard()
        {
            if (recOpt == null) return;
            if (rec != null)
            {
                rec.Pause();
                if (MessageBox.Show("Throw this recording away?", "Screen Snapper", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                if (rec == null) return; // stopped meanwhile with the hotkey
                rec.Discard();
            }
            EndRecordUi();
        }

        void StopRecording()
        {
            if (recOpt == null) return;
            var r = rec;
            if (r == null) { EndRecordUi(); return; } // still counting down
            r.Stop();
            string path;
            if (!NameRecording(out path)) { EndRecordUi(); return; }
            recSaving = true; recPath = path;
            EndRecordUi();
            if (Settings.Sound) try { click.Play(); } catch { }
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = r.Save(path);
                if (err == null) try { Ffmpeg.VideoThumb(path, HomeForm.ThumbPx).Dispose(); } catch { } // ready for the list
                BeginInvokeSafe(delegate { Saved(path, err); });
            });
        }

        bool NameRecording(out string path)
        {
            path = null;
            try { path = namer.Next(Settings.Folder, Settings.VideoNameTemplate, ".mp4", recWindow); return true; }
            catch (Exception ex) { Warn("Bad save folder or video name: " + ex.Message); return false; }
        }

        void Saved(string path, string err)
        {
            recSaving = false; recPath = null;
            if (err != null) { Warn("Could not save the video: " + err); return; }
            Log.Write("Saved " + path);
            lastPath = path;
            UpdateCount();
            if (home != null) home.AddShot(path);
            if (home == null || !home.Visible) tray.ShowBalloonTip(3000, "Video saved", Path.GetFileName(path) + "  –  " + Media.SizeText(path), ToolTipIcon.Info);
        }

        void EndRecordUi()
        {
            recTimer.Stop();
            recBar.Hide(); recOutline.Hide();
            rec = null; recOpt = null;
            miRecord.Text = "Record video";
            RegisterHotkeysQuiet();
            bool saving = recSaving; recSaving = false; // let the normal bar come back
            if (recBarWasVisible) ShowBar();
            recSaving = saving;
            if (recRestoreHome && home != null && !quitting) { recRestoreHome = false; home.Show(); }
        }

        void RegisterHotkeysQuiet() { if (settingsForm == null || settingsForm.IsDisposed) RegisterHotkeys(); }

        /// <summary>Quitting while recording: save first.</summary>
        void FinishRecordingNow()
        {
            if (recOpt != null && rec != null)
            {
                var r = rec; string path;
                r.Stop();
                if (NameRecording(out path)) { string err = r.Save(path); Log.Write(err == null ? "Saved " + path : "WARN " + err); }
                recOpt = null; recTimer.Stop(); recBar.Hide(); recOutline.Hide();
            }
            else if (recSaving) // a background save is still running
                for (int i = 0; i < 1200 && !File.Exists(recPath); i++) Thread.Sleep(50);
        }

        void OpenVideo(string path)
        {
            if (!Ffmpeg.Ensure(home != null && home.Visible ? home : null)) return;
            var f = new VideoForm(path);
            f.Saved += delegate(string p) { lastPath = p; UpdateCount(); if (home != null) home.AddShot(p); };
            f.Show(); f.Activate();
        }

        // ---------- options menu beside the Record button ----------
        public void ShowRecordMenu(Control anchor)
        {
            var m = new ContextMenuStrip();
            if (RecBusy) m.Items.Add(new ToolStripMenuItem("Stop recording", null, delegate { StopRecording(); }));
            else
            {
                m.Items.Add(new ToolStripMenuItem(mode == TargetMode.Window ? "Record the picked window" : "Record the picked area", null, delegate { ToggleRecord(false); }) { Enabled = mode != TargetMode.None });
                m.Items.Add(new ToolStripMenuItem("Record full screen (" + ShortScreenName(Settings.FullScreenTarget) + ")", null, delegate { ToggleRecord(true); }));
            }
            m.Items.Add(new ToolStripSeparator());
            Toggle(m, "Record PC sound", Settings.RecPcSound, delegate { Settings.RecPcSound = !Settings.RecPcSound; });
            Toggle(m, "Record the microphone", Settings.RecMic, delegate { Settings.RecMic = !Settings.RecMic; });
            Toggle(m, "Show the mouse cursor", Settings.RecCursor, delegate { Settings.RecCursor = !Settings.RecCursor; });
            m.Items.Add(new ToolStripSeparator());
            Toggle(m, "30 fps", Settings.RecFps == 30, delegate { Settings.RecFps = 30; });
            Toggle(m, "60 fps – smoother", Settings.RecFps == 60, delegate { Settings.RecFps = 60; });
            m.Items.Add(new ToolStripSeparator());
            foreach (var q in new[] { "small", "medium", "high" })
            {
                var k = q;
                Toggle(m, q == "small" ? "Small files" : q == "medium" ? "Medium quality" : "High quality", Settings.RecQuality == q, delegate { Settings.RecQuality = k; });
            }
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("More recording settings…", null, delegate { ShowSettings(); });
            m.Closed += delegate { BeginInvokeSafe(delegate { m.Dispose(); }); };
            m.Show(anchor, new Point(0, anchor.Height));
        }

        void Toggle(ContextMenuStrip m, string text, bool on, Action a)
        {
            m.Items.Add(new ToolStripMenuItem(text, null, delegate { a(); Settings.Save(); }) { Checked = on });
        }
    }
}
