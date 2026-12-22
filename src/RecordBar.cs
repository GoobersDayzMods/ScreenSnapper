using System;
using System.Drawing;
using System.Windows.Forms;

namespace ScreenSnapper
{
    /// <summary>Always-on-top bar while recording: time, pause, stop, throw away. Never in the video, never takes focus.</summary>
    class RecordBar : Form
    {
        public event Action PauseClicked, StopClicked, DiscardClicked;
        readonly Label dot, time, info;
        readonly Button pause;
        readonly ToolTip tip = new ToolTip();

        public RecordBar()
        {
            float s = Native.Scale;
            Func<double, int> S = delegate(double v) { return (int)Math.Round(v * s); };
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false; TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Ui.Back; ForeColor = Color.White;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(S(330), S(36));

            dot = new Label { Text = "●", ForeColor = Color.FromArgb(255, 70, 60), Font = new Font("Segoe UI", 12f), Location = new Point(S(6), 0), Size = new Size(S(22), S(34)), TextAlign = ContentAlignment.MiddleCenter };
            time = new Label { Font = new Font("Segoe UI", 11f, FontStyle.Bold), Location = new Point(S(28), 0), Size = new Size(S(62), S(36)), TextAlign = ContentAlignment.MiddleLeft };
            info = new Label { ForeColor = Color.Gainsboro, Location = new Point(S(90), 0), Size = new Size(S(134), S(36)), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            Controls.Add(dot); Controls.Add(time); Controls.Add(info);
            int x = S(228);
            Func<string, string, Action, Button> add = delegate(string g, string t, Action a)
            {
                var b = Ui.IconButton(g, t, tip, 11f);
                b.SetBounds(x, S(4), S(31), S(28)); x += S(32);
                b.Click += delegate { a(); };
                Controls.Add(b);
                return b;
            };
            pause = add("\uE769", "Pause", delegate { if (PauseClicked != null) PauseClicked(); });
            add("\uE71A", "Stop and save", delegate { if (StopClicked != null) StopClicked(); }).ForeColor = Color.FromArgb(255, 110, 95);
            add("\uE74D", "Throw this recording away", delegate { if (DiscardClicked != null) DiscardClicked(); });
            MouseEventHandler drag = delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Native.DragWindow(Handle); };
            MouseDown += drag; dot.MouseDown += drag; time.MouseDown += drag; info.MouseDown += drag;
        }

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

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.ExcludeFromCapture(Handle); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Ui.Frame)) e.Graphics.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }

        static void Set(Control c, string t) { if (c.Text != t) c.Text = t; }

        public void Update(string timeText, string infoText, bool blinkOn, bool paused, bool canPause)
        {
            Set(time, timeText); Set(info, infoText);
            tip.SetToolTip(info, infoText);
            dot.ForeColor = paused ? Color.FromArgb(255, 200, 80) : blinkOn ? Color.FromArgb(255, 70, 60) : Color.FromArgb(110, 40, 36);
            string g = paused ? "\uE768" : "\uE769";
            if (pause.Text != g) { pause.Text = g; tip.SetToolTip(pause, paused ? "Go on recording" : "Pause"); }
            if (pause.Enabled != canPause) pause.Enabled = canPause;
        }
    }
}
