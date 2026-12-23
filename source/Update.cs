using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// Help > Check for updates. This is the only code that uses the network, and only when the user asks for it.
public static class Updater
{
    const string Repo = "loudyowen027/LightNote", SetupName = "LightNote-Setup.exe";
    const string Api = "https://api.github.com/repos/" + Repo + "/releases/latest";
    const string Files = "https://github.com/" + Repo + "/releases/download/";
    const string Page = "https://github.com/" + Repo + "/releases/latest";
    const int MaxSize = 50 * 1024 * 1024;

    public class Release { public Version Version; public string Url, Sha256; }

    static bool busy;
    public static Version Current { get { return Three(Assembly.GetExecutingAssembly().GetName().Version); } }
    static Version Three(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

    // The installer can only update the copy it installed itself; any other copy gets the download page.
    static bool Installed
    {
        get
        {
            string here = Path.GetDirectoryName(Application.ExecutablePath);
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "LightNote");
            return string.Equals(here, dir, StringComparison.OrdinalIgnoreCase) && !File.Exists(Path.Combine(here, "portable.txt"));
        }
    }

    public static Release Parse(string json)
    {
        var o = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>; object v; Version n;
        if (o == null || !o.TryGetValue("tag_name", out v) || !Version.TryParse(Convert.ToString(v).TrimStart('v', 'V'), out n)) throw new InvalidDataException(Lang.T("GitHub sent an unexpected answer."));
        var r = new Release { Version = Three(n) };
        var assets = o.TryGetValue("assets", out v) ? v as IEnumerable : null;
        if (assets != null) foreach (object x in assets)
        {
            var a = x as Dictionary<string, object>; object name, url, digest;
            if (a == null || !a.TryGetValue("name", out name) || (name as string) != SetupName) continue;
            if (a.TryGetValue("browser_download_url", out url) && url is string && ((string)url).StartsWith(Files, StringComparison.Ordinal)) r.Url = (string)url;
            if (a.TryGetValue("digest", out digest) && digest is string && ((string)digest).StartsWith("sha256:", StringComparison.Ordinal)) r.Sha256 = ((string)digest).Substring(7);
        }
        return r;
    }

    static byte[] Get(string url)
    {
        var q = (HttpWebRequest)WebRequest.Create(url); q.UserAgent = "LightNote"; q.Timeout = q.ReadWriteTimeout = 20000;
        using (var a = q.GetResponse()) using (var s = a.GetResponseStream()) using (var m = new MemoryStream())
        {
            var b = new byte[65536]; int n;
            while ((n = s.Read(b, 0, b.Length)) > 0) { m.Write(b, 0, n); if (m.Length > MaxSize) throw new InvalidDataException(Lang.T("The download is too large.")); }
            return m.ToArray();
        }
    }

    public static Release Latest() { return Parse(Encoding.UTF8.GetString(Get(Api))); }

    public static bool Matches(byte[] data, string sha256)
    {
        using (var h = new SHA256Cng()) return string.Equals(BitConverter.ToString(h.ComputeHash(data)).Replace("-", ""), sha256, StringComparison.OrdinalIgnoreCase);
    }

    // Returns the path of the verified installer.
    public static string Download(Release r)
    {
        if (r.Url == null || r.Sha256 == null) throw new InvalidDataException(Lang.T("This release has no installer that can be verified."));
        byte[] b = Get(r.Url);
        if (!Matches(b, r.Sha256)) throw new InvalidDataException(Lang.T("The download is damaged (SHA-256 does not match)."));
        if (Antivirus.Scan(b, SetupName) == ScanResult.Malware) throw new InvalidDataException(Lang.T("Your antivirus blocked the download."));
        foreach (string old in Directory.GetDirectories(Path.GetTempPath(), "LightNote-update-*")) try { Directory.Delete(old, true); } catch (Exception) { }
        string dir = Path.Combine(Path.GetTempPath(), "LightNote-update-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        string f = Path.Combine(dir, SetupName); File.WriteAllBytes(f, b); return f;
    }

    // Runs the work in the background and continues on the window thread.
    static void Run<T>(Workspace ws, Func<T> work, Action<T> then)
    {
        var ui = SynchronizationContext.Current; busy = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            T result = default(T); Exception error = null;
            try { result = work(); } catch (Exception e) { error = e; }
            ui.Post(delegate
            {
                busy = false; if (ws.Front == null) return; // closed in the meantime
                if (error == null) try { then(result); } catch (Exception e) { error = e; }
                if (error != null) { ws.Notify(""); Show(ws, Lang.T("The update failed: ") + error.Message, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }, null);
        });
    }
    static DialogResult Show(Workspace ws, string text, MessageBoxButtons b, MessageBoxIcon i) { return MessageBox.Show(ws.Front, text, "LightNote", b, i); }

    public static void Check(Workspace ws)
    {
        if (busy) return;
        ws.Notify(Lang.T("Checking for updates..."));
        Run<Release>(ws, Latest, delegate(Release r)
        {
            ws.Notify("");
            if (r.Version <= Current) { Show(ws, Lang.T("You have the latest version: ") + Current, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            string found = Lang.T("A new version is available: ") + r.Version + Lang.T("\nYou have: ") + Current + "\n\n";
            if (!Installed)
            {
                if (Show(ws, found + Lang.T("Open the download page?"), MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes) using (Process.Start(Page)) { }
                return;
            }
            if (Show(ws, found + Lang.T("Update now? LightNote will restart and your tabs will come back, including unsaved ones."), MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
            ws.Notify(Lang.T("Downloading the update..."));
            Run<string>(ws, delegate { return Download(r); }, delegate(string setup) { Install(ws, setup); });
        });
    }

    static void Install(Workspace ws, string setup)
    {
        // Never pull the app away from under an open dialog, or without a stored session.
        foreach (var w in ws.Windows) if (!w.CanFocus) throw new InvalidOperationException(Lang.T("Close the open dialog first, then check for updates again."));
        if (!ws.BackupNow()) throw new IOException(ws.LastError);
        using (Process.Start(new ProcessStartInfo(setup, "/update") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(setup) })) { }
        ws.Exit();
    }
}
