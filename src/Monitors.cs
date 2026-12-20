using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ScreenSnapper
{
    /// <summary>Names monitors like Windows' Display settings and resolves the full-screen target.</summary>
    static class Monitors
    {
        public const string Mouse = "mouse", All = "all";

        public static int Number(Screen s)
        {
            var m = Regex.Match(s.DeviceName ?? "", @"(\d+)\s*$");
            int n;
            return m.Success && int.TryParse(m.Groups[1].Value, out n) ? n : 0;
        }

        static string Where(Screen s)
        {
            if (s.Primary) return "main monitor";
            var p = Screen.PrimaryScreen.Bounds;
            var b = s.Bounds;
            int dx = (b.X + b.Width / 2) - (p.X + p.Width / 2), dy = (b.Y + b.Height / 2) - (p.Y + p.Height / 2);
            if (Math.Abs(dy) >= Math.Abs(dx)) return dy < 0 ? "above the main monitor" : "below the main monitor";
            return dx < 0 ? "left of the main monitor" : "right of the main monitor";
        }

        public static string Label(Screen s)
        {
            return "Monitor " + Number(s) + "  –  " + s.Bounds.Width + " × " + s.Bounds.Height + ", " + Where(s);
        }

        /// <summary>(value, label) pairs for menus and drop-downs.</summary>
        public static List<KeyValuePair<string, string>> Choices()
        {
            var l = new List<KeyValuePair<string, string>>();
            l.Add(new KeyValuePair<string, string>(Mouse, "The monitor the mouse is on"));
            foreach (var s in Screen.AllScreens.OrderBy(x => Number(x)))
                l.Add(new KeyValuePair<string, string>(s.DeviceName, Label(s)));
            var v = SystemInformation.VirtualScreen;
            if (Screen.AllScreens.Length > 1)
                l.Add(new KeyValuePair<string, string>(All, "All monitors together  –  " + v.Width + " × " + v.Height));
            return l;
        }

        public static string Describe(string target)
        {
            foreach (var c in Choices()) if (c.Key == target) return c.Value;
            return "The monitor the mouse is on";
        }

        public static Rectangle Resolve(string target)
        {
            if (target == All) return SystemInformation.VirtualScreen;
            if (target != Mouse)
                foreach (var s in Screen.AllScreens)
                    if (string.Equals(s.DeviceName, target, StringComparison.OrdinalIgnoreCase)) return s.Bounds;
            return Screen.FromPoint(Cursor.Position).Bounds;
        }
    }
}
