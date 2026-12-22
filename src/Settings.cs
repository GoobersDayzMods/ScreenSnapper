using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ScreenSnapper
{
    class Settings
    {
        // Files
        public string Folder;
        public string NameTemplate = "shot-{n}";
        public string Format = "png";          // png | jpg
        public int JpegQuality = 90;
        public bool OpenEditorAfterCapture = false;

        // Hotkeys
        public string HkCapture = "Ctrl+PrintScreen";
        public string HkFull = "Ctrl+Shift+PrintScreen";
        public string HkPick = "Shift+PrintScreen";
        public string HkEdit = "Ctrl+Shift+E";

        // Capture
        public int DelaySeconds = 0;
        public bool CopyToClipboard = false;
        public bool Sound = true;
        public bool Flash = true;
        public bool IncludeCursor = false;
        public bool WindowClientOnly = true;
        public bool FullAllMonitors = false; // old setting, read for migration only
        public string FullScreenTarget = "mouse"; // mouse | all | a monitor device name like \\.\DISPLAY1
        public bool RememberArea = true;
        public bool ShowOutline = true;

        // Recording
        public string HkRecord = "Ctrl+Shift+R";
        public string HkPause = "Ctrl+Shift+P"; // only taken while recording
        public string VideoNameTemplate = "clip-{n}";
        public int RecFps = 30;
        public string RecQuality = "medium";   // small | medium | high
        public int RecMaxHeight = 0;            // 0 = original size
        public bool RecPcSound = true;
        public bool RecMic = false;
        public bool RecCursor = true;
        public int RecCountdown = 3;
        public int RecMaxSeconds = 0;           // 0 = no limit

        // Look
        public int BorderPx = 0;
        public Color BorderColor = Color.FromArgb(60, 60, 60);
        public bool DropShadow = false;

        // Startup
        public bool ShowHomeOnStart = true;
        public bool StartWithWindows = false;
        public bool CloseToTray = false;
        public bool CheckUpdates = true;

        // State
        public Rectangle LastArea = Rectangle.Empty;
        public int Version = 2;
        public bool ShowNamePanel = true;
        public Rectangle PanelBounds = Rectangle.Empty;

        public Settings()
        {
            Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "ScreenSnapper");
        }

        public static string DataDir
        {
            get
            {
                string own = Environment.GetEnvironmentVariable("SCREENSNAPPER_DATA"); // for testing
                return !string.IsNullOrEmpty(own) ? own : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenSnapper");
            }
        }

        public static string FilePath { get { return Path.Combine(DataDir, "settings.ini"); } }

        public Settings Clone() { return (Settings)MemberwiseClone(); }

        static bool B(string v) { return v.Trim() == "1" || v.Trim().Equals("true", StringComparison.OrdinalIgnoreCase); }
        static int I(string v, int def) { int r; return int.TryParse(v.Trim(), out r) ? r : def; }

        public static Settings Load()
        {
            var s = new Settings();
            s.Version = 1; // files without a Version line come from the first test build
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0 || line.StartsWith("#")) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1);
                    switch (k)
                    {
                        case "Folder": if (v.Trim().Length > 0) s.Folder = v.Trim(); break;
                        case "NameTemplate": s.NameTemplate = v.Trim(); break;
                        case "Format": s.Format = v.Trim().ToLowerInvariant() == "jpg" ? "jpg" : "png"; break;
                        case "JpegQuality": s.JpegQuality = Math.Max(10, Math.Min(100, I(v, 90))); break;
                        case "OpenEditorAfterCapture": s.OpenEditorAfterCapture = B(v); break;
                        case "HkCapture": s.HkCapture = v.Trim(); break;
                        case "HkFull": s.HkFull = v.Trim(); break;
                        case "HkPick": s.HkPick = v.Trim(); break;
                        case "HkEdit": s.HkEdit = v.Trim(); break;
                        case "HkRecord": s.HkRecord = v.Trim(); break;
                        case "HkPause": s.HkPause = v.Trim(); break;
                        case "VideoNameTemplate": if (v.Trim().Length > 0) s.VideoNameTemplate = v.Trim(); break;
                        case "RecFps": s.RecFps = I(v, 30) == 60 ? 60 : 30; break;
                        case "RecQuality": var q = v.Trim(); s.RecQuality = q == "small" || q == "high" ? q : "medium"; break;
                        case "RecMaxHeight": s.RecMaxHeight = Math.Max(0, I(v, 0)); break;
                        case "RecPcSound": s.RecPcSound = B(v); break;
                        case "RecMic": s.RecMic = B(v); break;
                        case "RecCursor": s.RecCursor = B(v); break;
                        case "RecCountdown": s.RecCountdown = Math.Max(0, Math.Min(30, I(v, 3))); break;
                        case "RecMaxSeconds": s.RecMaxSeconds = Math.Max(0, I(v, 0)); break;
                        case "DelaySeconds": s.DelaySeconds = Math.Max(0, Math.Min(30, I(v, 0))); break;
                        case "CopyToClipboard": s.CopyToClipboard = B(v); break;
                        case "Sound": s.Sound = B(v); break;
                        case "Flash": s.Flash = B(v); break;
                        case "IncludeCursor": s.IncludeCursor = B(v); break;
                        case "WindowClientOnly": s.WindowClientOnly = B(v); break;
                        case "FullAllMonitors": s.FullAllMonitors = B(v); if (s.FullAllMonitors && s.FullScreenTarget == "mouse") s.FullScreenTarget = "all"; break;
                        case "FullScreenTarget": if (v.Trim().Length > 0) s.FullScreenTarget = v.Trim(); break;
                        case "RememberArea": s.RememberArea = B(v); break;
                        case "ShowOutline": s.ShowOutline = B(v); break;
                        case "BorderPx": s.BorderPx = Math.Max(0, Math.Min(50, I(v, 0))); break;
                        case "BorderColor": try { s.BorderColor = ColorTranslator.FromHtml(v.Trim()); } catch { } break;
                        case "DropShadow": s.DropShadow = B(v); break;
                        case "ShowHomeOnStart": s.ShowHomeOnStart = B(v); break;
                        case "StartWithWindows": s.StartWithWindows = B(v); break;
                        case "CloseToTray": s.CloseToTray = B(v); break;
                        case "CheckUpdates": s.CheckUpdates = B(v); break;
                        case "Version": s.Version = I(v, 1); break;
                        case "ShowNamePanel": s.ShowNamePanel = B(v); break;
                        case "PanelBounds":
                            var pb = v.Split(',');
                            if (pb.Length == 4) s.PanelBounds = new Rectangle(I(pb[0], 0), I(pb[1], 0), I(pb[2], 0), I(pb[3], 0));
                            break;
                        case "LastArea":
                            var p = v.Split(',');
                            if (p.Length == 4) s.LastArea = new Rectangle(I(p[0], 0), I(p[1], 0), I(p[2], 0), I(p[3], 0));
                            break;
                    }
                }
            }
            catch { }
            if (string.IsNullOrWhiteSpace(s.NameTemplate)) s.NameTemplate = "shot-{n}";
            var defaults = new Settings();
            if (s.Version < 2)
            {
                // First test build: reset hotkeys, file names and area to the normal defaults.
                s.HkCapture = defaults.HkCapture; s.HkFull = defaults.HkFull; s.HkPick = defaults.HkPick; s.HkEdit = defaults.HkEdit;
                s.NameTemplate = defaults.NameTemplate; s.LastArea = Rectangle.Empty; s.ShowHomeOnStart = true;
                s.Version = 2;
            }
            // Never keep screenshots in a temp folder: they would get cleaned away.
            try
            {
                string tmp = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + "\\";
                if (Path.GetFullPath(s.Folder).StartsWith(tmp, StringComparison.OrdinalIgnoreCase)) s.Folder = defaults.Folder;
            }
            catch { s.Folder = defaults.Folder; }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                var l = new List<string>();
                l.Add("# ScreenSnapper settings");
                l.Add("Version=" + Version);
                l.Add("Folder=" + Folder);
                l.Add("NameTemplate=" + NameTemplate);
                l.Add("Format=" + Format);
                l.Add("JpegQuality=" + JpegQuality);
                l.Add("OpenEditorAfterCapture=" + OpenEditorAfterCapture);
                l.Add("HkCapture=" + HkCapture);
                l.Add("HkFull=" + HkFull);
                l.Add("HkPick=" + HkPick);
                l.Add("HkEdit=" + HkEdit);
                l.Add("HkRecord=" + HkRecord);
                l.Add("HkPause=" + HkPause);
                l.Add("VideoNameTemplate=" + VideoNameTemplate);
                l.Add("RecFps=" + RecFps);
                l.Add("RecQuality=" + RecQuality);
                l.Add("RecMaxHeight=" + RecMaxHeight);
                l.Add("RecPcSound=" + RecPcSound);
                l.Add("RecMic=" + RecMic);
                l.Add("RecCursor=" + RecCursor);
                l.Add("RecCountdown=" + RecCountdown);
                l.Add("RecMaxSeconds=" + RecMaxSeconds);
                l.Add("DelaySeconds=" + DelaySeconds);
                l.Add("CopyToClipboard=" + CopyToClipboard);
                l.Add("Sound=" + Sound);
                l.Add("Flash=" + Flash);
                l.Add("IncludeCursor=" + IncludeCursor);
                l.Add("WindowClientOnly=" + WindowClientOnly);
                l.Add("FullScreenTarget=" + FullScreenTarget);
                l.Add("RememberArea=" + RememberArea);
                l.Add("ShowOutline=" + ShowOutline);
                l.Add("BorderPx=" + BorderPx);
                l.Add("BorderColor=" + ColorTranslator.ToHtml(BorderColor));
                l.Add("DropShadow=" + DropShadow);
                l.Add("ShowHomeOnStart=" + ShowHomeOnStart);
                l.Add("StartWithWindows=" + StartWithWindows);
                l.Add("CloseToTray=" + CloseToTray);
                l.Add("CheckUpdates=" + CheckUpdates);
                l.Add("ShowNamePanel=" + ShowNamePanel);
                l.Add("PanelBounds=" + PanelBounds.X + "," + PanelBounds.Y + "," + PanelBounds.Width + "," + PanelBounds.Height);
                l.Add("LastArea=" + LastArea.X + "," + LastArea.Y + "," + LastArea.Width + "," + LastArea.Height);
                File.WriteAllLines(FilePath, l.ToArray());
            }
            catch { }
        }
    }

    static class Hotkey
    {
        public static bool TryParse(string s, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            if (string.IsNullOrWhiteSpace(s) || s.Trim().Equals("None", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (var raw in s.Split('+'))
            {
                string p = raw.Trim();
                switch (p.ToLowerInvariant())
                {
                    case "ctrl": case "control": mods |= Native.MOD_CONTROL; continue;
                    case "alt": mods |= Native.MOD_ALT; continue;
                    case "shift": mods |= Native.MOD_SHIFT; continue;
                    case "win": mods |= Native.MOD_WIN; continue;
                    case "printscreen": case "prtsc": vk = (uint)Keys.PrintScreen; continue;
                    case "pageup": vk = (uint)Keys.PageUp; continue;
                    case "pagedown": vk = (uint)Keys.PageDown; continue;
                    case "enter": vk = (uint)Keys.Enter; continue;
                }
                if (p.Length == 1 && char.IsDigit(p[0])) p = "D" + p;
                try
                {
                    var k = (Keys)Enum.Parse(typeof(Keys), p, true);
                    vk = (uint)(k & Keys.KeyCode);
                }
                catch { return false; }
            }
            return vk != 0;
        }

        static bool IsModifierKey(Keys k)
        {
            return k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.LControlKey || k == Keys.RControlKey
                || k == Keys.LShiftKey || k == Keys.RShiftKey || k == Keys.LMenu || k == Keys.RMenu || k == Keys.LWin || k == Keys.RWin;
        }

        public static string KeyName(Keys k)
        {
            if (k >= Keys.D0 && k <= Keys.D9) return ((int)(k - Keys.D0)).ToString();
            if (k == Keys.PrintScreen) return "PrintScreen";
            if (k == Keys.PageUp) return "PageUp";
            if (k == Keys.PageDown) return "PageDown";
            if (k == Keys.Enter) return "Enter";
            if (k == Keys.CapsLock) return "CapsLock";
            return k.ToString();
        }

        /// <summary>Returns null while only modifiers are held.</summary>
        public static string Format(Keys keyData)
        {
            var parts = new List<string>();
            if ((keyData & Keys.Control) != 0) parts.Add("Ctrl");
            if ((keyData & Keys.Alt) != 0) parts.Add("Alt");
            if ((keyData & Keys.Shift) != 0) parts.Add("Shift");
            var key = keyData & Keys.KeyCode;
            if (IsModifierKey(key) || key == Keys.None) return null;
            parts.Add(KeyName(key));
            return string.Join("+", parts.ToArray());
        }

        public static string Display(string s)
        {
            return string.IsNullOrWhiteSpace(s) ? "None" : s.Replace("Oemtilde", "` ~ key");
        }
    }

    class HotkeyWindow : NativeWindow, IDisposable
    {
        public event Action<int> Pressed;
        readonly List<int> ids = new List<int>();

        public HotkeyWindow()
        {
            var cp = new CreateParams();
            cp.Parent = new IntPtr(-3); // HWND_MESSAGE
            CreateHandle(cp);
        }

        /// <summary>Returns false if the text is set but could not be registered.</summary>
        public bool Register(int id, string text)
        {
            uint mods, vk;
            if (!Hotkey.TryParse(text, out mods, out vk)) return string.IsNullOrWhiteSpace(text) || text.Trim().Equals("None", StringComparison.OrdinalIgnoreCase);
            if (Native.RegisterHotKey(Handle, id, mods | Native.MOD_NOREPEAT, vk)) { ids.Add(id); return true; }
            return false;
        }

        public void UnregisterAll()
        {
            foreach (var id in ids) Native.UnregisterHotKey(Handle, id);
            ids.Clear();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY && Pressed != null) Pressed(m.WParam.ToInt32());
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            UnregisterAll();
            DestroyHandle();
        }
    }
}
