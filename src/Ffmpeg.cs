using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace ScreenSnapper
{
    static class Media
    {
        static bool Ext(string p, params string[] e) { return e.Contains((Path.GetExtension(p) ?? "").ToLowerInvariant()); }
        public static bool IsImage(string p) { return Ext(p, ".png", ".jpg"); }
        public static bool IsVideo(string p) { return Ext(p, ".mp4"); }
        public static bool IsGif(string p) { return Ext(p, ".gif"); }
        public static bool IsAny(string p) { return IsImage(p) || IsVideo(p) || IsGif(p); }

        public static string SizeText(string p)
        {
            try
            {
                double mb = new FileInfo(p).Length / 1048576.0;
                return mb < 1 ? Math.Max(1, Math.Round(mb * 1024)) + " KB" : mb.ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            }
            catch { return ""; }
        }

        public static string TimeText(double sec)
        {
            int t = (int)Math.Max(0, sec);
            return t >= 3600 ? (t / 3600) + ":" + (t / 60 % 60).ToString("00") + ":" + (t % 60).ToString("00") : (t / 60) + ":" + (t % 60).ToString("00");
        }

        /// <summary>folder\name.ext, or name_2.ext… if that exists.</summary>
        public static string FreePath(string dir, string name, string ext)
        {
            string p = Path.Combine(dir, name + ext);
            for (int i = 2; File.Exists(p); i++) p = Path.Combine(dir, name + "_" + i + ext);
            return p;
        }
    }

    /// <summary>Finds, downloads and runs ffmpeg.exe, which does the video work.</summary>
    static class Ffmpeg
    {
        const string Ver = "9.0.2";
        const string Url = "https://github.com/GyanD/codexffmpeg/releases/download/9.0.2/ffmpeg-9.0.2-essentials_build.zip";
        const string Sha256 = "60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba"; // of the zip
        const long ZipSize = 114768076;

        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Downloads, thumbnails and unfinished recordings. Not user files.</summary>
        public static string LocalDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenSnapper"); } }

        public static string Exe
        {
            get
            {
                string own = Environment.GetEnvironmentVariable("SCREENSNAPPER_FFMPEG"); // for testing
                return !string.IsNullOrEmpty(own) ? own : Path.Combine(LocalDir, "ffmpeg-" + Ver, "ffmpeg.exe");
            }
        }

        public static bool Available { get { return File.Exists(Exe); } }

        public static string F(double v) { return v.ToString("0.######", Inv); }

        // ---------- running ----------
        public static Process Create(string args, bool redirectInput)
        {
            var p = new Process();
            p.StartInfo = new ProcessStartInfo(Exe, "-hide_banner -nostats " + args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardInput = redirectInput,
                StandardErrorEncoding = Encoding.UTF8
            };
            return p;
        }

        /// <summary>Runs to the end. Returns the exit code; log = everything ffmpeg printed.</summary>
        public static int Run(string args, int timeoutMs, out string log)
        {
            var sb = new StringBuilder();
            using (var p = Create("-nostdin " + args, false))
            {
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                p.Start();
                ChildJob.Add(p);
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } log = "timed out"; return -1; }
                p.WaitForExit(); // flush the log
                lock (sb) log = sb.ToString();
                return p.ExitCode;
            }
        }

        public static string LastLine(string log)
        {
            var l = (log ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
            return l.Length == 0 ? "unknown error" : l[l.Length - 1];
        }

        public static double Duration(string log)
        {
            var m = Regex.Match(log ?? "", @"Duration: (\d+):(\d+):(\d+\.\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60 + double.Parse(m.Groups[3].Value, Inv) : 0;
        }

        public static double ProbeDuration(string file)
        {
            string log;
            Run("-i \"" + file + "\"", 15000, out log); // "no output file" is expected
            return Duration(log);
        }

        // ---------- encoder ----------
        static string encoder;
        static readonly object encGate = new object();

        /// <summary>The first H.264 encoder that really works here: graphics card if possible, else processor.</summary>
        static string BestEncoder()
        {
            lock (encGate)
            {
                if (encoder != null) return encoder;
                foreach (var e in new[] { "h264_nvenc", "h264_amf", "h264_qsv" })
                {
                    string log;
                    if (Run("-f lavfi -i color=black:s=640x360:r=30 -frames:v 5 " + EncoderArgs(e, "medium", 30) + " -f null -", 10000, out log) == 0) { encoder = e; break; }
                }
                if (encoder == null) encoder = "libx264";
                Log.Write("Video encoder: " + encoder);
                return encoder;
            }
        }

        public static void WarmUp() { ThreadPool.QueueUserWorkItem(delegate { try { BestEncoder(); } catch { } }); }

        public static string EncoderFor(int w, int h)
        {
            string e = BestEncoder();
            return w > 4096 || h > 4096 || w < 256 || h < 128 ? "libx264" : e; // outside what graphics cards accept
        }

        public static string EncoderArgs(string enc, string quality, int fps)
        {
            string q = quality == "high" ? "19" : quality == "small" ? "30" : "24";
            string a;
            switch (enc)
            {
                case "h264_nvenc": a = "-c:v h264_nvenc -preset p4 -rc vbr -cq " + q + " -b:v 0 -pix_fmt yuv420p"; break;
                case "h264_amf": a = "-c:v h264_amf -rc cqp -qp_i " + q + " -qp_p " + q + " -pix_fmt yuv420p"; break;
                case "h264_qsv": a = "-c:v h264_qsv -preset veryfast -global_quality " + q + " -pix_fmt nv12"; break;
                default: a = "-c:v libx264 -preset veryfast -crf " + q + " -pix_fmt yuv420p"; break;
            }
            return a + " -bf 0 -g " + fps * 2 + " -colorspace bt709 -color_primaries bt709 -color_trc bt709 -color_range tv";
        }

        // ---------- thumbnails ----------
        public static Bitmap VideoThumb(string file, Size sz)
        {
            var fi = new FileInfo(file);
            string dir = Path.Combine(LocalDir, "thumbs");
            string cached = Path.Combine(dir, fi.Length.ToString("x") + "-" + fi.LastWriteTimeUtc.Ticks.ToString("x") + "-" + sz.Width + ".png"); // survives renames
            if (File.Exists(cached)) using (var b = Image.FromFile(cached)) return new Bitmap(b);

            var t = new Bitmap(sz.Width, sz.Height);
            using (var g = Graphics.FromImage(t))
            {
                g.Clear(Color.FromArgb(40, 40, 46));
                bool ok = false;
                double dur = 0;
                if (Available)
                {
                    Directory.CreateDirectory(dir);
                    string tmp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp.png"), log;
                    ok = Run("-y -i \"" + file + "\" -frames:v 1 -vf scale=" + sz.Width + ":" + sz.Height + ":force_original_aspect_ratio=decrease -update 1 \"" + tmp + "\"", 15000, out log) == 0 && File.Exists(tmp);
                    dur = Duration(log);
                    if (ok) using (var f = Image.FromFile(tmp)) g.DrawImage(f, (sz.Width - f.Width) / 2, (sz.Height - f.Height) / 2, f.Width, f.Height);
                    try { File.Delete(tmp); } catch { }
                }
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float r = sz.Height * 0.17f, cx = sz.Width / 2f, cy = sz.Height / 2f;
                using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
                g.FillPolygon(Brushes.White, new[] { new PointF(cx - r * 0.32f, cy - r * 0.5f), new PointF(cx - r * 0.32f, cy + r * 0.5f), new PointF(cx + r * 0.55f, cy) });
                Tag(g, sz, dur > 0 ? Media.TimeText(Math.Round(dur)) : "video");
                if (ok) try { t.Save(cached, System.Drawing.Imaging.ImageFormat.Png); } catch { }
            }
            return t;
        }

        /// <summary>Small dark label in the bottom-right corner of a thumbnail.</summary>
        public static void Tag(Graphics g, Size sz, string text)
        {
            using (var f = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            {
                var m = g.MeasureString(text, f);
                var r = new RectangleF(sz.Width - m.Width - 8, sz.Height - m.Height - 6, m.Width + 4, m.Height + 2);
                using (var b = new SolidBrush(Color.FromArgb(190, 0, 0, 0))) g.FillRectangle(b, r);
                g.DrawString(text, f, Brushes.White, r.X + 2, r.Y + 1);
            }
        }

        // ---------- download ----------
        /// <summary>True if ffmpeg is there, or the user let us download it.</summary>
        public static bool Ensure(IWin32Window owner)
        {
            if (Available) return true;
            if (MessageBox.Show(owner, "Recording video needs FFmpeg, a free video tool. Screen Snapper downloads it once from GitHub (" + ZipSize / 1000000 + " MB) and checks that the file is genuine.\r\n\r\nDownload it now?",
                "Record video", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
            using (var d = new DownloadForm()) { d.ShowDialog(owner); return Available; }
        }

        /// <summary>Downloads, checks and unpacks. progress(0..1); return false from it to cancel.</summary>
        public static void Download(Func<double, bool> progress)
        {
            string dir = Path.GetDirectoryName(Exe);
            Directory.CreateDirectory(dir);
            string zip = Path.Combine(dir, "download.zip");
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
                var req = (HttpWebRequest)WebRequest.Create(Url);
                req.UserAgent = "ScreenSnapper";
                req.Timeout = 30000; req.ReadWriteTimeout = 30000;
                using (var sha = SHA256.Create())
                {
                    using (var resp = req.GetResponse())
                    using (var src = resp.GetResponseStream())
                    using (var dst = File.Create(zip))
                    {
                        var buf = new byte[1 << 17];
                        long done = 0; int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            dst.Write(buf, 0, n);
                            sha.TransformBlock(buf, 0, n, null, 0);
                            done += n;
                            if (!progress(Math.Min(1, (double)done / ZipSize))) throw new OperationCanceledException();
                        }
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                    }
                    string got = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                    if (got != Sha256) throw new IOException("The download is damaged or not the expected file. Please try again.");
                }
                string part = Exe + ".part";
                using (var za = ZipFile.OpenRead(zip))
                    za.Entries.First(x => x.FullName.EndsWith("/bin/ffmpeg.exe", StringComparison.OrdinalIgnoreCase)).ExtractToFile(part, true);
                File.Move(part, Exe);
                Log.Write("FFmpeg " + Ver + " installed");
            }
            finally { try { File.Delete(zip); } catch { } }
        }
    }

    class DownloadForm : Form
    {
        readonly ProgressBar bar;
        readonly Label text;
        volatile bool cancel;
        bool finished;

        public DownloadForm()
        {
            float s = Native.Scale;
            Func<int, int> S = delegate(int v) { return (int)(v * s); };
            Text = "Getting FFmpeg";
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(420), S(120));
            text = new Label { Text = "Downloading…", Location = new Point(S(16), S(14)), Size = new Size(S(388), S(22)) };
            bar = new ProgressBar { Location = new Point(S(16), S(42)), Size = new Size(S(388), S(20)), Maximum = 1000 };
            var b = new Button { Text = "Cancel", Location = new Point(S(318), S(78)), Size = new Size(S(86), S(28)) };
            b.Click += delegate { cancel = true; b.Enabled = false; };
            Controls.Add(text); Controls.Add(bar); Controls.Add(b);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = null;
                int last = -1;
                try
                {
                    Ffmpeg.Download(delegate(double f)
                    {
                        int v = (int)(f * 1000);
                        if (v != last)
                        {
                            last = v;
                            BeginInvoke(new Action(delegate { bar.Value = v; text.Text = v >= 1000 ? "Checking and unpacking…" : "Downloading…  " + v / 10 + "%"; }));
                        }
                        return !cancel;
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { err = ex.Message; Log.Write("FFmpeg download failed: " + ex); }
                BeginInvoke(new Action(delegate
                {
                    finished = true;
                    if (err != null) MessageBox.Show(this, "FFmpeg could not be installed:\r\n" + err, "Record video", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Close();
                }));
            });
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!finished) { cancel = true; e.Cancel = true; }
            base.OnFormClosing(e);
        }
    }

    /// <summary>Child processes die with us, so a crash never leaves something recording.</summary>
    static class ChildJob
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string n);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr h, int cls, IntPtr info, int len);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);

        [StructLayout(LayoutKind.Sequential)]
        struct Basic { public long A, B; public uint Flags; public UIntPtr Min, Max; public uint Active; public UIntPtr Affinity; public uint Prio, Sched; }
        [StructLayout(LayoutKind.Sequential)]
        struct Extended { public Basic Basic; public ulong I0, I1, I2, I3, I4, I5; public UIntPtr M0, M1, M2, M3; }

        static readonly IntPtr job = Make();

        static IntPtr Make()
        {
            IntPtr h = CreateJobObject(IntPtr.Zero, null);
            var e = new Extended();
            e.Basic.Flags = 0x2000; // KILL_ON_JOB_CLOSE
            int n = Marshal.SizeOf(typeof(Extended));
            IntPtr p = Marshal.AllocHGlobal(n);
            Marshal.StructureToPtr(e, p, false);
            SetInformationJobObject(h, 9, p, n);
            Marshal.FreeHGlobal(p);
            return h;
        }

        public static void Add(Process p) { try { AssignProcessToJobObject(job, p.Handle); } catch { } }
    }
}
