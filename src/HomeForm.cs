using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ScreenSnapper
{
    /// <summary>The launcher window: big buttons plus recent shots.</summary>
    class HomeForm : Form
    {
        readonly App app;
        readonly Label statusLabel, hotkeyLabel;
        readonly FlowLayoutPanel cards;
        readonly ContextMenuStrip cardMenu;
        readonly Panel installBanner;
        int generation;
        static readonly Size ThumbSize = new Size(176, 110);
        public bool ReallyClose;
        ToolStripMenuItem updateItem;
        ToolTip screenTip;

        public HomeForm(App app)
        {
            this.app = app;
            Text = "Screen Snapper by Goobers";
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9f);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1030, 560);
            MinimumSize = new Size(1030, 420);
            BackColor = Color.FromArgb(246, 246, 248);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var top = new Panel { Dock = DockStyle.Top, Height = 174, Width = 1030, BackColor = Ui.Back };
            var title = new Label { Text = "Screen Snapper", Font = new Font("Segoe UI", 16f, FontStyle.Bold), ForeColor = Color.White, Location = new Point(16, 6), AutoSize = true };
            statusLabel = new Label { ForeColor = Color.FromArgb(255, 200, 80), Location = new Point(20, 46), Size = new Size(780, 26), AutoEllipsis = true };
            hotkeyLabel = new Label { ForeColor = Color.Gainsboro, Location = new Point(20, 71), Size = new Size(780, 26), AutoEllipsis = true };
            top.Controls.Add(title); top.Controls.Add(statusLabel); top.Controls.Add(hotkeyLabel);

            // Branding on the right: "by Goobers" + logo
            var logo = new PictureBox { Size = new Size(40, 40), Location = new Point(1030 - 16 - 40, 6), SizeMode = PictureBoxSizeMode.Zoom, Anchor = AnchorStyles.Top | AnchorStyles.Right, BackColor = Color.Transparent };
            try
            {
                using (var rs = typeof(HomeForm).Assembly.GetManifestResourceStream("ScreenSnapper.goobers-logo.png"))
                    if (rs != null) logo.Image = new Bitmap(rs);
            }
            catch { }
            var by = new Label { Text = "by Goobers", Font = new Font("Segoe UI", 13f, FontStyle.Bold), ForeColor = Color.FromArgb(245, 197, 24), AutoSize = false, Size = new Size(260, 40), Location = new Point(logo.Left - 264, 6), TextAlign = ContentAlignment.MiddleRight, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            top.Controls.Add(logo); top.Controls.Add(by);
            statusLabel.Size = new Size(1030 - 40, 26); hotkeyLabel.Size = new Size(1030 - 40, 26);
            statusLabel.Anchor = hotkeyLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            int x = 16;
            Func<string, string, string, EventHandler, Button> big = delegate(string glyph, string text, string tip, EventHandler h)
            {
                var b = new Button
                {
                    Location = new Point(x, 100), Size = new Size(104, 62), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(48, 48, 54),
                    ForeColor = Color.White, TabStop = true, UseVisualStyleBackColor = false, Text = "", Tag = glyph
                };
                b.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 78);
                b.FlatAppearance.MouseOverBackColor = Ui.Hover;
                b.Paint += delegate(object s, PaintEventArgs e)
                {
                    float sc = b.Height / 62f;
                    using (var gf = new Font(Ui.IconFontName, 15f))
                        TextRenderer.DrawText(e.Graphics, glyph, gf, new Rectangle(0, (int)(6 * sc), b.Width, (int)(28 * sc)), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    TextRenderer.DrawText(e.Graphics, text, b.Font, new Rectangle(0, (int)(34 * sc), b.Width, (int)(24 * sc)), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                };
                b.Click += h;
                new ToolTip().SetToolTip(b, tip);
                top.Controls.Add(b);
                x += 110;
                return b;
            };
            big("\uE7C5", "Pick area", "Drag a box, or click a window (e.g. the game) to lock onto it", delegate { app.Pick(); });
            big("\uE7C4", "Window list", "Lock to a window picked from a list (e.g. DayZ) – no clicking on the game", delegate(object s, EventArgs e) { app.ShowWindowMenu((Control)s); });
            big("\uE722", "Capture", "Capture the area / window now (same as the hotkey)", delegate { app.RequestCapture(false, 350); });
            var fs = big("\uE7F4", "Full screen", "Capture the full screen now (the arrow beside it picks which screen)", delegate { app.RequestCapture(true, 350); });
            fs.Width = 80;
            var pickScreen = new Button
            {
                Location = new Point(fs.Right, fs.Top), Size = new Size(24, fs.Height), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(58, 58, 66),
                ForeColor = Color.White, UseVisualStyleBackColor = false, Text = "\uE70D", Font = new Font(Ui.IconFontName, 9f)
            };
            pickScreen.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 78);
            pickScreen.FlatAppearance.MouseOverBackColor = Ui.Hover;
            screenTip = new ToolTip();
            pickScreen.MouseEnter += delegate { screenTip.SetToolTip(pickScreen, "Which screen Full screen takes – now: " + Monitors.Describe(app.Settings.FullScreenTarget)); };
            pickScreen.Click += delegate { app.ShowFullScreenMenu(pickScreen, false); };
            top.Controls.Add(pickScreen);
            var rec = big("\uE714", "Record", "Record a video of the area / window (click again to stop)", delegate { app.ToggleRecord(null); });
            rec.Width = 80;
            var recOpts = new Button
            {
                Location = new Point(rec.Right, rec.Top), Size = new Size(24, rec.Height), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(58, 58, 66),
                ForeColor = Color.White, UseVisualStyleBackColor = false, Text = "\uE70D", Font = new Font(Ui.IconFontName, 9f)
            };
            recOpts.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 78);
            recOpts.FlatAppearance.MouseOverBackColor = Ui.Hover;
            screenTip.SetToolTip(recOpts, "Full screen, sound, smoothness, quality…");
            recOpts.Click += delegate { app.ShowRecordMenu(recOpts); };
            top.Controls.Add(recOpts);
            big("\uE916", "In 3 s", "Capture after 3 seconds – time to open a hover menu", delegate { app.RequestCapture(false, 3000); });
            big("\uE916", "In 5 s", "Capture after 5 seconds", delegate { app.RequestCapture(false, 5000); });
            big("\uE838", "Folder", "Open the screenshot folder", delegate { app.OpenFolder(); });
            big("\uE713", "Settings", "Hotkeys, file names, format, delay, border…", delegate { app.ShowSettings(); });

            installBanner = new Panel { Dock = DockStyle.Top, Height = 40, Width = 1030, BackColor = Color.FromArgb(255, 243, 205), Visible = false };
            var bannerText = new Label { Text = "Not installed yet. Install it to get shortcuts and an uninstaller.", Location = new Point(14, 8), Size = new Size(640, 26) };
            var bannerBtn = new Button { Text = "Install…", Location = new Point(1030 - 14 - 100, 3), Size = new Size(100, 34), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            bannerBtn.Click += delegate { if (Installer.RunInstallDialog(this)) app.Quit(); };
            installBanner.Controls.Add(bannerText); installBanner.Controls.Add(bannerBtn);

            var recentHead = new Panel { Dock = DockStyle.Top, Height = 34, Width = 1030 };
            var rl = new Label { Text = "Recent shots  –  type under a picture + Enter to rename it  ·  double-click a picture to edit, a video to trim", Location = new Point(14, 9), AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            var refresh = new LinkLabel { Text = "Refresh", Location = new Point(1030 - 14 - 54, 9), AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            refresh.Click += delegate { RefreshRecent(); };
            recentHead.Controls.Add(rl); recentHead.Controls.Add(refresh);

            cards = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true, BackColor = Color.FromArgb(238, 238, 242), Padding = new Padding(6) };
            cards.Click += delegate { Select(null); };
            cardMenu = new ContextMenuStrip();
            var miOpen = cardMenu.Items.Add("Edit (arrows, boxes, text…)", null, delegate { var c = CardFromMenu(); if (c != null) app.OpenEditor(c.Path); });
            cardMenu.Items.Add("Rename", null, delegate { var c = CardFromMenu(); if (c != null) c.FocusName(); });
            cardMenu.Items.Add("Open in default viewer", null, delegate { var c = CardFromMenu(); if (c != null) App.ShellOpen(c.Path); });
            cardMenu.Items.Add("Copy", null, delegate { var c = CardFromMenu(); if (c != null) CopyImage(c.Path); });
            cardMenu.Items.Add("Show in folder", null, delegate { var c = CardFromMenu(); if (c != null) App.ShowInFolder(c.Path); });
            cardMenu.Items.Add(new ToolStripSeparator());
            cardMenu.Items.Add("Delete (to Recycle Bin)", null, delegate { DeleteCard(CardFromMenu()); });
            cardMenu.Opening += delegate
            {
                var c = CardFromMenu();
                if (c != null) miOpen.Text = Media.IsVideo(c.Path) ? "Trim / make a GIF…" : Media.IsGif(c.Path) ? "Open" : "Edit (arrows, boxes, text…)";
            };
            Controls.Add(cards);
            Controls.Add(recentHead);
            Controls.Add(installBanner);
            Controls.Add(top);

            var mm = new MenuStrip();
            var file = new ToolStripMenuItem("&File");
            file.DropDownItems.Add("Open folder", null, delegate { app.OpenFolder(); });
            file.DropDownItems.Add("Settings…", null, delegate { app.ShowSettings(); });
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add("Hide to tray", null, delegate { Hide(); });
            file.DropDownItems.Add("Quit Screen Snapper", null, delegate { app.Quit(); });
            var helpM = new ToolStripMenuItem("&Help");
            helpM.DropDownItems.Add("Install / update on this PC…", null, delegate { if (Installer.RunInstallDialog(this)) app.Quit(); });
            helpM.DropDownItems.Add("Open README", null, delegate { app.OpenReadme(); });
            helpM.DropDownItems.Add("About", null, delegate { MessageBox.Show(this, "Screen Snapper " + Installer.Version + " by Goobers\r\nQuick screenshots and clips for wiki pages.", "About"); });
            updateItem = new ToolStripMenuItem("Check for updates", null, delegate { app.CheckForUpdates(); });
            helpM.DropDownItems.Insert(0, new ToolStripMenuItem("Check for updates…", null, delegate { app.CheckForUpdates(); }));
            helpM.DropDownItems.Insert(1, new ToolStripMenuItem("Releases page on GitHub", null, delegate { App.ShellOpen(Updater.ReleasesPage); }));
            mm.Items.Add(file); mm.Items.Add(helpM); mm.Items.Add(updateItem);
            MainMenuStrip = mm;
            Controls.Add(mm);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            installBanner.Visible = !Installer.IsRunningInstalled;
            RefreshRecent();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible && IsHandleCreated) { installBanner.Visible = !Installer.IsRunningInstalled; UpdateStatus(); RefreshRecent(); }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!ReallyClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                if (app.Settings.CloseToTray) { Hide(); app.NotifyHiddenToTray(); }
                else BeginInvoke(new Action(app.Quit)); // X = quit the whole app
                return;
            }
            base.OnFormClosing(e);
        }

        public void ShowUpdateAvailable(string version)
        {
            if (updateItem == null) return;
            updateItem.Text = "Update to " + version + " available!";
            updateItem.ForeColor = Color.FromArgb(200, 90, 0);
            updateItem.Font = new Font(updateItem.Font, FontStyle.Bold);
        }

        public void UpdateStatus()
        {
            if (!IsHandleCreated) return;
            statusLabel.Text = app.TargetDescription;
            var s = app.Settings;
            hotkeyLabel.Text = "Capture = " + Hotkey.Display(s.HkCapture) + "    Full screen = " + Hotkey.Display(s.HkFull)
                + "    Pick area = " + Hotkey.Display(s.HkPick) + "    Record = " + Hotkey.Display(s.HkRecord);
        }

        public event Action<string, string> Renamed; // old path, new path

        ShotCard SelectedCard()
        {
            return cards.Controls.OfType<ShotCard>().FirstOrDefault(c => c.Selected);
        }

        void Select(ShotCard c)
        {
            foreach (var o in cards.Controls.OfType<ShotCard>()) o.Selected = o == c;
        }

        ShotCard CardFromMenu()
        {
            Control c = cardMenu.SourceControl;
            while (c != null && !(c is ShotCard)) c = c.Parent;
            return c as ShotCard;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!(ActiveControl is TextBox))
            {
                var c = SelectedCard();
                if (c != null && keyData == Keys.Delete) { DeleteCard(c); return true; }
                if (c != null && keyData == (Keys.Control | Keys.C)) { CopyImage(c.Path); return true; }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void CopyImage(string p)
        {
            try
            {
                if (Media.IsImage(p)) using (var img = LoadImage(p)) Clipboard.SetImage(img);
                else Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { p }); // paste into Discord or a folder
            }
            catch { }
        }

        void DeleteCard(ShotCard c)
        {
            if (c == null) return;
            if (MessageBox.Show(this, "Move " + Path.GetFileName(c.Path) + " to the Recycle Bin?", "Screen Snapper", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(c.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                cards.Controls.Remove(c);
                c.Dispose();
            }
            catch { }
        }

        static Bitmap LoadImage(string p)
        {
            using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var img = Image.FromStream(fs, false, false))
                return new Bitmap(img);
        }

        static Bitmap MakeThumb(string p, Size sz)
        {
            if (Media.IsVideo(p)) return Ffmpeg.VideoThumb(p, sz);
            var t = new Bitmap(sz.Width, sz.Height);
            using (var img = LoadImage(p))
            using (var g = Graphics.FromImage(t))
            {
                g.Clear(Color.FromArgb(235, 235, 238));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                float k = Math.Min(1f, Math.Min((float)sz.Width / img.Width, (float)sz.Height / img.Height));
                float w = img.Width * k, h = img.Height * k;
                g.DrawImage(img, (sz.Width - w) / 2, (sz.Height - h) / 2, w, h);
                if (Media.IsGif(p)) Ffmpeg.Tag(g, sz, "GIF");
            }
            return t;
        }

        public static Size ThumbPx { get { float s = Native.Scale; return new Size((int)(ThumbSize.Width * s), (int)(ThumbSize.Height * s)); } }

        void ClearCards()
        {
            var old = cards.Controls.OfType<ShotCard>().ToList();
            cards.Controls.Clear();
            foreach (var c in old) c.Dispose();
        }

        public void RefreshRecent()
        {
            if (!IsHandleCreated) return;
            int gen = ++generation;
            cards.SuspendLayout();
            ClearCards();
            cards.ResumeLayout();
            string folder = app.Settings.Folder;
            var tsz = ThumbPx;
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<string> files;
                try
                {
                    files = Directory.Exists(folder)
                        ? new DirectoryInfo(folder).GetFiles().Where(f => Media.IsAny(f.Name))
                            .OrderByDescending(f => f.LastWriteTimeUtc).Take(MaxCards).Select(f => f.FullName).ToList()
                        : new List<string>();
                }
                catch { files = new List<string>(); }
                foreach (var f in files)
                {
                    if (gen != generation) return;
                    Bitmap th;
                    try { th = MakeThumb(f, tsz); } catch { continue; }
                    var ff = f; var tt = th;
                    try
                    {
                        BeginInvoke(new Action(delegate
                        {
                            if (gen != generation || IsDisposed) { tt.Dispose(); return; }
                            // A shot saved while this list was loading has already added its own card.
                            if (HasCard(ff)) { tt.Dispose(); return; }
                            AddCard(ff, tt, false);
                        }));
                    }
                    catch { tt.Dispose(); return; }
                }
            });
        }

        bool HasCard(string path)
        {
            return cards.Controls.OfType<ShotCard>().Any(c => string.Equals(c.Path, path, StringComparison.OrdinalIgnoreCase));
        }

        const int MaxCards = 60;

        ShotCard AddCard(string path, Bitmap thumb, bool atTop)
        {
            var c = new ShotCard(path, thumb, ThumbPx);
            c.ContextMenuStrip = cardMenu;
            c.Picked += delegate { Select(c); };
            c.Opened += delegate { app.OpenEditor(c.Path); };
            c.RenamedFile += delegate(string o, string n) { if (Renamed != null) Renamed(o, n); };
            c.EnterPressed += delegate
            {
                int i = cards.Controls.GetChildIndex(c);
                if (i + 1 < cards.Controls.Count) ((ShotCard)cards.Controls[i + 1]).FocusName();
            };
            cards.Controls.Add(c);
            if (atTop) cards.Controls.SetChildIndex(c, 0);
            while (cards.Controls.Count > MaxCards)
            {
                var last = cards.Controls[cards.Controls.Count - 1];
                cards.Controls.Remove(last);
                last.Dispose();
            }
            return c;
        }

        /// <summary>Called after a shot is saved. Never takes focus.</summary>
        public void AddShot(string path)
        {
            if (!IsHandleCreated || !Visible) return;
            try
            {
                foreach (var existing in cards.Controls.OfType<ShotCard>())
                    if (string.Equals(existing.Path, path, StringComparison.OrdinalIgnoreCase)) { existing.ReloadThumb(MakeThumb(path, ThumbPx)); return; }
                var c = AddCard(path, MakeThumb(path, ThumbPx), true);
                cards.AutoScrollPosition = new Point(0, 0);
                c.Flash();
            }
            catch { }
        }

        /// <summary>Called when the editor saved over a file.</summary>
        public void ReloadShot(string path)
        {
            if (!IsHandleCreated) return;
            foreach (var existing in cards.Controls.OfType<ShotCard>())
                if (string.Equals(existing.Path, path, StringComparison.OrdinalIgnoreCase))
                    try { existing.ReloadThumb(MakeThumb(path, ThumbPx)); } catch { }
        }
    }

    /// <summary>One recent shot: thumbnail with an editable name underneath.</summary>
    class ShotCard : Panel
    {
        public string Path;
        public event EventHandler Picked, Opened, EnterPressed;
        public event Action<string, string> RenamedFile;
        readonly PictureBox pic;
        readonly TextBox box;
        readonly Label ext, status;
        readonly System.Windows.Forms.Timer flashTimer = new System.Windows.Forms.Timer();
        bool selected;

        public ShotCard(string path, Bitmap thumb, Size thumbSize)
        {
            Path = path;
            float s = Native.Scale;
            int pad = (int)(6 * s);
            Size = new Size(thumbSize.Width + 2 * pad, thumbSize.Height + (int)(62 * s));
            Margin = new Padding((int)(5 * s));
            BackColor = Color.White;

            pic = new PictureBox { Location = new Point(pad, pad), Size = thumbSize, SizeMode = PictureBoxSizeMode.Zoom, Image = thumb, Cursor = Cursors.Hand };
            var tip = new ToolTip();
            tip.SetToolTip(pic, (Media.IsVideo(path) ? "Double-click to trim or make a GIF  ·" : Media.IsGif(path) ? "Double-click to open  ·" : "Double-click to edit  ·") + "  right-click for more\r\n" + path);
            pic.Click += delegate { if (Picked != null) Picked(this, EventArgs.Empty); };
            pic.DoubleClick += delegate { if (Opened != null) Opened(this, EventArgs.Empty); };
            Click += delegate { if (Picked != null) Picked(this, EventArgs.Empty); };

            ext = new Label { Text = System.IO.Path.GetExtension(path), AutoSize = true, ForeColor = Color.Gray };
            int extW = TextRenderer.MeasureText(ext.Text, Font).Width;
            box = new TextBox
            {
                Location = new Point(pad, pad + thumbSize.Height + (int)(6 * s)),
                Width = thumbSize.Width - extW - 2,
                Text = System.IO.Path.GetFileNameWithoutExtension(path),
                Font = new Font("Segoe UI", 9.5f)
            };
            tip.SetToolTip(box, "Type a name and press Enter to rename the file. Esc = undo.");
            ext.Location = new Point(box.Right + 1, box.Top + (int)(3 * s));
            status = new Label { Location = new Point(pad, box.Bottom + (int)(3 * s)), Size = new Size(thumbSize.Width, (int)(18 * s)), ForeColor = Color.Gray, AutoEllipsis = true };
            try { status.Text = File.GetLastWriteTime(path).ToString("HH:mm:ss  ddd d MMM") + (Media.IsImage(path) ? "" : "  ·  " + Media.SizeText(path)); } catch { }

            box.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Rename(); if (EnterPressed != null) EnterPressed(this, EventArgs.Empty); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; box.Text = System.IO.Path.GetFileNameWithoutExtension(Path); box.SelectAll(); }
            };
            box.Enter += delegate { if (Picked != null) Picked(this, EventArgs.Empty); BeginInvoke(new Action(box.SelectAll)); };
            box.Leave += delegate { Rename(); };

            Controls.Add(pic); Controls.Add(box); Controls.Add(ext); Controls.Add(status);

            flashTimer.Interval = 1200;
            flashTimer.Tick += delegate { flashTimer.Stop(); BackColor = selected ? Color.FromArgb(220, 235, 255) : Color.White; };
        }

        public bool Selected
        {
            get { return selected; }
            set { selected = value; BackColor = value ? Color.FromArgb(220, 235, 255) : Color.White; }
        }

        public void FocusName() { box.Focus(); }

        public void Flash()
        {
            BackColor = Color.FromArgb(255, 238, 200);
            flashTimer.Stop(); flashTimer.Start();
        }

        public void ReloadThumb(Bitmap b)
        {
            var old = pic.Image; pic.Image = b; if (old != null) old.Dispose();
        }

        void Rename()
        {
            string cur = System.IO.Path.GetFileNameWithoutExtension(Path);
            string want = ScreenSnapper.Capture.Sanitize(box.Text ?? "");
            if (want.Length == 0 || want == cur) { box.Text = cur; return; }
            string dir = System.IO.Path.GetDirectoryName(Path), e = System.IO.Path.GetExtension(Path);
            try
            {
                if (!File.Exists(Path)) { status.Text = "File is gone (moved or deleted)"; status.ForeColor = Color.Firebrick; return; }
                string np = System.IO.Path.Combine(dir, want + e);
                for (int i = 2; File.Exists(np) && !string.Equals(np, Path, StringComparison.OrdinalIgnoreCase); i++)
                    np = System.IO.Path.Combine(dir, want + "_" + i + e);
                File.Move(Path, np);
                string old = Path;
                Path = np;
                box.Text = System.IO.Path.GetFileNameWithoutExtension(np);
                status.Text = "Renamed ✓";
                status.ForeColor = Color.SeaGreen;
                if (RenamedFile != null) RenamedFile(old, np);
            }
            catch (Exception ex)
            {
                status.Text = "Could not rename: " + ex.Message;
                status.ForeColor = Color.Firebrick;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (box.Focused) Rename();
                flashTimer.Dispose();
                if (pic.Image != null) pic.Image.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
