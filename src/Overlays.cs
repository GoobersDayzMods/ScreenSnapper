using System;
using System.Drawing;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace ScreenSnapper
{
    static class Ui
    {
        static string iconFont;
        public static string IconFontName
        {
            get
            {
                if (iconFont == null)
                {
                    using (var fc = new InstalledFontCollection())
                        iconFont = fc.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
                }
                return iconFont;
            }
        }

        public static readonly Color Back = Color.FromArgb(32, 32, 36);
        public static readonly Color Hover = Color.FromArgb(58, 58, 66);
        public static readonly Color Accent = Color.FromArgb(255, 90, 40);
        /// <summary>Area outline and bar edges: calm light blue.</summary>
        public static readonly Color Frame = Color.FromArgb(130, 195, 255);

        public static Button IconButton(string glyph, string tip, ToolTip tt, float size)
        {
            var b = new Button();
            b.Text = glyph;
            b.Font = new Font(IconFontName, size);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Hover;
            b.BackColor = Back;
            b.ForeColor = Color.White;
            b.TabStop = false;
            b.UseVisualStyleBackColor = false;
            tt.SetToolTip(b, tip);
            return b;
        }
    }

    /// <summary>Small always-on-top bar for the current area. Never takes focus, never appears in captures.</summary>
    class AreaBar : Form
    {
        public event EventHandler CaptureClicked, PickClicked, WindowListClicked, OutlineClicked, EditClicked, FolderClicked, HomeClicked, CloseClicked, ResetCount;
        readonly Label title, count;
        readonly Button bOutline;
        readonly ToolTip tip = new ToolTip();
        public bool UserMoved;
        string normalTitle = "", status;
        readonly Timer flashTimer = new Timer();

        public AreaBar()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Ui.Back;
            ForeColor = Color.White;
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(502, 34);

            title = new Label { Location = new Point(8, 0), Size = new Size(170, 34), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            count = new Label { Location = new Point(178, 0), Size = new Size(62, 34), TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            Controls.Add(title); Controls.Add(count);
            tip.SetToolTip(count, "Shots taken this session (right-click the bar to reset)");

            int x = 246;
            Func<string, string, EventHandler, Button> add = delegate(string g, string t, EventHandler h)
            {
                var b = Ui.IconButton(g, t, tip, 11f);
                b.Location = new Point(x, 3); b.Size = new Size(30, 28);
                b.Click += h;
                Controls.Add(b); x += 31;
                return b;
            };
            add("\uE722", "Capture now", delegate { Fire(CaptureClicked); });
            add("\uE72C", "Re-pick: drag a box or click a window", delegate { Fire(PickClicked); });
            Button bList = null;
            bList = add("\uE7C4", "Lock to a window from a list (e.g. DayZ) – no clicking on the game", delegate { if (WindowListClicked != null) WindowListClicked(bList, EventArgs.Empty); });
            bOutline = add("\uE890", "Show / hide the area outline", delegate { Fire(OutlineClicked); });
            add("\uE70F", "Edit the last shot", delegate { Fire(EditClicked); });
            add("\uE838", "Open the screenshot folder", delegate { Fire(FolderClicked); });
            add("\uE80F", "Open the Screen Snapper window", delegate { Fire(HomeClicked); });
            var close = add("\uE711", "Close: forget this area and hide the bar", delegate { Fire(CloseClicked); });
            close.FlatAppearance.MouseOverBackColor = Color.FromArgb(196, 43, 28);

            MouseEventHandler drag = delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) { Native.DragWindow(Handle); UserMoved = true; }
            };
            MouseDown += drag; title.MouseDown += drag; count.MouseDown += drag;

            var menu = new ContextMenuStrip();
            menu.Items.Add("Reset shot counter", null, delegate { Fire(ResetCount); });
            menu.Items.Add("Hide bar", null, delegate { Hide(); });
            ContextMenuStrip = menu; title.ContextMenuStrip = menu; count.ContextMenuStrip = menu;

            flashTimer.Interval = 350;
            flashTimer.Tick += delegate { flashTimer.Stop(); count.ForeColor = Color.White; };
        }

        void Fire(EventHandler h) { if (h != null) h(this, EventArgs.Empty); }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.ExcludeFromCapture(Handle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Ui.Frame)) e.Graphics.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }

        public void SetTitle(string t, string tooltip)
        {
            normalTitle = t;
            if (status == null) title.Text = t;
            tip.SetToolTip(title, tooltip);
        }

        public void SetStatus(string s)
        {
            status = s;
            title.Text = s ?? normalTitle;
            title.ForeColor = s == null ? Color.White : Color.FromArgb(255, 200, 80);
        }

        public void SetCount(int n, string last)
        {
            count.Text = n + (n == 1 ? " shot" : " shots");
            tip.SetToolTip(count, last == null ? "Shots taken this session" : "Last: " + last + "\r\n(right-click the bar to reset)");
        }

        public void Pulse()
        {
            count.ForeColor = Color.FromArgb(110, 230, 120);
            flashTimer.Stop(); flashTimer.Start();
        }

        public void SetOutlineShown(bool shown)
        {
            bOutline.Text = shown ? "\uE890" : "\uED1A";
        }
    }

    /// <summary>One thin click-through strip of the outline.</summary>
    class StripForm : Form
    {
        public StripForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Ui.Frame;
            MinimumSize = new Size(1, 1);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_LAYERED | Native.WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.SetLayeredWindowAttributes(Handle, 0, 170, 2); // LWA_ALPHA
            Native.ExcludeFromCapture(Handle);
        }

        // Never take part in hit-testing: clicks always go to the window below.
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; } // WM_NCHITTEST -> HTTRANSPARENT
            base.WndProc(ref m);
        }
    }

    /// <summary>
    /// Marks the capture area with four thin strips just OUTSIDE its edges.
    /// Nothing ever covers the area itself, so the game/app inside keeps every click.
    /// If the area fills a whole monitor there is no room outside it, so no outline is drawn.
    /// </summary>
    class Outline
    {
        readonly StripForm[] strips = { new StripForm(), new StripForm(), new StripForm(), new StripForm() };
        readonly int t;
        Rectangle target;
        bool visible;

        public Outline() { t = Math.Max(2, (int)Math.Round(3 * Native.Scale)); }

        public int Thickness { get { return t; } }
        public bool Visible { get { return visible; } }

        public static bool FillsMonitor(Rectangle r)
        {
            foreach (var s in Screen.AllScreens)
            {
                var b = s.Bounds;
                if (r.Contains(Rectangle.Inflate(b, -2, -2))) return true;
            }
            return false;
        }

        public void SetTarget(Rectangle r)
        {
            target = r;
            if (FillsMonitor(r)) { HideStrips(); return; }
            strips[0].Bounds = new Rectangle(r.X - t, r.Y - t, r.Width + 2 * t, t); // top
            strips[1].Bounds = new Rectangle(r.X - t, r.Bottom, r.Width + 2 * t, t); // bottom
            strips[2].Bounds = new Rectangle(r.X - t, r.Y, t, r.Height);             // left
            strips[3].Bounds = new Rectangle(r.Right, r.Y, t, r.Height);             // right
            if (visible) foreach (var s in strips) if (!s.Visible) s.Show();
        }

        public void Show()
        {
            visible = true;
            if (FillsMonitor(target)) return;
            foreach (var s in strips) if (!s.Visible) s.Show();
        }

        public void Hide() { visible = false; HideStrips(); }

        void HideStrips() { foreach (var s in strips) if (s.Visible) s.Hide(); }

        /// <summary>Capture feedback: strips blink white. Nothing is drawn over the area.</summary>
        public void Blink()
        {
            if (!visible || FillsMonitor(target)) return;
            foreach (var s in strips) s.BackColor = Color.White;
            var tm = new Timer { Interval = 140 };
            tm.Tick += delegate { tm.Stop(); tm.Dispose(); foreach (var s in strips) s.BackColor = Ui.Frame; };
            tm.Start();
        }
    }
}
