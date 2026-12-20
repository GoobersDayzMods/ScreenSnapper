using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ScreenSnapper
{
    class UpdateInfo
    {
        public Version Version;
        public string Tag, Notes, DownloadUrl, PageUrl;
        public long Size;
    }

    /// <summary>Checks GitHub Releases for a newer ScreenSnapper.exe and swaps it in.</summary>
    static class Updater
    {
        public const string Repo = "michaelodincov77/ScreenSnapper";
        public static string ReleasesPage { get { return "https://github.com/" + Repo + "/releases"; } }

        public static Version Current { get { return new Version(Installer.Version); } }

        static Version ParseTag(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            string t = tag.Trim().TrimStart('v', 'V');
            int dash = t.IndexOfAny(new[] { '-', '+', ' ' });
            if (dash > 0) t = t.Substring(0, dash);
            Version v;
            return Version.TryParse(t, out v) ? v : null;
        }

        /// <summary>Returns the latest release, or throws. Runs on any thread.</summary>
        public static UpdateInfo FetchLatest()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repo + "/releases/latest");
            req.UserAgent = "ScreenSnapper-Updater";
            req.Accept = "application/vnd.github+json";
            req.Timeout = 15000;
            string json;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream()))
                json = sr.ReadToEnd();
            var root = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
            var info = new UpdateInfo();
            info.Tag = root.ContainsKey("tag_name") ? (string)root["tag_name"] : null;
            info.Version = ParseTag(info.Tag);
            info.Notes = root.ContainsKey("body") ? root["body"] as string : null;
            info.PageUrl = root.ContainsKey("html_url") ? root["html_url"] as string : ReleasesPage;
            object assetsObj;
            if (root.TryGetValue("assets", out assetsObj) && assetsObj is object[])
                foreach (Dictionary<string, object> a in (object[])assetsObj)
                {
                    string name = a.ContainsKey("name") ? a["name"] as string : "";
                    if (name != null && name.Equals("ScreenSnapper.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        info.DownloadUrl = a["browser_download_url"] as string;
                        info.Size = Convert.ToInt64(a["size"]);
                    }
                }
            return info;
        }

        public static bool IsNewer(UpdateInfo u) { return u != null && u.Version != null && u.Version > Current && u.DownloadUrl != null; }

        /// <summary>Background check; calls back on the UI thread with the newer release (or nothing).</summary>
        public static void CheckQuietly(Control sync, Action<UpdateInfo> onNewer)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var u = FetchLatest();
                    Log.Write("Update check: latest " + u.Tag + ", running " + Installer.Version);
                    if (IsNewer(u)) sync.BeginInvoke(new Action(delegate { onNewer(u); }));
                }
                catch (Exception ex) { Log.Write("Update check failed: " + ex.Message); }
            });
        }

        /// <summary>"Check for updates" menu item.</summary>
        public static void CheckInteractive(IWin32Window owner, Action quitApp)
        {
            UpdateInfo u;
            try
            {
                Cursor.Current = Cursors.WaitCursor;
                u = FetchLatest();
            }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                string msg = r != null && r.StatusCode == HttpStatusCode.NotFound
                    ? "No release has been published yet."
                    : "Could not reach GitHub: " + ex.Message;
                MessageBox.Show(owner, msg, "Check for updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "Update check failed: " + ex.Message, "Check for updates", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            finally { Cursor.Current = Cursors.Default; }

            if (!IsNewer(u))
            {
                MessageBox.Show(owner, "You have the latest version (" + Installer.Version + ").", "Check for updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Offer(owner, u, quitApp);
        }

        public static void Offer(IWin32Window owner, UpdateInfo u, Action quitApp)
        {
            string notes = string.IsNullOrWhiteSpace(u.Notes) ? "" : "\r\n\r\nWhat's new:\r\n" + Trim(u.Notes, 900);
            var r = MessageBox.Show(owner, "Screen Snapper " + u.Version + " is available (you have " + Installer.Version + ")." + notes + "\r\n\r\nUpdate now? Screen Snapper restarts by itself.",
                "Update available", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (r != DialogResult.Yes) return;
            try
            {
                Cursor.Current = Cursors.WaitCursor;
                Apply(u);
                quitApp();
            }
            catch (Exception ex)
            {
                Cursor.Current = Cursors.Default;
                if (MessageBox.Show(owner, "The update could not be installed automatically:\r\n" + ex.Message + "\r\n\r\nOpen the download page instead?", "Update",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes) App.ShellOpen(u.PageUrl ?? ReleasesPage);
            }
        }

        static string Trim(string s, int max) { s = s.Trim(); return s.Length > max ? s.Substring(0, max) + "…" : s; }

        /// <summary>Download, swap the exe (a running exe can be renamed), start the new one.</summary>
        static void Apply(UpdateInfo u)
        {
            string exe = Application.ExecutablePath;
            string dir = Path.GetDirectoryName(exe);
            string tmp = Path.Combine(dir, "ScreenSnapper.new.exe");
            string old = Path.Combine(dir, "ScreenSnapper.old.exe");

            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            using (var wc = new WebClient())
            {
                wc.Headers.Add("User-Agent", "ScreenSnapper-Updater");
                wc.DownloadFile(u.DownloadUrl, tmp);
            }
            var fi = new FileInfo(tmp);
            if (fi.Length < 20000 || (u.Size > 0 && fi.Length != u.Size)) { File.Delete(tmp); throw new IOException("Download was incomplete."); }

            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);
            try { File.Move(tmp, exe); }
            catch { File.Move(old, exe); throw; }
            Log.Write("Updated to " + u.Tag);
            Process.Start(exe, "--after-install");
        }

        /// <summary>Called at startup: remove the previous exe left by an update.</summary>
        public static void CleanupOld()
        {
            try
            {
                string old = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "ScreenSnapper.old.exe");
                for (int i = 0; i < 10 && File.Exists(old); i++)
                {
                    try { File.Delete(old); } catch { Thread.Sleep(300); }
                }
            }
            catch { }
        }
    }
}
