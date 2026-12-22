using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ScreenSnapper
{
    /// <summary>Text box that records a key combination. Backspace/Delete clears it.</summary>
    class HotkeyBox : TextBox
    {
        string value;
        public HotkeyBox()
        {
            ReadOnly = true;
            BackColor = SystemColors.Window;
            ShortcutsEnabled = false;
        }

        public string Value
        {
            get { return value; }
            set { this.value = string.IsNullOrWhiteSpace(value) ? "None" : value; Text = this.value; }
        }

        protected override bool IsInputKey(Keys keyData) { return true; }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            e.SuppressKeyPress = true; e.Handled = true;
            var key = e.KeyCode;
            if ((key == Keys.Back || key == Keys.Delete || key == Keys.Escape) && e.Modifiers == Keys.None) { Value = "None"; return; }
            if (key == Keys.Tab && e.Modifiers == Keys.None) { Parent.SelectNextControl(this, true, true, true, true); return; }
            var s = Hotkey.Format(e.KeyData);
            if (s == null) { Text = Hotkey.Format(e.Modifiers | Keys.A) != null ? (Hotkey.Format(e.Modifiers | Keys.A).Replace("+A", "+…")) : ""; return; }
            Value = s;
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            // PrintScreen only arrives as KeyUp
            if (e.KeyCode == Keys.PrintScreen) { Value = Hotkey.Format(e.KeyData); e.Handled = true; return; }
            if (Text != value) Text = value;
        }

        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Text = value; }
    }

    /// <summary>
    /// Settings dialog. Everything is auto-sized from the text, so nothing gets cut off at 125 % / 150 % scaling.
    /// Checkbox labels are short; the longer explanation sits in a grey line underneath.
    /// </summary>
    class SettingsForm : Form
    {
        public Settings Result;
        readonly Settings s;
        readonly Namer namer = new Namer();
        readonly float sc = Native.Scale;

        TextBox folder, template; Label preview;
        ComboBox format, afterCapture, delay, borderPx, screenBox;
        NumericUpDown quality;
        HotkeyBox hkCapture, hkFull, hkPick, hkEdit, hkRecord, hkPause;
        TextBox videoName;
        ComboBox recFps, recQuality, recSize, recCount, recMax;
        CheckBox recPc, recMic, recCursor;
        static readonly int[] Counts = { 0, 3, 5, 10 }, Limits = { 0, 10, 30, 60, 300, 600 };
        CheckBox clip, sound, flash, cursor, clientOnly, remember, outline, shadow, startWin, showHome, closeTray, updates;
        Button borderColor;
        Color bColor;
        List<KeyValuePair<string, string>> screenChoices;

        int S(int v) { return (int)Math.Round(v * sc); }
        int TextWidth { get { return S(520); } }

        public SettingsForm(Settings current)
        {
            s = current.Clone();
            Text = "Screen Snapper Settings";
            AutoScaleMode = AutoScaleMode.None; // sizes below are scaled by hand; text sizes itself
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(600), S(560));
            MinimumSize = new Size(S(480), S(380));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(S(8)) };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(S(86), S(28)) };
            var ok = new Button { Text = "Save", AutoSize = true, MinimumSize = new Size(S(86), S(28)) };
            ok.Click += delegate { if (Apply()) { DialogResult = DialogResult.OK; Close(); } };
            buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
            AcceptButton = ok; CancelButton = cancel;

            var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(S(10), S(4)) };
            Controls.Add(tabs);
            Controls.Add(buttons);

            // ---- Saving ----
            var p1 = Page(tabs, "Saving");
            folder = new TextBox { Text = s.Folder, Width = S(330) };
            var browse = new Button { Text = "Browse…", AutoSize = true };
            browse.Click += delegate
            {
                using (var fb = new FolderBrowserDialog { SelectedPath = folder.Text, Description = "Folder for screenshots" })
                    if (fb.ShowDialog(this) == DialogResult.OK) folder.Text = fb.SelectedPath;
            };
            Field(p1, "Save folder", Line(folder, browse), null);
            template = new TextBox { Text = s.NameTemplate, Width = S(330) };
            Field(p1, "File name", template, "{n} = number 0001, 0002…   {date} = 2026-12-20   {time} = 14-05-09   {window} = locked window title.   Example: wiki-spawner-{n}");
            preview = new Label { AutoSize = true, ForeColor = Color.SeaGreen, Margin = new Padding(S(4), 0, 0, S(10)) };
            p1.Controls.Add(preview);
            format = Combo(new[] { "PNG – best for menus and text", "JPG – smaller files" }, s.Format == "jpg" ? 1 : 0);
            Field(p1, "Format", format, null);
            quality = new NumericUpDown { Minimum = 10, Maximum = 100, Value = s.JpegQuality, Width = S(70) };
            Field(p1, "JPG quality", quality, "Only used for JPG. 90 is a good balance.");
            afterCapture = Combo(new[] { "Just save (fast, for many shots)", "Save and open the editor" }, s.OpenEditorAfterCapture ? 1 : 0);
            Field(p1, "After each shot", afterCapture, null);
            clip = Check(p1, "Also copy each shot to the clipboard", s.CopyToClipboard, "Handy for pasting straight into Discord or a wiki editor.");
            template.TextChanged += delegate { UpdatePreview(); };
            format.SelectedIndexChanged += delegate { UpdatePreview(); quality.Enabled = format.SelectedIndex == 1; };
            quality.Enabled = format.SelectedIndex == 1;

            // ---- Hotkeys ----
            var p2 = Page(tabs, "Hotkeys");
            Note(p2, "Click a box and press the keys you want. Backspace = no hotkey. Hotkeys work while any window (also a game) has focus, and never take focus away from it.");
            Field(p2, "Capture area / window", hkCapture = new HotkeyBox { Value = s.HkCapture, Width = S(220) }, null);
            Field(p2, "Capture full screen", hkFull = new HotkeyBox { Value = s.HkFull, Width = S(220) }, "Which monitor it takes is set on the Capture tab.");
            Field(p2, "Pick area / window", hkPick = new HotkeyBox { Value = s.HkPick, Width = S(220) }, null);
            Field(p2, "Edit last shot", hkEdit = new HotkeyBox { Value = s.HkEdit, Width = S(220) }, null);
            Field(p2, "Record video: start / stop", hkRecord = new HotkeyBox { Value = s.HkRecord, Width = S(220) }, null);
            Field(p2, "Pause / go on recording", hkPause = new HotkeyBox { Value = s.HkPause, Width = S(220) }, "Only used while recording; other programs get it the rest of the time.");
            Note(p2, "Plain PrintScreen is used by Windows' Snipping Tool. To use it here: Windows Settings › Accessibility › Keyboard › turn off \"Use the Print screen key to open screen capture\".");

            // ---- Capture ----
            var p3 = Page(tabs, "Capture");
            screenChoices = Monitors.Choices();
            screenBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(420) };
            int sel = 0;
            for (int i = 0; i < screenChoices.Count; i++)
            {
                screenBox.Items.Add(screenChoices[i].Value);
                if (screenChoices[i].Key == s.FullScreenTarget) sel = i;
            }
            screenBox.SelectedIndex = sel;
            Field(p3, "Full screen takes", screenBox, "Used by the full-screen hotkey, the Full screen button and the tray menu. The numbers match Windows Settings › System › Display.");
            delay = Combo(new[] { "None", "1 second", "2 seconds", "3 seconds", "5 seconds", "10 seconds" }, DelayIndex(s.DelaySeconds));
            Field(p3, "Delay before capture", delay, "Gives you time to open a hover menu or tooltip. Applies to every capture.");
            clientOnly = Check(p3, "Window capture: inside of the window only", s.WindowClientOnly, "Leaves out the title bar and borders. Best for games.");
            cursor = Check(p3, "Include the mouse cursor", s.IncludeCursor, null);
            sound = Check(p3, "Click sound on capture", s.Sound, null);
            flash = Check(p3, "Blink the outline on capture", s.Flash, "Only the outline blinks; nothing is drawn over the area.");
            outline = Check(p3, "Show the outline around the area", s.ShowOutline, "Thin strips just outside the area. Clicks always go through. Not shown when the area fills a whole monitor.");
            remember = Check(p3, "Remember the area between runs", s.RememberArea, null);

            // ---- Recording ----
            var pr = Page(tabs, "Recording");
            recPc = Check(pr, "Record PC sound", s.RecPcSound, "Everything you hear: the game, but also Discord and music.");
            recMic = Check(pr, "Record the microphone", s.RecMic, null);
            recCursor = Check(pr, "Show the mouse cursor", s.RecCursor, null);
            recFps = Combo(new[] { "30 fps – fine for menus and most clips", "60 fps – smoother gameplay, bigger files" }, s.RecFps == 60 ? 1 : 0);
            Field(pr, "Smoothness", recFps, null);
            recQuality = Combo(new[] { "Small files", "Medium", "High quality" }, s.RecQuality == "small" ? 0 : s.RecQuality == "high" ? 2 : 1);
            Field(pr, "Quality", recQuality, null);
            recSize = Combo(new[] { "Original size", "At most 1080 pixels high", "At most 720 pixels high" }, s.RecMaxHeight == 0 ? 0 : s.RecMaxHeight > 720 ? 1 : 2);
            Field(pr, "Video size", recSize, "Smaller areas keep their own size.");
            recCount = Combo(new[] { "None", "3 seconds", "5 seconds", "10 seconds" }, Math.Max(0, Array.IndexOf(Counts, s.RecCountdown)));
            Field(pr, "Countdown", recCount, null);
            recMax = Combo(new[] { "Only when I stop it", "After 10 seconds", "After 30 seconds", "After 1 minute", "After 5 minutes", "After 10 minutes" }, Math.Max(0, Array.IndexOf(Limits, s.RecMaxSeconds)));
            Field(pr, "Stop recording", recMax, null);
            videoName = new TextBox { Text = s.VideoNameTemplate, Width = S(330) };
            Field(pr, "Video file name", videoName, "Same codes as on the Saving tab. Videos go to the same folder.");
            Note(pr, "Recording uses FFmpeg, a free video tool that is downloaded once (115 MB) the first time you record.");

            // ---- Border & shadow ----
            var p4 = Page(tabs, "Border && shadow");
            borderPx = Combo(new[] { "None", "1 px", "2 px", "4 px", "8 px" }, BorderIndex(s.BorderPx));
            bColor = s.BorderColor;
            borderColor = new Button { Text = "Border colour…", AutoSize = true, BackColor = bColor, ForeColor = bColor.GetBrightness() > 0.5 ? Color.Black : Color.White, UseVisualStyleBackColor = false };
            borderColor.Click += delegate
            {
                using (var cd = new ColorDialog { Color = bColor, FullOpen = true })
                    if (cd.ShowDialog(this) == DialogResult.OK)
                    {
                        bColor = cd.Color; borderColor.BackColor = bColor;
                        borderColor.ForeColor = bColor.GetBrightness() > 0.5 ? Color.Black : Color.White;
                    }
            };
            Field(p4, "Border", Line(borderPx, borderColor), "Helps white menus stand out on a white wiki page. Added when the file is saved.");
            shadow = Check(p4, "Add a soft drop shadow", s.DropShadow, "PNG keeps the shadow transparent; JPG gets a white background.");

            // ---- Startup ----
            var p5 = Page(tabs, "Startup");
            showHome = Check(p5, "Show the Screen Snapper window when it starts", s.ShowHomeOnStart, null);
            startWin = Check(p5, "Start Screen Snapper with Windows", s.StartWithWindows, "Starts in the tray, hotkeys ready.");
            closeTray = Check(p5, "Close button (X) hides to the tray", s.CloseToTray, "Off: X quits Screen Snapper. On: X hides the window and the hotkeys keep working.");
            updates = Check(p5, "Check for updates when Screen Snapper starts", s.CheckUpdates, "Looks at the GitHub releases page and tells you when a new version is out. Nothing is installed without asking.");
            Note(p5, "Version " + Installer.Version + "   ·   Settings file: " + Settings.FilePath);

            UpdatePreview();
        }

        // ---------- layout helpers ----------
        FlowLayoutPanel Page(TabControl tabs, string title)
        {
            var page = new TabPage(title) { UseVisualStyleBackColor = true };
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(S(12), S(10), S(12), S(10)) };
            page.Controls.Add(flow);
            tabs.TabPages.Add(page);
            return flow;
        }

        static FlowLayoutPanel Line(params Control[] cs)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            foreach (var c in cs) f.Controls.Add(c);
            return f;
        }

        void Field(FlowLayoutPanel parent, string label, Control c, string note)
        {
            parent.Controls.Add(new Label { Text = label, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(S(2), S(6), 0, S(2)) });
            c.Margin = new Padding(S(2), 0, 0, note == null ? S(8) : S(2));
            parent.Controls.Add(c);
            if (note != null) Note(parent, note);
        }

        void Note(FlowLayoutPanel parent, string text)
        {
            parent.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(TextWidth, 0), ForeColor = Color.DimGray, Margin = new Padding(S(2), 0, 0, S(10)) });
        }

        CheckBox Check(FlowLayoutPanel parent, string text, bool value, string note)
        {
            var c = new CheckBox { Text = text, Checked = value, AutoSize = true, Margin = new Padding(S(2), S(6), 0, note == null ? S(6) : 0) };
            parent.Controls.Add(c);
            if (note != null)
                parent.Controls.Add(new Label { Text = note, AutoSize = true, MaximumSize = new Size(TextWidth - S(20), 0), ForeColor = Color.DimGray, Margin = new Padding(S(22), 0, 0, S(8)) });
            return c;
        }

        ComboBox Combo(string[] items, int selected)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(330) };
            c.Items.AddRange(items);
            c.SelectedIndex = selected;
            return c;
        }

        static int DelayIndex(int d) { return d <= 0 ? 0 : d == 1 ? 1 : d == 2 ? 2 : d <= 3 ? 3 : d <= 5 ? 4 : 5; }
        static int BorderIndex(int b) { return b <= 0 ? 0 : b == 1 ? 1 : b <= 2 ? 2 : b <= 4 ? 3 : 4; }

        void UpdatePreview()
        {
            var tmp = s.Clone();
            tmp.NameTemplate = template.Text;
            tmp.Format = format.SelectedIndex == 1 ? "jpg" : "png";
            preview.Text = "→ " + namer.Preview(tmp);
        }

        bool Apply()
        {
            if (string.IsNullOrWhiteSpace(folder.Text)) { MessageBox.Show(this, "Please choose a save folder."); return false; }
            foreach (var hb in new[] { hkCapture, hkFull, hkPick, hkEdit, hkRecord, hkPause })
            {
                uint m, v;
                if (hb.Value != "None" && !Hotkey.TryParse(hb.Value, out m, out v)) { MessageBox.Show(this, "Hotkey not understood: " + hb.Value); return false; }
            }
            s.Folder = folder.Text.Trim();
            s.NameTemplate = string.IsNullOrWhiteSpace(template.Text) ? "shot-{n}" : template.Text.Trim();
            s.Format = format.SelectedIndex == 1 ? "jpg" : "png";
            s.JpegQuality = (int)quality.Value;
            s.OpenEditorAfterCapture = afterCapture.SelectedIndex == 1;
            s.CopyToClipboard = clip.Checked;
            s.HkCapture = hkCapture.Value; s.HkFull = hkFull.Value; s.HkPick = hkPick.Value; s.HkEdit = hkEdit.Value;
            s.FullScreenTarget = screenChoices[Math.Max(0, screenBox.SelectedIndex)].Key;
            s.HkRecord = hkRecord.Value; s.HkPause = hkPause.Value;
            s.RecPcSound = recPc.Checked; s.RecMic = recMic.Checked; s.RecCursor = recCursor.Checked;
            s.RecFps = recFps.SelectedIndex == 1 ? 60 : 30;
            s.RecQuality = new[] { "small", "medium", "high" }[recQuality.SelectedIndex];
            s.RecMaxHeight = new[] { 0, 1080, 720 }[recSize.SelectedIndex];
            s.RecCountdown = Counts[recCount.SelectedIndex];
            s.RecMaxSeconds = Limits[recMax.SelectedIndex];
            s.VideoNameTemplate = string.IsNullOrWhiteSpace(videoName.Text) ? "clip-{n}" : videoName.Text.Trim();
            s.DelaySeconds = new[] { 0, 1, 2, 3, 5, 10 }[delay.SelectedIndex];
            s.WindowClientOnly = clientOnly.Checked;
            s.IncludeCursor = cursor.Checked;
            s.Sound = sound.Checked;
            s.Flash = flash.Checked;
            s.ShowOutline = outline.Checked;
            s.RememberArea = remember.Checked;
            s.BorderPx = new[] { 0, 1, 2, 4, 8 }[borderPx.SelectedIndex];
            s.BorderColor = bColor;
            s.DropShadow = shadow.Checked;
            s.ShowHomeOnStart = showHome.Checked;
            s.StartWithWindows = startWin.Checked;
            s.CloseToTray = closeTray.Checked;
            s.CheckUpdates = updates.Checked;
            Result = s;
            return true;
        }
    }
}
