using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace ScreenSnapper
{
    class RecOptions
    {
        public Rectangle Rect;
        public int Fps = 30, MaxHeight = 0;
        public string Quality = "medium";
        public bool PcSound = true, Mic = false, Cursor = true;
    }

    enum RecState { Starting, Recording, Paused, Done }

    /// <summary>
    /// One recording. ffmpeg copies the screen to a temporary video; each pause starts a new piece.
    /// Sound is recorded separately and lined up by clock time when the pieces are joined.
    /// Public members are used on the UI thread only.
    /// </summary>
    class Recorder
    {
        class Piece
        {
            public Process Proc;
            public string File;
            public long Wall;          // FILETIME of the first frame, 0 = not there yet
            public long End;           // FILETIME when stopped
            public readonly StringBuilder Err = new StringBuilder();
            public bool Stopping;
        }

        public RecState State = RecState.Starting;
        public event Action Started;                 // first frame of the recording exists
        public event Action<string> Failed;          // could not record at all / broke off without anything to save
        public readonly RecOptions Opt;

        readonly Control sync;
        readonly string dir;
        readonly List<Piece> pieces = new List<Piece>();
        PcmRecorder pc, mic;
        Piece cur;
        bool useGdi, startedOnce;
        int quickFailures;

        public Recorder(RecOptions opt, Control sync)
        {
            this.sync = sync; Opt = opt;
            var r = Rectangle.Intersect(opt.Rect, SystemInformation.VirtualScreen);
            r.Width &= ~1; r.Height &= ~1; // video sizes must be even
            opt.Rect = r;
            dir = Path.Combine(TempRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        }

        static string TempRoot { get { return Path.Combine(Ffmpeg.LocalDir, "recording"); } }

        /// <summary>Leftovers of recordings that crashed days ago.</summary>
        public static void CleanUp()
        {
            try
            {
                if (!Directory.Exists(TempRoot)) return;
                foreach (var d in Directory.GetDirectories(TempRoot))
                    if (Directory.GetLastWriteTime(d) < DateTime.Now.AddDays(-7)) Directory.Delete(d, true);
            }
            catch { }
        }

        public double Elapsed
        {
            get
            {
                double t = 0;
                long now = DateTime.UtcNow.ToFileTimeUtc();
                foreach (var p in pieces) if (p.Wall != 0) t += ((p.End != 0 ? p.End : now) - p.Wall) / 1e7;
                return Math.Max(0, t);
            }
        }

        public string SoundError { get { return pc != null && pc.Error != null ? "PC sound: " + pc.Error : mic != null && mic.Error != null ? "Microphone: " + mic.Error : null; } }

        public void Start()
        {
            if (Opt.Rect.Width < 16 || Opt.Rect.Height < 16) { Fail("The area is too small or off-screen."); return; }
            Directory.CreateDirectory(dir);
            if (Opt.PcSound) { pc = new PcmRecorder(true, Path.Combine(dir, "pc.pcm")); pc.Start(); }
            if (Opt.Mic) { mic = new PcmRecorder(false, Path.Combine(dir, "mic.pcm")); mic.Start(); }
            StartPiece();
        }

        void StartPiece()
        {
            State = RecState.Starting;
            var p = new Piece { File = Path.Combine(dir, "v" + pieces.Count + ".mkv") };
            pieces.Add(p); cur = p;
            ThreadPool.QueueUserWorkItem(delegate // finding the encoder can take a moment the first time
            {
                string err = null;
                try
                {
                    string args = Args(p.File);
                    Log.Write("Recording: ffmpeg " + args);
                    var proc = Ffmpeg.Create(args, true);
                    proc.EnableRaisingEvents = true;
                    proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) OnLine(p, e.Data); };
                    proc.Exited += delegate { Post(delegate { OnExit(p); }); };
                    lock (p)
                    {
                        if (p.Stopping) return;
                        proc.Start();
                        ChildJob.Add(proc);
                        p.Proc = proc;
                    }
                    proc.BeginErrorReadLine();
                }
                catch (Exception ex) { err = ex.Message; }
                if (err != null) Post(delegate { Fail(err); });
            });
        }

        void Post(Action a) { try { sync.BeginInvoke(a); } catch { } }

        string Args(string file)
        {
            var r = Opt.Rect;
            int w = r.Width, h = r.Height;
            if (Opt.MaxHeight > 0 && h > Opt.MaxHeight) { w = (int)Math.Round((double)w * Opt.MaxHeight / h / 2) * 2; h = Opt.MaxHeight & ~1; }
            string mouse = Opt.Cursor ? "1" : "0";
            // print(RTCTIME) tells us the clock time of the first frame, to line up the sound
            string chain = "setpts='PTS+0*if(eq(N,0),print(RTCTIME),0)'";
            string tail = "scale=" + w + ":" + h + ":flags=bicubic:out_color_matrix=bt709:out_range=tv,format=yuv420p";
            string enc = Ffmpeg.EncoderArgs(Ffmpeg.EncoderFor(w, h), Opt.Quality, Opt.Fps) + " -fps_mode cfr -r " + Opt.Fps + " \"" + file + "\"";

            int adapter, output; Point org;
            if (!useGdi && Dxgi.Find(r, out adapter, out output, out org))
                return "-y -init_hw_device d3d11va=dx:" + adapter + " -filter_hw_device dx -filter_complex \"ddagrab=output_idx=" + output + ":framerate=" + Opt.Fps + ":draw_mouse=" + mouse
                    + ":offset_x=" + (r.X - org.X) + ":offset_y=" + (r.Y - org.Y) + ":video_size=" + r.Width + "x" + r.Height + "," + chain + ",hwdownload,format=bgra," + tail + "\" " + enc;
            // Slower way: area across several monitors, rotated monitors, or when the fast way fails.
            return "-y -fflags nobuffer -probesize 32 -analyzeduration 0 -f gdigrab -framerate " + Opt.Fps + " -draw_mouse " + mouse + " -offset_x " + r.X + " -offset_y " + r.Y + " -video_size " + r.Width + "x" + r.Height + " -i desktop -vf \"" + chain + "," + tail + "\" " + enc;
        }

        static readonly Regex rxTime = new Regex(@"^\[Eval[^\]]*\]\s+(\d{12,})(\.\d+)?");

        void OnLine(Piece p, string line)
        {
            var m = p.Wall == 0 ? rxTime.Match(line) : null;
            if (m == null || !m.Success) { lock (p.Err) if (p.Err.Length < 20000) p.Err.AppendLine(line); return; }
            long wall = long.Parse(m.Groups[1].Value) * 10 + 116444736000000000L; // unix µs -> FILETIME
            Post(delegate
            {
                p.Wall = wall;
                if (p != cur || State != RecState.Starting) return;
                State = RecState.Recording;
                if (!startedOnce) { startedOnce = true; if (Started != null) Started(); }
            });
        }

        void OnExit(Piece p)
        {
            if (p.Stopping || p != cur || State == RecState.Done || State == RecState.Paused) return;
            // ffmpeg stopped by itself, e.g. the game switched screen mode. Go on in a new piece.
            string err; lock (p.Err) err = p.Err.ToString();
            Log.Write("ffmpeg ended early: " + Ffmpeg.LastLine(err));
            long now = DateTime.UtcNow.ToFileTimeUtc();
            bool quick = p.Wall == 0 || now - p.Wall < 20000000;
            p.End = now;
            if (quick) { quickFailures++; useGdi = true; } else quickFailures = 0;
            if (quickFailures > 3) Fail(Ffmpeg.LastLine(err)); else StartPiece();
        }

        void Fail(string msg)
        {
            if (State == RecState.Done) return;
            bool any = pieces.Any(p => p.Wall != 0);
            State = RecState.Done;
            StopSound();
            if (!any) DeleteTemp();
            if (Failed != null) Failed(msg + (any ? "\r\nThe unfinished video is in " + dir : ""));
        }

        static void StopPiece(Piece p)
        {
            lock (p)
            {
                p.Stopping = true;
                if (p.Proc == null) return;
                if (p.End == 0) p.End = DateTime.UtcNow.ToFileTimeUtc();
                try { p.Proc.StandardInput.Write("q"); p.Proc.StandardInput.Flush(); } catch { }
            }
        }

        public void Pause()
        {
            if (State != RecState.Recording) return;
            State = RecState.Paused;
            StopPiece(cur);
        }

        public void Resume() { if (State == RecState.Paused) StartPiece(); }

        void StopSound() { if (pc != null) pc.Stop(); if (mic != null) mic.Stop(); }

        void DeleteTemp()
        {
            for (int i = 0; i < 10; i++)
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); return; } catch { Thread.Sleep(100); }
        }

        public void Discard()
        {
            if (State == RecState.Done) return;
            State = RecState.Done;
            foreach (var p in pieces) StopPiece(p);
            ThreadPool.QueueUserWorkItem(delegate { WaitPieces(3000); StopSound(); DeleteTemp(); });
        }

        void WaitPieces(int ms)
        {
            foreach (var p in pieces)
                if (p.Proc != null && !p.Proc.WaitForExit(ms)) { try { p.Proc.Kill(); p.Proc.WaitForExit(2000); } catch { } }
        }

        /// <summary>Ends the recording now. Call Save() afterwards, on any thread.</summary>
        public void Stop()
        {
            State = RecState.Done;
            foreach (var p in pieces) if (p.End == 0 || !p.Stopping) StopPiece(p);
        }

        /// <summary>Joins pieces and sound into path. Returns null, or what went wrong.</summary>
        public string Save(string path)
        {
            WaitPieces(8000);
            StopSound();
            try
            {
                var good = new List<Piece>(); var len = new List<double>();
                foreach (var p in pieces)
                {
                    if (p.Wall == 0 || !File.Exists(p.File)) continue;
                    double d = Ffmpeg.ProbeDuration(p.File);
                    if (d > 0) { good.Add(p); len.Add(d); }
                }
                if (good.Count == 0) { DeleteTemp(); return "The recording was too short – nothing to save."; }

                string args = "-y ";
                if (good.Count == 1) args += "-i \"" + good[0].File + "\"";
                else
                {
                    string list = Path.Combine(dir, "list.txt");
                    File.WriteAllLines(list, good.Select(p => "file '" + Path.GetFileName(p.File) + "'").ToArray());
                    args += "-f concat -safe 0 -i \"" + list + "\"";
                }
                int n = 0;
                foreach (var a in new[] { pc, mic })
                {
                    if (a == null || !File.Exists(a.File)) continue;
                    string cut = a.File + ".cut";
                    CutSound(a, cut, good, len);
                    args += " -f s16le -ar " + PcmRecorder.Rate + " -ac 2 -i \"" + cut + "\"";
                    n++;
                }
                if (n == 2) args += " -filter_complex \"[1:a][2:a]amix=inputs=2:duration=longest:normalize=0,alimiter=limit=0.95[a]\" -map 0:v -map \"[a]\"";
                else if (n == 1) args += " -map 0:v -map 1:a";
                if (n > 0) args += " -c:a aac -b:a 160k";
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string part = path + ".part", log;
                if (Ffmpeg.Run(args + " -c:v copy -movflags +faststart -f mp4 \"" + part + "\"", 30 * 60000, out log) != 0)
                {
                    Log.Write("Joining failed: " + log);
                    return Ffmpeg.LastLine(log) + "\r\nThe unfinished video is in " + dir;
                }
                File.Move(part, path);
                DeleteTemp();
                return null;
            }
            catch (Exception ex) { return ex.Message + "\r\nThe unfinished video is in " + dir; }
        }

        /// <summary>Takes from the sound exactly what belongs to each video piece.</summary>
        static void CutSound(PcmRecorder a, string cut, List<Piece> good, List<double> len)
        {
            var buf = new byte[1 << 16];
            using (var src = new FileStream(a.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var dst = File.Create(cut))
                for (int i = 0; i < good.Count; i++)
                {
                    long from = (long)((good[i].Wall - a.T0) / 1e7 * PcmRecorder.Rate) * PcmRecorder.FrameBytes;
                    long left = (long)(len[i] * PcmRecorder.Rate) * PcmRecorder.FrameBytes;
                    src.Position = Math.Max(0, from);
                    while (left > 0)
                    {
                        int n = src.Read(buf, 0, (int)Math.Min(left, buf.Length));
                        if (n <= 0) { n = (int)Math.Min(left, buf.Length); Array.Clear(buf, 0, n); }
                        dst.Write(buf, 0, n); left -= n;
                    }
                }
        }
    }

    /// <summary>Which graphics card and output shows a given area (ffmpeg counts them its own way).</summary>
    static class Dxgi
    {
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr f);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumFn(IntPtr self, uint i, out IntPtr o);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DescFn(IntPtr self, out OUTPUT_DESC d);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OUTPUT_DESC
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            public Native.RECT Rect; public int Attached; public int Rotation; public IntPtr Monitor;
        }

        static T Fn<T>(IntPtr o, int slot)
        {
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), slot * IntPtr.Size), typeof(T));
        }

        /// <summary>False if no single, unrotated monitor contains the whole area.</summary>
        public static bool Find(Rectangle r, out int adapter, out int output, out Point origin)
        {
            adapter = output = 0; origin = Point.Empty;
            var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
            IntPtr fac;
            if (CreateDXGIFactory1(ref iid, out fac) < 0) return false;
            try
            {
                IntPtr ad;
                for (uint a = 0; Fn<EnumFn>(fac, 7)(fac, a, out ad) == 0; a++)
                    try
                    {
                        IntPtr ou;
                        for (uint i = 0; Fn<EnumFn>(ad, 7)(ad, i, out ou) == 0; i++)
                            try
                            {
                                OUTPUT_DESC d;
                                if (Fn<DescFn>(ou, 7)(ou, out d) < 0 || d.Attached == 0) continue;
                                var b = d.Rect.ToRectangle();
                                if (!b.Contains(r)) continue;
                                adapter = (int)a; output = (int)i; origin = b.Location;
                                return d.Rotation <= 1;
                            }
                            finally { Marshal.Release(ou); }
                    }
                    finally { Marshal.Release(ad); }
            }
            catch { }
            finally { Marshal.Release(fac); }
            return false;
        }
    }
}
