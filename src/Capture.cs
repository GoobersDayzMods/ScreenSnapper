using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ScreenSnapper
{
    class WinInfo
    {
        public IntPtr Handle;
        public Rectangle Bounds;
        public string Title;
    }

    static class Capture
    {
        public static Bitmap Grab(Rectangle r, bool cursor)
        {
            r = Rectangle.Intersect(r, SystemInformation.VirtualScreen);
            if (r.Width <= 0 || r.Height <= 0) return null;
            var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(r.Location, Point.Empty, r.Size, CopyPixelOperation.SourceCopy);
                if (cursor) DrawCursor(g, r.Location);
            }
            return bmp;
        }

        static void DrawCursor(Graphics g, Point origin)
        {
            var ci = new Native.CURSORINFO();
            ci.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.CURSORINFO));
            if (!Native.GetCursorInfo(ref ci) || ci.flags != 1 || ci.hCursor == IntPtr.Zero) return;
            Native.ICONINFO ii;
            int hx = 0, hy = 0;
            if (Native.GetIconInfo(ci.hCursor, out ii))
            {
                hx = ii.xHotspot; hy = ii.yHotspot;
                if (ii.hbmMask != IntPtr.Zero) Native.DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) Native.DeleteObject(ii.hbmColor);
            }
            IntPtr hdc = g.GetHdc();
            try { Native.DrawIconEx(hdc, ci.pt.X - hx - origin.X, ci.pt.Y - hy - origin.Y, ci.hCursor, 0, 0, 0, IntPtr.Zero, 3); }
            finally { g.ReleaseHdc(hdc); }
        }

        /// <summary>Visible window bounds in physical pixels (no invisible resize border), or the client area.</summary>
        public static Rectangle WindowRect(IntPtr h, bool clientOnly)
        {
            if (clientOnly)
            {
                Native.RECT cr;
                if (Native.GetClientRect(h, out cr))
                {
                    var p = new Native.POINT();
                    Native.ClientToScreen(h, ref p);
                    var r = new Rectangle(p.X, p.Y, cr.Right - cr.Left, cr.Bottom - cr.Top);
                    if (r.Width > 0 && r.Height > 0) return r;
                }
            }
            Native.RECT rr;
            if (Native.DwmGetWindowAttribute(h, 9, out rr, 16) == 0) return rr.ToRectangle(); // DWMWA_EXTENDED_FRAME_BOUNDS
            if (Native.GetWindowRect(h, out rr)) return rr.ToRectangle();
            return Rectangle.Empty;
        }

        /// <summary>Top-level windows, topmost first, excluding our own.</summary>
        public static List<WinInfo> ListWindows(bool clientOnly)
        {
            var list = new List<WinInfo>();
            uint myPid = (uint)Process.GetCurrentProcess().Id;
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
                uint pid; Native.GetWindowThreadProcessId(h, out pid);
                if (pid == myPid) return true;
                int cloaked;
                if (Native.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                int ex = Native.GetWindowLong(h, -20);
                if ((ex & Native.WS_EX_TRANSPARENT) != 0) return true;
                string cls = Native.ClassName(h);
                if (cls == "Progman" || cls == "WorkerW") return true;
                string title = Native.WindowTitle(h);
                if (title.Length == 0 && (ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
                var r = WindowRect(h, clientOnly);
                if (r.Width < 8 || r.Height < 8) return true;
                list.Add(new WinInfo { Handle = h, Bounds = r, Title = title.Length > 0 ? title : cls });
                return true;
            }, IntPtr.Zero);
            return list;
        }

        /// <summary>Adds border / drop shadow per settings. Returns the same bitmap if nothing to do.</summary>
        public static Bitmap Decorate(Bitmap src, Settings s)
        {
            Bitmap cur = src;
            if (s.BorderPx > 0)
            {
                int b = s.BorderPx;
                var nb = new Bitmap(cur.Width + 2 * b, cur.Height + 2 * b, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(nb))
                {
                    g.Clear(s.BorderColor);
                    g.DrawImageUnscaled(cur, b, b);
                }
                if (cur != src) cur.Dispose();
                cur = nb;
            }
            if (s.DropShadow)
            {
                int m = 16;
                bool jpg = s.Format == "jpg";
                var nb = new Bitmap(cur.Width + 2 * m, cur.Height + 2 * m, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(nb))
                {
                    g.Clear(jpg ? Color.White : Color.Transparent);
                    var baseR = new Rectangle(m, m + 4, cur.Width, cur.Height);
                    using (var br = new SolidBrush(Color.FromArgb(7, 0, 0, 0)))
                        for (int i = 11; i >= 0; i--) g.FillRectangle(br, Rectangle.Inflate(baseR, i, i));
                    g.DrawImageUnscaled(cur, m, m);
                }
                if (cur != src) cur.Dispose();
                cur = nb;
            }
            return cur;
        }

        public static void SaveImage(Bitmap bmp, string path, string format, int quality)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".part";
            if (format == "jpg")
            {
                var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                var ep = new EncoderParameters(1);
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                // JPG has no alpha: flatten onto white
                using (var flat = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(flat)) { g.Clear(Color.White); g.DrawImageUnscaled(bmp, 0, 0); }
                    flat.Save(tmp, codec, ep);
                }
            }
            else
            {
                bmp.Save(tmp, ImageFormat.Png);
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        public static string Sanitize(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c.ToString(), "");
            return name.Trim();
        }
    }

    /// <summary>Builds file names from a template: {n} number, {date}, {time}, {window}.</summary>
    class Namer
    {
        string cacheKey;
        int nextNum;
        readonly HashSet<string> reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public void Reset() { cacheKey = null; }

        public string Next(Settings s, string windowTitle)
        {
            return Next(s.Folder, string.IsNullOrWhiteSpace(s.NameTemplate) ? "shot-{n}" : s.NameTemplate, s.Format == "jpg" ? ".jpg" : ".png", windowTitle);
        }

        public string Next(string folder, string tpl, string ext, string windowTitle)
        {
            var now = DateTime.Now;
            string win = Capture.Sanitize(windowTitle ?? "");
            if (win.Length > 40) win = win.Substring(0, 40).Trim();
            if (win.Length == 0) win = "screen";
            string baseName = tpl.Replace("{date}", now.ToString("yyyy-MM-dd"))
                                 .Replace("{time}", now.ToString("HH-mm-ss"))
                                 .Replace("{window}", win);
            baseName = Capture.Sanitize(baseName.Replace("{n}", "\uE000")).Replace("\uE000", "{n}");
            if (baseName.Length == 0) baseName = "shot-{n}";

            if (baseName.Contains("{n}"))
            {
                string key = folder + "|" + baseName + "|" + ext;
                if (key != cacheKey) { cacheKey = key; nextNum = ScanMax(folder, baseName, ext) + 1; }
                while (true)
                {
                    string p = Path.Combine(folder, baseName.Replace("{n}", nextNum.ToString("D4")) + ext);
                    nextNum++;
                    if (!File.Exists(p) && reserved.Add(p)) return p;
                }
            }
            for (int i = 1; ; i++)
            {
                string p = Path.Combine(folder, baseName + (i == 1 ? "" : "_" + i) + ext);
                if (!File.Exists(p) && reserved.Add(p)) return p;
            }
        }

        static int ScanMax(string folder, string baseName, string ext)
        {
            int max = 0;
            try
            {
                if (!Directory.Exists(folder)) return 0;
                int i = baseName.IndexOf("{n}");
                string pre = baseName.Substring(0, i), post = baseName.Substring(i + 3);
                var rx = new Regex("^" + Regex.Escape(pre) + "(\\d+)" + Regex.Escape(post) + Regex.Escape(ext) + "$", RegexOptions.IgnoreCase);
                foreach (var f in Directory.GetFiles(folder, "*" + ext))
                {
                    var m = rx.Match(Path.GetFileName(f));
                    int n;
                    if (m.Success && int.TryParse(m.Groups[1].Value, out n) && n > max) max = n;
                }
            }
            catch { }
            return max;
        }

        public string Preview(Settings s)
        {
            string ext = s.Format == "jpg" ? ".jpg" : ".png";
            var now = DateTime.Now;
            string tpl = string.IsNullOrWhiteSpace(s.NameTemplate) ? "shot-{n}" : s.NameTemplate;
            return tpl.Replace("{n}", "0001").Replace("{date}", now.ToString("yyyy-MM-dd"))
                      .Replace("{time}", now.ToString("HH-mm-ss")).Replace("{window}", "Notepad") + ext;
        }
    }
}
