using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace ScreenSnapper
{
    enum PickKind { None, Area, Window }

    /// <summary>Full-screen overlay over a frozen screenshot: drag a box, or click a window / the desktop.</summary>
    class PickerForm : Form
    {
        public PickKind ResultKind = PickKind.None;
        public Rectangle ResultRect;
        public IntPtr ResultHwnd;
        public string ResultTitle;

        readonly Bitmap shot, dim;
        readonly Rectangle virt;
        readonly List<WinInfo> wins;
        readonly Font font, hintFont;
        readonly float sc;
        readonly Color accent = Color.FromArgb(255, 90, 40);

        bool down, dragging;
        Point start, cursor;            // screen coords
        Rectangle hl = Rectangle.Empty; // screen coords
        IntPtr hlHwnd;
        string hlLabel;
        Region lastDirty;

        public PickerForm(bool clientOnly)
        {
            sc = Native.Scale;
            virt = SystemInformation.VirtualScreen;
            shot = new Bitmap(virt.Width, virt.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(virt.Location, Point.Empty, virt.Size, CopyPixelOperation.SourceCopy);
            dim = new Bitmap(virt.Width, virt.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(dim))
            {
                g.DrawImageUnscaled(shot, 0, 0);
                using (var b = new SolidBrush(Color.FromArgb(120, 0, 0, 0))) g.FillRectangle(b, 0, 0, virt.Width, virt.Height);
            }
            wins = ScreenSnapper.Capture.ListWindows(clientOnly);
            font = new Font("Segoe UI", 9f, FontStyle.Bold);
            hintFont = new Font("Segoe UI", 10f);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            Cursor = Cursors.Cross;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
            Bounds = virt;
            cursor = Cursor.Position;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Bounds = virt;
            UpdateHover(Cursor.Position);
            Activate();
            Native.SetForegroundWindow(Handle);
        }

        Point Local(Point screen) { return new Point(screen.X - virt.X, screen.Y - virt.Y); }
        Rectangle Local(Rectangle r) { return new Rectangle(r.X - virt.X, r.Y - virt.Y, r.Width, r.Height); }
        Point ScreenPt(Point local) { return new Point(local.X + virt.X, local.Y + virt.Y); }

        static Rectangle FromPoints(Point a, Point b)
        {
            return Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1);
        }

        void UpdateHover(Point p)
        {
            IntPtr h = IntPtr.Zero; Rectangle r = Rectangle.Empty; string label = null;
            foreach (var w in wins)
                if (w.Bounds.Contains(p)) { h = w.Handle; r = w.Bounds; label = w.Title; break; }
            if (h == IntPtr.Zero)
            {
                r = Screen.FromPoint(p).Bounds;
                label = "Whole monitor";
            }
            hl = r; hlHwnd = h; hlLabel = label;
        }

        // ---------- dirty-region bookkeeping ----------
        int LoupeSize { get { return (int)(130 * sc); } }

        Rectangle LoupeRect()
        {
            var c = Local(cursor);
            int s = LoupeSize, off = (int)(22 * sc);
            var screen = Local(Screen.FromPoint(cursor).Bounds);
            int x = c.X + off, y = c.Y + off;
            if (x + s > screen.Right) x = c.X - off - s;
            if (y + s + 22 * sc > screen.Bottom) y = c.Y - off - s - (int)(22 * sc);
            return new Rectangle(x, y, s, s + (int)(22 * sc));
        }

        Rectangle HintRect(Graphics g)
        {
            var mon = Local(Screen.FromPoint(cursor).Bounds);
            var sz = TextRenderer.MeasureText(HintText, hintFont);
            int w = sz.Width + (int)(24 * sc), h = sz.Height + (int)(14 * sc);
            return new Rectangle(mon.X + (mon.Width - w) / 2, mon.Y + (int)(16 * sc), w, h);
        }

        const string HintText = "Drag to select an area    •    Click a window to lock onto it    •    Click the desktop = whole monitor    •    Esc / right-click to cancel";

        Region CurrentDirty()
        {
            var reg = new Region(Rectangle.Empty);
            if (!hl.IsEmpty)
            {
                var r = Local(hl);
                reg.Union(Rectangle.Inflate(r, 4, 4));
                reg.Union(new Rectangle(r.X - 4, r.Y - (int)(34 * sc), (int)(520 * sc), (int)(36 * sc)));
            }
            reg.Union(Rectangle.Inflate(LoupeRect(), 4, 4));
            using (var g = CreateGraphics()) reg.Union(Rectangle.Inflate(HintRect(g), 2, 2));
            return reg;
        }

        void Refresh2()
        {
            var nd = CurrentDirty();
            if (lastDirty != null) { nd.Union(lastDirty); lastDirty.Dispose(); }
            Invalidate(nd);
            lastDirty = CurrentDirty();
            nd.Dispose();
        }

        // ---------- input ----------
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { Cancel(); return; }
            if (e.Button == MouseButtons.Left) { down = true; dragging = false; start = ScreenPt(e.Location); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            cursor = ScreenPt(e.Location);
            if (down)
            {
                if (!dragging && (Math.Abs(cursor.X - start.X) > 4 || Math.Abs(cursor.Y - start.Y) > 4)) dragging = true;
                if (dragging) { hl = FromPoints(start, cursor); hlHwnd = IntPtr.Zero; hlLabel = null; }
            }
            else UpdateHover(cursor);
            Refresh2();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !down) return;
            down = false;
            if (dragging)
            {
                if (hl.Width >= 4 && hl.Height >= 4) Finish(PickKind.Area, hl, IntPtr.Zero, null);
                else { dragging = false; UpdateHover(cursor); Refresh2(); }
                return;
            }
            if (hlHwnd != IntPtr.Zero) Finish(PickKind.Window, hl, hlHwnd, hlLabel);
            else if (!hl.IsEmpty) Finish(PickKind.Area, hl, IntPtr.Zero, null);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { Cancel(); return; }
            // Arrow keys nudge the cursor one pixel for exact edges
            int dx = 0, dy = 0;
            if (e.KeyCode == Keys.Left) dx = -1; else if (e.KeyCode == Keys.Right) dx = 1;
            else if (e.KeyCode == Keys.Up) dy = -1; else if (e.KeyCode == Keys.Down) dy = 1;
            if (dx != 0 || dy != 0)
            {
                if (e.Shift) { dx *= 10; dy *= 10; }
                Cursor.Position = new Point(Cursor.Position.X + dx, Cursor.Position.Y + dy);
                e.Handled = true;
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            var k = keyData & Keys.KeyCode;
            return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(keyData);
        }

        void Cancel() { ResultKind = PickKind.None; DialogResult = DialogResult.Cancel; Close(); }

        void Finish(PickKind kind, Rectangle r, IntPtr h, string title)
        {
            ResultKind = kind; ResultRect = r; ResultHwnd = h; ResultTitle = title;
            DialogResult = DialogResult.OK;
            Close();
        }

        // ---------- painting ----------
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var clip = e.ClipRectangle;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(dim, clip, clip, GraphicsUnit.Pixel);

            if (!hl.IsEmpty)
            {
                var lr = Local(hl);
                var vis = Rectangle.Intersect(lr, clip);
                if (!vis.IsEmpty) g.DrawImage(shot, vis, vis, GraphicsUnit.Pixel);
                g.CompositingMode = CompositingMode.SourceOver;
                g.PixelOffsetMode = PixelOffsetMode.Default;
                using (var pen = new Pen(accent, Math.Max(2f, 2 * sc))) { pen.Alignment = PenAlignment.Inset; g.DrawRectangle(pen, lr); }

                string text = hl.Width + " × " + hl.Height;
                if (!dragging && hlLabel != null)
                {
                    string t = hlLabel.Length > 50 ? hlLabel.Substring(0, 50) + "…" : hlLabel;
                    text = t + "   " + text;
                }
                var sz = TextRenderer.MeasureText(text, font);
                int ly = lr.Y - sz.Height - (int)(8 * sc);
                if (ly < Local(Screen.FromRectangle(hl).Bounds).Y) ly = lr.Y + (int)(4 * sc);
                var box = new Rectangle(lr.X, ly, sz.Width + (int)(12 * sc), sz.Height + (int)(4 * sc));
                using (var b = new SolidBrush(Color.FromArgb(230, 30, 30, 34))) g.FillRectangle(b, box);
                TextRenderer.DrawText(g, text, font, box, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            g.CompositingMode = CompositingMode.SourceOver;

            // hint
            var hr = HintRect(g);
            using (var b = new SolidBrush(Color.FromArgb(225, 30, 30, 34))) g.FillRectangle(b, hr);
            TextRenderer.DrawText(g, HintText, hintFont, hr, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            DrawLoupe(g);
        }

        void DrawLoupe(Graphics g)
        {
            var r = LoupeRect();
            int s = LoupeSize;
            int cells = 13; // odd => centre pixel
            float cell = (float)s / cells;
            var c = Local(cursor);
            var src = new Rectangle(c.X - cells / 2, c.Y - cells / 2, cells, cells);
            var dst = new Rectangle(r.X, r.Y, s, s);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.FillRectangle(Brushes.Black, dst);
            g.DrawImage(shot, dst, src, GraphicsUnit.Pixel);
            g.PixelOffsetMode = PixelOffsetMode.Default;
            using (var pen = new Pen(Color.FromArgb(160, 0, 200, 255), 1))
            {
                float cx = r.X + (cells / 2) * cell, cy = r.Y + (cells / 2) * cell;
                g.DrawRectangle(pen, cx, cy, cell, cell);
                g.DrawLine(pen, r.X, cy + cell / 2, cx, cy + cell / 2);
                g.DrawLine(pen, cx + cell, cy + cell / 2, r.Right, cy + cell / 2);
                g.DrawLine(pen, cx + cell / 2, r.Y, cx + cell / 2, cy);
                g.DrawLine(pen, cx + cell / 2, cy + cell, cx + cell / 2, r.Y + s);
            }
            g.DrawRectangle(Pens.White, dst.X, dst.Y, dst.Width - 1, dst.Height - 1);
            var info = new Rectangle(r.X, r.Y + s, s, r.Height - s);
            using (var b = new SolidBrush(Color.FromArgb(235, 30, 30, 34))) g.FillRectangle(b, info);
            TextRenderer.DrawText(g, cursor.X + ", " + cursor.Y, font, info, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                shot.Dispose(); dim.Dispose(); font.Dispose(); hintFont.Dispose();
                if (lastDirty != null) lastDirty.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
