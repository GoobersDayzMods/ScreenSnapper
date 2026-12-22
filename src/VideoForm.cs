using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Media;
using System.Threading;
using System.Windows.Forms;

namespace ScreenSnapper
{
    /// <summary>Trim a recording and/or turn it into a GIF. The original file is never changed.</summary>
    class VideoForm : Form
    {
        public event Action<string> Saved;
        readonly string path, dir;
        readonly PictureBox pic;
        readonly TrimBar bar;
        readonly Label times, status;
        readonly Button play, saveTrim, saveGif;
        readonly ComboBox gifWidth, gifFps;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        double duration, fps = 10, playFrom;
        int frames;
        Process extract;
        SoundPlayer sound;
        int wavRate = 48000;
        bool busy, playing, closed;
        readonly Stopwatch clock = new Stopwatch();
        static readonly int[] Widths = { 480, 640, 800, 0 }, Rates = { 10, 15, 20 };

        public VideoForm(string path)
        {
            this.path = path;
            dir = Path.Combine(Ffmpeg.LocalDir, "preview", Guid.NewGuid().ToString("N"));
            float s = Native.Scale;
            Func<int, int> S = delegate(int v) { return (int)Math.Round(v * s); };
            Text = Path.GetFileName(path) + " – Trim / GIF";
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9f);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(760), S(600)); MinimumSize = new Size(S(700), S(420));
            BackColor = Color.FromArgb(246, 246, 248);
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            pic = new PictureBox { Dock = DockStyle.Fill, BackColor = Color.FromArgb(24, 24, 28), SizeMode = PictureBoxSizeMode.Zoom };
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = S(168), Width = ClientSize.Width };
            bar = new TrimBar { Location = new Point(S(10), S(8)), Size = new Size(bottom.Width - S(20), S(40)), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, Enabled = false };
            bar.Changed += delegate { StopPlaying(); ShowPos(); };

            Func<string, Button> btn = delegate(string t) { return new Button { Text = t, AutoSize = true, MinimumSize = new Size(S(70), S(28)), Margin = new Padding(S(3), S(2), S(3), S(2)) }; };
            Func<string, Label> lab = delegate(string t) { return new Label { Text = t, AutoSize = true, Margin = new Padding(S(8), S(8), 0, 0) }; };
            var row1 = new FlowLayoutPanel { Location = new Point(S(8), S(50)), Size = new Size(bottom.Width - S(16), S(36)), Anchor = bar.Anchor, WrapContents = false };
            play = btn("Play"); play.Click += delegate { TogglePlay(); };
            var b1 = btn("Start here"); b1.Click += delegate { bar.SetStart(bar.Pos); };
            var b2 = btn("End here"); b2.Click += delegate { bar.SetEnd(bar.Pos); };
            var b3 = btn("Reset"); b3.Click += delegate { bar.SetStart(0); bar.SetEnd(1); };
            times = lab("Loading preview…");
            row1.Controls.AddRange(new Control[] { play, b1, b2, b3, times });

            var row2 = new FlowLayoutPanel { Location = new Point(S(8), S(90)), Size = row1.Size, Anchor = bar.Anchor, WrapContents = false };
            saveTrim = btn("Save trimmed video"); saveTrim.Click += delegate { Export(false); };
            saveGif = btn("Save as GIF"); saveGif.Click += delegate { Export(true); };
            gifWidth = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(104), Margin = new Padding(S(4), S(4), 0, 0) };
            gifWidth.Items.AddRange(new object[] { "480 wide", "640 wide", "800 wide", "Original size" }); gifWidth.SelectedIndex = 1;
            gifFps = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(84), Margin = new Padding(S(4), S(4), 0, 0) };
            gifFps.Items.AddRange(new object[] { "10 fps", "15 fps", "20 fps" }); gifFps.SelectedIndex = 1;
            var open = btn("Open in player"); open.Click += delegate { App.ShellOpen(path); };
            row2.Controls.AddRange(new Control[] { saveTrim, open, lab("     "), saveGif, gifWidth, gifFps });
            status = new Label { Location = new Point(S(14), S(132)), Size = new Size(bottom.Width - S(28), S(24)), Anchor = bar.Anchor, AutoEllipsis = true, ForeColor = Color.DimGray,
                Text = "Drag the two orange handles. Saves a copy; the original stays. GIFs have no sound and get big: best under 10 seconds." };
            bottom.Controls.Add(bar); bottom.Controls.Add(row1); bottom.Controls.Add(row2); bottom.Controls.Add(status);
            Controls.Add(pic); Controls.Add(bottom);
            SetButtons(false);

            timer.Interval = 30;
            timer.Tick += delegate { Tick(); };
        }

        void SetButtons(bool on) { play.Enabled = saveTrim.Enabled = saveGif.Enabled = bar.Enabled = on; }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            int w = Math.Min(960, Math.Max(480, pic.Width));
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = null, log = "";
                try
                {
                    CleanOld();
                    duration = Ffmpeg.ProbeDuration(path);
                    if (duration <= 0) throw new IOException("this file can't be read as a video");
                    fps = Math.Min(30, 450 / duration); // smooth for short clips, still quick for long ones
                    if (duration > 300) wavRate = 16000;
                    Directory.CreateDirectory(dir);
                    var sb = new System.Text.StringBuilder();
                    using (var p = Ffmpeg.Create("-nostdin -y -i \"" + path + "\" -an -vf \"fps=" + Ffmpeg.F(fps) + ",scale='min(" + w + ",iw)':-2\" -q:v 4 \"" + Path.Combine(dir, "%05d.jpg") + "\"", false))
                    {
                        p.ErrorDataReceived += delegate(object o, DataReceivedEventArgs a) { if (a.Data != null) lock (sb) sb.AppendLine(a.Data); };
                        extract = p; p.Start(); ChildJob.Add(p); p.BeginErrorReadLine(); p.WaitForExit();
                        extract = null;
                    }
                    lock (sb) log = sb.ToString();
                    string alog; // fails when the clip has no sound: then the preview is silent
                    if (!closed) Ffmpeg.Run("-y -i \"" + path + "\" -map 0:a:0 -af aresample=async=1:first_pts=0 -ar " + wavRate + " -ac 2 -f s16le \"" + PcmFile + "\"", 120000, out alog);
                    frames = Directory.GetFiles(dir, "*.jpg").Length;
                    if (frames == 0) throw new IOException(Ffmpeg.LastLine(log));
                }
                catch (Exception ex) { err = ex.Message; }
                if (closed) { RemoveDir(); return; }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        if (err != null) { times.Text = ""; Status("Can't show this video: " + err, true); return; }
                        SetButtons(true); ShowPos();
                    }));
                }
                catch { }
            });
        }

        static void CleanOld()
        {
            string root = Path.Combine(Ffmpeg.LocalDir, "preview");
            if (!Directory.Exists(root)) return;
            foreach (var d in Directory.GetDirectories(root))
                try { if (Directory.GetLastWriteTime(d) < DateTime.Now.AddDays(-1)) Directory.Delete(d, true); } catch { }
        }

        void RemoveDir() { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }

        void Status(string t, bool bad) { status.Text = t; status.ForeColor = bad ? Color.Firebrick : Color.SeaGreen; }

        static string T(double sec) { return Media.TimeText(sec) + "." + (int)(sec * 10 % 10); }

        int shown = -1;
        void ShowPos()
        {
            times.Text = T(bar.Pos * duration) + "      Part: " + T(bar.Start * duration) + " – " + T(bar.End * duration) + "   (" + T((bar.End - bar.Start) * duration) + ")";
            int i = Math.Max(1, Math.Min(frames, (int)(bar.Pos * duration * fps) + 1));
            if (i == shown) return;
            shown = i;
            try
            {
                Bitmap b;
                using (var f = Image.FromFile(Path.Combine(dir, i.ToString("00000") + ".jpg"))) b = new Bitmap(f);
                var old = pic.Image; pic.Image = b; if (old != null) old.Dispose();
            }
            catch { }
        }

        // ---------- preview playback ----------
        string PcmFile { get { return Path.Combine(dir, "sound.pcm"); } }

        /// <summary>Plays the sound of [from, to] seconds.</summary>
        void PlaySound(double from, double to)
        {
            StopSound();
            try
            {
                if (!File.Exists(PcmFile)) return;
                using (var fs = File.OpenRead(PcmFile))
                {
                    long a = Math.Min(fs.Length, (long)(from * wavRate) * 4), b = Math.Min(fs.Length, (long)(to * wavRate) * 4);
                    int n = (int)(b - a);
                    if (n <= 0) return;
                    var ms = new MemoryStream(n + 44);
                    var w = new BinaryWriter(ms);
                    w.Write(0x46464952); w.Write(36 + n); w.Write(0x45564157);                 // RIFF, WAVE
                    w.Write(0x20746D66); w.Write(16); w.Write((short)1); w.Write((short)2);    // fmt: PCM, stereo
                    w.Write(wavRate); w.Write(wavRate * 4); w.Write((short)4); w.Write((short)16);
                    w.Write(0x61746164); w.Write(n);                                           // data
                    var buf = new byte[n];
                    fs.Position = a;
                    int got = 0, k;
                    while (got < n && (k = fs.Read(buf, got, n - got)) > 0) got += k;
                    w.Write(buf);
                    ms.Position = 0;
                    sound = new SoundPlayer(ms);
                    sound.Load(); sound.Play();
                }
            }
            catch (Exception ex) { Log.Write("Preview sound: " + ex.Message); }
        }

        void StopSound() { if (sound == null) return; try { sound.Stop(); sound.Dispose(); } catch { } sound = null; }

        void TogglePlay()
        {
            if (playing) { StopPlaying(); return; }
            playFrom = bar.Pos >= bar.End - 0.005 || bar.Pos < bar.Start ? bar.Start : bar.Pos;
            playing = true; play.Text = "Stop";
            PlaySound(playFrom * duration, bar.End * duration);
            clock.Restart(); timer.Start();
        }

        void StopPlaying() { if (!playing) return; playing = false; timer.Stop(); StopSound(); play.Text = "Play"; }

        void Tick()
        {
            double p = playFrom + clock.Elapsed.TotalSeconds / duration;
            if (p >= bar.End) { bar.Pos = bar.End; ShowPos(); StopPlaying(); return; }
            bar.Pos = p; ShowPos();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (k == Keys.Space && play.Enabled) { TogglePlay(); return true; }
            if (k == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, k);
        }

        // ---------- saving ----------
        public static string GifFilter(int fps, int width)
        {
            return "fps=" + fps + (width > 0 ? ",scale='min(" + width + ",iw)':-2:flags=lanczos" : "") + ",split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle";
        }

        void Export(bool gif)
        {
            if (busy) return;
            StopPlaying();
            if (!File.Exists(path)) { Status("The video was moved, renamed or deleted. Open it again from the list.", true); return; }
            double from = bar.Start * duration, len = (bar.End - bar.Start) * duration;
            string folder = Path.GetDirectoryName(path), name = Path.GetFileNameWithoutExtension(path);
            string dst = gif ? Media.FreePath(folder, name, ".gif") : Media.FreePath(folder, name + "-trim", ".mp4");
            int gw = Widths[gifWidth.SelectedIndex], gf = Rates[gifFps.SelectedIndex];
            busy = true; SetButtons(false);
            status.ForeColor = Color.DimGray; status.Text = gif ? "Making the GIF…" : "Saving the trimmed video…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = MakePart(path, dst, from, len, gif, gw, gf);
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        busy = false; SetButtons(true);
                        if (err != null) { Status("Could not save: " + err, true); return; }
                        Status("Saved " + Path.GetFileName(dst) + "  –  " + Media.SizeText(dst), false);
                        if (Saved != null) Saved(dst);
                    }));
                }
                catch { }
            });
        }

        /// <summary>Writes the part [from, from+len] of src as MP4 or GIF. Returns null or the error.</summary>
        public static string MakePart(string src, string dst, double from, double len, bool gif, int gifWidth, int gifFps)
        {
            string part = dst + ".part", log;
            try
            {
                string args = "-y -ss " + Ffmpeg.F(from) + " -t " + Ffmpeg.F(len) + " -i \"" + src + "\" ";
                if (gif) args += "-filter_complex \"" + GifFilter(gifFps, gifWidth) + "\" -loop 0 -f gif";
                // Encoded again so the cut is exact, not only at key frames. x264: small files, takes every size.
                else args += Ffmpeg.EncoderArgs("libx264", "high", 30) + " -c:a aac -b:a 160k -movflags +faststart -f mp4";
                if (Ffmpeg.Run(args + " \"" + part + "\"", 30 * 60000, out log) != 0) { Log.Write("Export failed: " + log); try { File.Delete(part); } catch { } return Ffmpeg.LastLine(log); }
                File.Move(part, dst);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (busy && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; status.ForeColor = Color.DimGray; status.Text = "Still saving – one moment…"; return; }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            closed = true; StopPlaying(); timer.Dispose();
            var p = extract; if (p != null) try { p.Kill(); } catch { }
            if (pic.Image != null) pic.Image.Dispose();
            RemoveDir();
        }
    }

    /// <summary>Time line with a start handle, an end handle and the current position. Values are 0..1.</summary>
    class TrimBar : Control
    {
        public double Start = 0, End = 1;
        double pos;
        int drag; // 1 start, 2 end, 3 position
        public event Action Changed;
        const double MinLen = 0.005;

        public TrimBar() { DoubleBuffered = true; Cursor = Cursors.Hand; TabStop = false; }

        public double Pos { get { return pos; } set { pos = Math.Max(0, Math.Min(1, value)); Invalidate(); } }

        int H { get { return Math.Max(8, Height / 4); } }
        int X(double v) { return H + (int)(v * (Width - 2 * H)); }
        double V(int x) { return Math.Max(0, Math.Min(1, (double)(x - H) / Math.Max(1, Width - 2 * H))); }

        void Fire() { Invalidate(); if (Changed != null) Changed(); }

        public void SetStart(double v) { Start = Math.Max(0, Math.Min(v, 1 - MinLen)); if (End < Start + MinLen) End = 1; Fire(); }
        public void SetEnd(double v) { End = Math.Min(1, Math.Max(v, MinLen)); if (Start > End - MinLen) Start = 0; Fire(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int ds = Math.Abs(e.X - (X(Start) - H / 2)), de = Math.Abs(e.X - (X(End) + H / 2));
            drag = Math.Min(ds, de) > H ? 3 : ds <= de ? 1 : 2;
            OnMouseMove(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag == 0) return;
            double v = V(e.X);
            if (drag == 1) { Start = Math.Min(v, End - MinLen); pos = Start; }
            else if (drag == 2) { End = Math.Max(v, Start + MinLen); pos = End; }
            else pos = v;
            Fire();
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = 0; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int t = Height / 5, h = Height - 2 * t, a = X(Start), b = X(End), p = X(pos);
            using (var br = new SolidBrush(Color.FromArgb(205, 205, 212))) g.FillRectangle(br, X(0), t, X(1) - X(0), h);
            using (var br = new SolidBrush(Enabled ? Color.FromArgb(255, 205, 180) : Color.FromArgb(222, 222, 226))) g.FillRectangle(br, a, t, b - a, h);
            using (var br = new SolidBrush(Enabled ? Ui.Accent : Color.Silver)) { g.FillRectangle(br, a - H, t, H, h); g.FillRectangle(br, b, t, H, h); }
            using (var pen = new Pen(Color.Black, Math.Max(2, H / 5))) g.DrawLine(pen, p, 0, p, Height);
        }

        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    }
}
