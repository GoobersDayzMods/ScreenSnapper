using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScreenSnapper
{
    // ---------------- shapes (image coordinates) ----------------
    abstract class Shape
    {
        public Color Color;
        public float Width;
        public abstract void Draw(Graphics g);
    }

    class LineShape : Shape
    {
        public PointF A, B; public bool Arrow;
        public override void Draw(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Color, Width))
            {
                p.StartCap = LineCap.Round;
                if (Arrow) p.CustomEndCap = new AdjustableArrowCap(3.2f, 3.6f, true);
                else p.EndCap = LineCap.Round;
                g.DrawLine(p, A, B);
            }
        }
    }

    class BoxShape : Shape
    {
        public RectangleF R; public bool Ellipse;
        public override void Draw(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Color, Width))
            {
                p.LineJoin = LineJoin.Round;
                if (Ellipse) g.DrawEllipse(p, R); else g.DrawRectangle(p, R.X, R.Y, R.Width, R.Height);
            }
        }
    }

    class FreeShape : Shape
    {
        public List<PointF> Pts = new List<PointF>(); public bool Highlighter;
        public override void Draw(Graphics g)
        {
            if (Pts.Count < 2) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var c = Highlighter ? Color.FromArgb(105, Color) : Color;
            using (var p = new Pen(c, Highlighter ? Width * 4 : Width))
            {
                p.StartCap = p.EndCap = Highlighter ? LineCap.Square : LineCap.Round;
                p.LineJoin = LineJoin.Round;
                g.DrawLines(p, Pts.ToArray());
            }
        }
    }

    class BlurShape : Shape
    {
        public Rectangle R;
        public override void Draw(Graphics g) { } // applied to pixels in Editor.Render
    }

    class TextShape : Shape
    {
        public PointF P; public string Text; public bool Background;
        public float FontPx { get { return 12 + Width * 4; } }
        public override void Draw(Graphics g)
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var f = new Font("Segoe UI", FontPx, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                var sz = g.MeasureString(Text, f);
                if (Background)
                {
                    float pad = FontPx * 0.35f;
                    var r = new RectangleF(P.X - pad, P.Y - pad * 0.5f, sz.Width + pad * 2, sz.Height + pad);
                    bool bright = Color.GetBrightness() > 0.55f;
                    using (var b = new SolidBrush(bright ? Color.FromArgb(185, 20, 20, 24) : Color.FromArgb(215, 255, 255, 255)))
                    using (var path = Editor.RoundRect(r, Math.Min(r.Height / 2, FontPx * 0.6f)))
                        g.FillPath(b, path);
                }
                using (var b = new SolidBrush(Color)) g.DrawString(Text, f, b, P);
            }
        }
    }

    class StepShape : Shape
    {
        public PointF C; public int Number;
        public float Radius { get { return 11 + Width * 2.2f; } }
        public override void Draw(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            float r = Radius;
            var rect = new RectangleF(C.X - r, C.Y - r, r * 2, r * 2);
            using (var shadow = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillEllipse(shadow, rect.X + 1.5f, rect.Y + 2f, rect.Width, rect.Height);
            using (var b = new SolidBrush(Color)) g.FillEllipse(b, rect);
            using (var p = new Pen(Color.White, Math.Max(1.5f, r / 9))) g.DrawEllipse(p, rect);
            bool bright = Color.GetBrightness() > 0.6f;
            using (var f = new Font("Segoe UI", r * 1.05f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var tb = new SolidBrush(bright ? Color.Black : Color.White))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(Number.ToString(), f, tb, new RectangleF(rect.X, rect.Y + r * 0.04f, rect.Width, rect.Height), sf);
        }
    }

    class Canvas : Panel
    {
        public Canvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
    }

    enum Tool { Arrow, Line, Box, Ellipse, Pen, Highlight, Blur, Text, Step, Crop }

    /// <summary>Annotation editor: arrows, boxes, text, step numbers, blur, crop, undo.</summary>
    class Editor : Form
    {
        class EdState { public Bitmap Base; public List<Shape> Shapes; }

        string path;
        readonly Settings settings;
        Bitmap baseImg, comp;
        List<Shape> shapes = new List<Shape>();
        readonly Stack<EdState> undo = new Stack<EdState>(), redo = new Stack<EdState>();
        readonly List<Bitmap> allBases = new List<Bitmap>();
        bool dirty;

        Tool tool = Tool.Arrow;
        Color color = Color.FromArgb(235, 40, 40);
        float width = 4;
        bool textBg = true;
        float zoom = 1f;

        readonly Panel scroller;
        readonly Canvas canvas;
        readonly ToolStrip strip;
        readonly Dictionary<Tool, ToolStripButton> toolButtons = new Dictionary<Tool, ToolStripButton>();
        readonly ToolStripButton colorButton;
        readonly ToolStripLabel zoomLabel;
        readonly StatusStrip status;
        readonly ToolStripStatusLabel statusText;

        Shape temp;            // shape being drawn
        PointF dragStart;
        RectangleF cropRect;
        bool dragging;
        TextBox textBox;
        PointF textPos;

        public Editor(string file, Settings s)
        {
            path = file;
            settings = s;
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var img = Image.FromStream(fs))
            {
                baseImg = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(baseImg)) g.DrawImage(img, 0, 0, img.Width, img.Height);
            }
            allBases.Add(baseImg);

            Text = "Screen Snapper Editor – " + Path.GetFileName(file);
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9f);
            KeyPreview = true;
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            strip = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(4, 2, 4, 2), ImageScalingSize = new Size(16, 16) };
            AddToolButton(Tool.Arrow, "\uE72A", "Arrow (A)");
            AddToolButton(Tool.Line, "\uE738", "Line (L)");
            AddToolButton(Tool.Box, "\uE739", "Rectangle (R)");
            AddToolButton(Tool.Ellipse, "\uEA3A", "Ellipse / circle (E)");
            AddToolButton(Tool.Pen, "\uEE56", "Pen, freehand (P)");
            AddToolButton(Tool.Highlight, "\uE7E6", "Highlighter (H)");
            AddToolButton(Tool.Blur, "\uE727", "Blur / pixelate an area (B)");
            AddToolButton(Tool.Text, "\uE8D2", "Text (T)  – Enter to place, Shift+Enter for a new line");
            AddToolButton(Tool.Step, "\uF146", "Step numbers 1, 2, 3… (N)");
            AddToolButton(Tool.Crop, "\uE7A8", "Crop (C)");
            strip.Items.Add(new ToolStripSeparator());

            foreach (var c in new[] { Color.FromArgb(235, 40, 40), Color.FromArgb(255, 140, 0), Color.FromArgb(255, 215, 0), Color.FromArgb(40, 190, 70), Color.FromArgb(30, 130, 255), Color.FromArgb(170, 80, 230), Color.White, Color.Black })
            {
                var cc = c;
                var b = new ToolStripButton { DisplayStyle = ToolStripItemDisplayStyle.Image, Image = Swatch(cc, 16), ToolTipText = "Colour" };
                b.Click += delegate { SetColor(cc); };
                strip.Items.Add(b);
            }
            colorButton = new ToolStripButton { DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, Text = "More…", Image = Swatch(color, 16), ToolTipText = "Pick any colour (current colour shown)" };
            colorButton.Click += delegate
            {
                using (var cd = new ColorDialog { Color = color, FullOpen = true }) if (cd.ShowDialog(this) == DialogResult.OK) SetColor(cd.Color);
            };
            strip.Items.Add(colorButton);
            strip.Items.Add(new ToolStripSeparator());

            var thick = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 90, ToolTipText = "Line thickness / text size" };
            thick.Items.AddRange(new object[] { "Thin", "Medium", "Thick", "Heavy" });
            thick.SelectedIndex = 1;
            thick.SelectedIndexChanged += delegate { width = new float[] { 2, 4, 7, 11 }[thick.SelectedIndex]; canvas.Focus(); };
            strip.Items.Add(thick);
            var bg = new ToolStripButton { Text = "Text bg", CheckOnClick = true, Checked = textBg, ToolTipText = "Draw text on a solid pill so it is readable on busy images" };
            bg.CheckedChanged += delegate { textBg = bg.Checked; };
            strip.Items.Add(bg);
            strip.Items.Add(new ToolStripSeparator());

            AddAction("\uE7A7", "Undo (Ctrl+Z)", Undo);
            AddAction("\uE7A6", "Redo (Ctrl+Y)", Redo);
            AddAction("\uE74D", "Clear all markup", ClearAll);
            strip.Items.Add(new ToolStripSeparator());
            AddAction("\uE9A6", "Fit to window", delegate { ZoomFit(); });
            AddAction("\uE71F", "Actual size 100%", delegate { SetZoom(1f); });
            zoomLabel = new ToolStripLabel("100%");
            strip.Items.Add(zoomLabel);

            var save = new ToolStripButton { Text = "Save", ToolTipText = "Save over this file (Ctrl+S)", Alignment = ToolStripItemAlignment.Right };
            save.Font = new Font(Font, FontStyle.Bold);
            save.Click += delegate { SaveTo(path); };
            var saveAs = new ToolStripButton { Text = "Save copy…", ToolTipText = "Save as a new file (Ctrl+Shift+S)", Alignment = ToolStripItemAlignment.Right };
            saveAs.Click += delegate { SaveCopy(); };
            var copy = new ToolStripButton { Text = "Copy", ToolTipText = "Copy the image to the clipboard (Ctrl+C)", Alignment = ToolStripItemAlignment.Right };
            copy.Click += delegate { CopyImage(); };
            strip.Items.Add(save); strip.Items.Add(saveAs); strip.Items.Add(copy);

            canvas = new Canvas { BackColor = Color.FromArgb(45, 45, 50), Cursor = Cursors.Cross, TabStop = true };
            scroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.FromArgb(45, 45, 50) };
            scroller.Controls.Add(canvas);
            scroller.Resize += delegate { CenterCanvas(); };

            status = new StatusStrip();
            statusText = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            status.Items.Add(statusText);

            Controls.Add(scroller);
            Controls.Add(strip);
            Controls.Add(status);

            canvas.Paint += CanvasPaint;
            canvas.MouseDown += CanvasDown;
            canvas.MouseMove += CanvasMove;
            canvas.MouseUp += CanvasUp;
            canvas.MouseWheel += CanvasWheel;
            scroller.MouseWheel += CanvasWheel;

            SelectTool(Tool.Arrow);
            Render();

            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int w = Math.Min(wa.Width * 9 / 10, Math.Max((int)(900 * Native.Scale), baseImg.Width + 60));
            int h = Math.Min(wa.Height * 9 / 10, Math.Max((int)(620 * Native.Scale), baseImg.Height + 160));
            Size = new Size(w, h);
            Location = new Point(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (baseImg.Width > scroller.ClientSize.Width || baseImg.Height > scroller.ClientSize.Height) ZoomFit(); else SetZoom(1f);
            canvas.Focus();
        }

        // ---------------- toolbar helpers ----------------
        void AddToolButton(Tool t, string glyph, string tip)
        {
            var b = new ToolStripButton { Text = glyph, ToolTipText = tip, Font = new Font(Ui.IconFontName, 12f), AutoSize = false, Size = new Size(30, 28) };
            b.Click += delegate { SelectTool(t); };
            toolButtons[t] = b;
            strip.Items.Add(b);
        }

        void AddAction(string glyph, string tip, Action a)
        {
            var b = new ToolStripButton { Text = glyph, ToolTipText = tip, Font = new Font(Ui.IconFontName, 12f), AutoSize = false, Size = new Size(30, 28) };
            b.Click += delegate { a(); canvas.Focus(); };
            strip.Items.Add(b);
        }

        static Bitmap Swatch(Color c, int s)
        {
            var b = new Bitmap(s, s);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Color.Transparent);
                using (var br = new SolidBrush(c)) g.FillRectangle(br, 1, 1, s - 2, s - 2);
                g.DrawRectangle(Pens.Gray, 1, 1, s - 3, s - 3);
            }
            return b;
        }

        void SetColor(Color c)
        {
            color = c;
            var old = colorButton.Image;
            colorButton.Image = Swatch(c, 16);
            if (old != null) old.Dispose();
            if (textBox != null) textBox.ForeColor = c;
            canvas.Focus();
        }

        void SelectTool(Tool t)
        {
            CommitText();
            tool = t;
            foreach (var kv in toolButtons) kv.Value.Checked = kv.Key == t;
            string[] hints =
            {
                "Arrow: drag from the tail to the point. Hold Shift to snap to 45°.",
                "Line: drag. Hold Shift to snap to 45°.",
                "Rectangle: drag. Hold Shift for a square.",
                "Ellipse: drag. Hold Shift for a circle.",
                "Pen: draw freehand.",
                "Highlighter: drag over text to mark it.",
                "Blur: drag a box over anything private (names, IPs, Steam IDs).",
                "Text: click where the text goes, type, Enter to place (Shift+Enter = new line, Esc = cancel).",
                "Step numbers: click to drop 1, 2, 3… (undo removes the last one).",
                "Crop: drag the part you want to keep."
            };
            statusText.Text = hints[(int)t] + "     Ctrl+Z undo · Ctrl+S save · Ctrl+C copy · Ctrl+wheel zoom";
            canvas.Focus();
        }

        // ---------------- rendering ----------------
        public static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void Render()
        {
            var nc = new Bitmap(baseImg.Width, baseImg.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(nc)) g.DrawImageUnscaled(baseImg, 0, 0);
            foreach (var s in shapes)
            {
                var blur = s as BlurShape;
                if (blur != null) Pixelate(nc, blur.R);
                else using (var g = Graphics.FromImage(nc)) s.Draw(g);
            }
            var old = comp;
            comp = nc;
            if (old != null) old.Dispose();
            canvas.Invalidate();
        }

        static void Pixelate(Bitmap bmp, Rectangle r)
        {
            r = Rectangle.Intersect(r, new Rectangle(0, 0, bmp.Width, bmp.Height));
            if (r.Width <= 0 || r.Height <= 0) return;
            int block = Math.Max(6, Math.Min(r.Width, r.Height) / 8);
            block = Math.Min(block, 18);
            var data = bmp.LockBits(r, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            int stride = data.Stride;
            var buf = new byte[stride * r.Height];
            Marshal.Copy(data.Scan0, buf, 0, buf.Length);
            for (int by = 0; by < r.Height; by += block)
                for (int bx = 0; bx < r.Width; bx += block)
                {
                    int bw = Math.Min(block, r.Width - bx), bh = Math.Min(block, r.Height - by);
                    long sb = 0, sg = 0, sr = 0, sa = 0; int n = bw * bh;
                    for (int y = by; y < by + bh; y++)
                        for (int x = bx; x < bx + bw; x++)
                        {
                            int i = y * stride + x * 4;
                            sb += buf[i]; sg += buf[i + 1]; sr += buf[i + 2]; sa += buf[i + 3];
                        }
                    byte B = (byte)(sb / n), G = (byte)(sg / n), R = (byte)(sr / n), A = (byte)(sa / n);
                    for (int y = by; y < by + bh; y++)
                        for (int x = bx; x < bx + bw; x++)
                        {
                            int i = y * stride + x * 4;
                            buf[i] = B; buf[i + 1] = G; buf[i + 2] = R; buf[i + 3] = A;
                        }
                }
            Marshal.Copy(buf, 0, data.Scan0, buf.Length);
            bmp.UnlockBits(data);
        }

        void CanvasPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = zoom >= 1f ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(comp, new RectangleF(0, 0, comp.Width * zoom, comp.Height * zoom));
            g.PixelOffsetMode = PixelOffsetMode.Default;
            if (!dragging) return;
            var st = g.Save();
            g.ScaleTransform(zoom, zoom);
            if (tool == Tool.Crop)
            {
                using (var dimB = new SolidBrush(Color.FromArgb(140, 0, 0, 0)))
                using (var reg = new Region(new RectangleF(0, 0, comp.Width, comp.Height)))
                {
                    reg.Exclude(cropRect);
                    g.FillRegion(dimB, reg);
                }
                using (var p = new Pen(Color.White, 1 / zoom) { DashStyle = DashStyle.Dash }) g.DrawRectangle(p, cropRect.X, cropRect.Y, cropRect.Width, cropRect.Height);
            }
            else if (temp is BlurShape)
            {
                var r = ((BlurShape)temp).R;
                using (var hb = new HatchBrush(HatchStyle.LargeCheckerBoard, Color.FromArgb(120, 128, 128, 128), Color.FromArgb(120, 60, 60, 60))) g.FillRectangle(hb, r);
                using (var p = new Pen(Color.White, 1 / zoom) { DashStyle = DashStyle.Dash }) g.DrawRectangle(p, r);
            }
            else if (temp != null) temp.Draw(g);
            g.Restore(st);
        }

        // ---------------- zoom ----------------
        void SetZoom(float z)
        {
            zoom = Math.Max(0.05f, Math.Min(8f, z));
            canvas.Size = new Size((int)Math.Ceiling(baseImg.Width * zoom), (int)Math.Ceiling(baseImg.Height * zoom));
            zoomLabel.Text = (int)Math.Round(zoom * 100) + "%";
            CenterCanvas();
            canvas.Invalidate();
        }

        void ZoomFit()
        {
            var cs = scroller.ClientSize;
            float z = Math.Min((cs.Width - 20f) / baseImg.Width, (cs.Height - 20f) / baseImg.Height);
            SetZoom(Math.Min(1f, z));
        }

        void CenterCanvas()
        {
            var cs = scroller.ClientSize;
            int x = Math.Max(0, (cs.Width - canvas.Width) / 2), y = Math.Max(0, (cs.Height - canvas.Height) / 2);
            canvas.Location = new Point(x + scroller.AutoScrollPosition.X, y + scroller.AutoScrollPosition.Y);
        }

        void CanvasWheel(object sender, MouseEventArgs e)
        {
            if ((ModifierKeys & Keys.Control) == 0) return;
            SetZoom(zoom * (e.Delta > 0 ? 1.25f : 0.8f));
            var he = e as HandledMouseEventArgs;
            if (he != null) he.Handled = true;
        }

        // ---------------- mouse ----------------
        PointF ImgPt(Point p)
        {
            return new PointF(Math.Max(0, Math.Min(baseImg.Width, p.X / zoom)), Math.Max(0, Math.Min(baseImg.Height, p.Y / zoom)));
        }

        static PointF Snap45(PointF a, PointF b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
            double ang = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
            return new PointF((float)(a.X + len * Math.Cos(ang)), (float)(a.Y + len * Math.Sin(ang)));
        }

        static RectangleF Norm(PointF a, PointF b, bool square)
        {
            float w = b.X - a.X, h = b.Y - a.Y;
            if (square) { float m = Math.Max(Math.Abs(w), Math.Abs(h)); w = Math.Sign(w == 0 ? 1 : w) * m; h = Math.Sign(h == 0 ? 1 : h) * m; }
            return RectangleF.FromLTRB(Math.Min(a.X, a.X + w), Math.Min(a.Y, a.Y + h), Math.Max(a.X, a.X + w), Math.Max(a.Y, a.Y + h));
        }

        void CanvasDown(object sender, MouseEventArgs e)
        {
            canvas.Focus();
            if (e.Button != MouseButtons.Left) return;
            var p = ImgPt(e.Location);
            if (textBox != null) { CommitText(); return; }
            switch (tool)
            {
                case Tool.Text: StartText(p, e.Location); return;
                case Tool.Step:
                    PushUndo();
                    shapes.Add(new StepShape { C = p, Number = shapes.OfType<StepShape>().Count() + 1, Color = color, Width = width });
                    Changed();
                    return;
            }
            dragging = true;
            dragStart = p;
            switch (tool)
            {
                case Tool.Arrow: case Tool.Line: temp = new LineShape { A = p, B = p, Arrow = tool == Tool.Arrow, Color = color, Width = width }; break;
                case Tool.Box: case Tool.Ellipse: temp = new BoxShape { R = new RectangleF(p, SizeF.Empty), Ellipse = tool == Tool.Ellipse, Color = color, Width = width }; break;
                case Tool.Pen: case Tool.Highlight:
                    var f = new FreeShape { Highlighter = tool == Tool.Highlight, Color = tool == Tool.Highlight && color == Color.FromArgb(235, 40, 40) ? Color.FromArgb(255, 230, 0) : color, Width = width };
                    f.Pts.Add(p); temp = f; break;
                case Tool.Blur: temp = new BlurShape { R = new Rectangle(Point.Round(p), Size.Empty) }; break;
                case Tool.Crop: cropRect = new RectangleF(p, SizeF.Empty); temp = null; break;
            }
            canvas.Capture = true;
        }

        void CanvasMove(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            var p = ImgPt(e.Location);
            bool shift = (ModifierKeys & Keys.Shift) != 0;
            var line = temp as LineShape;
            var box = temp as BoxShape;
            var free = temp as FreeShape;
            var blur = temp as BlurShape;
            if (line != null) line.B = shift ? Snap45(dragStart, p) : p;
            else if (box != null) box.R = Norm(dragStart, p, shift);
            else if (free != null) { if (free.Pts.Count == 0 || Dist(free.Pts[free.Pts.Count - 1], p) > 1.5) free.Pts.Add(p); }
            else if (blur != null) blur.R = Rectangle.Round(Norm(dragStart, p, false));
            else if (tool == Tool.Crop) cropRect = Norm(dragStart, p, false);
            canvas.Invalidate();
        }

        static double Dist(PointF a, PointF b) { double dx = a.X - b.X, dy = a.Y - b.Y; return Math.Sqrt(dx * dx + dy * dy); }

        void CanvasUp(object sender, MouseEventArgs e)
        {
            if (!dragging || e.Button != MouseButtons.Left) return;
            dragging = false;
            canvas.Capture = false;
            if (tool == Tool.Crop)
            {
                var r = Rectangle.Round(cropRect);
                r.Intersect(new Rectangle(0, 0, baseImg.Width, baseImg.Height));
                if (r.Width >= 4 && r.Height >= 4)
                {
                    PushUndo();
                    var nb = comp.Clone(r, PixelFormat.Format32bppArgb);
                    allBases.Add(nb);
                    baseImg = nb;
                    shapes = new List<Shape>();
                    Changed();
                    ZoomFit();
                }
                canvas.Invalidate();
                return;
            }
            bool ok = true;
            var line = temp as LineShape; var box = temp as BoxShape; var free = temp as FreeShape; var blur = temp as BlurShape;
            if (line != null) ok = Dist(line.A, line.B) > 3;
            if (box != null) ok = box.R.Width > 2 && box.R.Height > 2;
            if (free != null) ok = free.Pts.Count > 1;
            if (blur != null) ok = blur.R.Width > 2 && blur.R.Height > 2;
            if (temp != null && ok) { PushUndo(); shapes.Add(temp); Changed(); }
            temp = null;
            canvas.Invalidate();
        }

        // ---------------- text ----------------
        void StartText(PointF imgP, Point screenP)
        {
            textPos = imgP;
            var probe = new TextShape { Width = width };
            textBox = new TextBox
            {
                Multiline = true, AcceptsReturn = true, BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", Math.Max(6f, probe.FontPx * zoom), FontStyle.Bold, GraphicsUnit.Pixel),
                ForeColor = color, BackColor = Color.FromArgb(250, 250, 250), Location = screenP,
                Width = (int)(260 * Native.Scale), Height = (int)(probe.FontPx * zoom * 1.6f) + 8
            };
            textBox.KeyDown += delegate(object s, KeyEventArgs ke)
            {
                if (ke.KeyCode == Keys.Enter && !ke.Shift) { ke.SuppressKeyPress = true; CommitText(); }
                else if (ke.KeyCode == Keys.Escape) { ke.SuppressKeyPress = true; CancelText(); }
            };
            textBox.TextChanged += delegate
            {
                var sz = TextRenderer.MeasureText(textBox.Text + "WW", textBox.Font);
                textBox.Width = Math.Max((int)(260 * Native.Scale), sz.Width + 10);
                textBox.Height = Math.Max(textBox.Height, sz.Height + 10);
            };
            canvas.Controls.Add(textBox);
            textBox.Focus();
        }

        void CommitText()
        {
            if (textBox == null) return;
            var t = textBox.Text.TrimEnd();
            var tb = textBox; textBox = null;
            canvas.Controls.Remove(tb); tb.Dispose();
            if (t.Length > 0)
            {
                PushUndo();
                shapes.Add(new TextShape { P = textPos, Text = t, Background = textBg, Color = color, Width = width });
                Changed();
            }
            canvas.Focus();
        }

        void CancelText()
        {
            if (textBox == null) return;
            var tb = textBox; textBox = null;
            canvas.Controls.Remove(tb); tb.Dispose();
            canvas.Focus();
        }

        // ---------------- undo / state ----------------
        void PushUndo()
        {
            undo.Push(new EdState { Base = baseImg, Shapes = new List<Shape>(shapes) });
            redo.Clear();
        }

        void Changed() { dirty = true; Render(); UpdateTitle(); }

        void Undo()
        {
            CommitText();
            if (undo.Count == 0) return;
            redo.Push(new EdState { Base = baseImg, Shapes = new List<Shape>(shapes) });
            Restore(undo.Pop());
        }

        void Redo()
        {
            if (redo.Count == 0) return;
            undo.Push(new EdState { Base = baseImg, Shapes = new List<Shape>(shapes) });
            Restore(redo.Pop());
        }

        void Restore(EdState s)
        {
            bool sizeChanged = s.Base.Size != baseImg.Size;
            baseImg = s.Base; shapes = new List<Shape>(s.Shapes);
            dirty = true; Render(); UpdateTitle();
            if (sizeChanged) ZoomFit();
        }

        void ClearAll()
        {
            if (shapes.Count == 0) return;
            PushUndo(); shapes.Clear(); Changed();
        }

        void UpdateTitle() { Text = "Screen Snapper Editor – " + Path.GetFileName(path) + (dirty ? " *" : ""); }

        // ---------------- save / copy ----------------
        bool SaveTo(string file)
        {
            CommitText();
            try
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                ScreenSnapper.Capture.SaveImage(comp, file, ext == ".jpg" || ext == ".jpeg" ? "jpg" : "png", settings.JpegQuality);
                path = file; dirty = false; UpdateTitle();
                statusText.Text = "Saved " + file;
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not save:\r\n" + ex.Message, "Screen Snapper", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        void SaveCopy()
        {
            CommitText();
            using (var sd = new SaveFileDialog())
            {
                sd.InitialDirectory = Path.GetDirectoryName(path);
                sd.FileName = Path.GetFileNameWithoutExtension(path) + "-edited" + Path.GetExtension(path);
                sd.Filter = "PNG image|*.png|JPG image|*.jpg";
                sd.FilterIndex = Path.GetExtension(path).ToLowerInvariant() == ".jpg" ? 2 : 1;
                if (sd.ShowDialog(this) == DialogResult.OK) SaveTo(sd.FileName);
            }
        }

        void CopyImage()
        {
            CommitText();
            try { Clipboard.SetImage(comp); statusText.Text = "Copied to clipboard."; }
            catch (Exception ex) { statusText.Text = "Copy failed: " + ex.Message; }
        }

        // ---------------- keys / closing ----------------
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (textBox != null && textBox.Focused) return base.ProcessCmdKey(ref msg, keyData);
            switch (keyData)
            {
                case Keys.Control | Keys.Z: Undo(); return true;
                case Keys.Control | Keys.Y: case Keys.Control | Keys.Shift | Keys.Z: Redo(); return true;
                case Keys.Control | Keys.S: SaveTo(path); return true;
                case Keys.Control | Keys.Shift | Keys.S: SaveCopy(); return true;
                case Keys.Control | Keys.C: CopyImage(); return true;
                case Keys.Control | Keys.D0: SetZoom(1f); return true;
                case Keys.Control | Keys.D9: ZoomFit(); return true;
                case Keys.A: SelectTool(Tool.Arrow); return true;
                case Keys.L: SelectTool(Tool.Line); return true;
                case Keys.R: SelectTool(Tool.Box); return true;
                case Keys.E: SelectTool(Tool.Ellipse); return true;
                case Keys.P: SelectTool(Tool.Pen); return true;
                case Keys.H: SelectTool(Tool.Highlight); return true;
                case Keys.B: SelectTool(Tool.Blur); return true;
                case Keys.T: SelectTool(Tool.Text); return true;
                case Keys.N: SelectTool(Tool.Step); return true;
                case Keys.C: SelectTool(Tool.Crop); return true;
                case Keys.Escape:
                    if (dragging) { dragging = false; temp = null; canvas.Capture = false; canvas.Invalidate(); return true; }
                    break;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            CommitText();
            if (dirty && e.CloseReason == CloseReason.UserClosing)
            {
                var r = MessageBox.Show(this, "Save your changes to " + Path.GetFileName(path) + "?", "Screen Snapper", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) { e.Cancel = true; return; }
                if (r == DialogResult.Yes && !SaveTo(path)) { e.Cancel = true; return; }
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (comp != null) comp.Dispose();
                foreach (var b in allBases) b.Dispose();
            }
            base.Dispose(disposing);
        }

        public event Action<string> Saved;
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (Saved != null) Saved(path);
        }
    }
}
