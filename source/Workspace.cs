using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public class Doc
{
    public string Id = Guid.NewGuid().ToString("N");
    public readonly Editor Ed = new Editor();
    public MainForm Owner;
    public string AutoTitle = "";
    string file;
    public string FilePath { get { return file; } set { file = value; Ed.Ext = value == null ? "" : Path.GetExtension(value).ToLowerInvariant(); } }
    public Encoding Enc = new UTF8Encoding(false);
    public string Eol = "\r\n";
    public long Stamp;          // last write time of the file as we know it
    public bool NeedsBackup;
    public string Title { get { return FilePath != null ? Path.GetFileName(FilePath) : AutoTitle.Length > 0 ? AutoTitle : "Untitled"; } }

    public void UpdateAutoTitle()
    {
        var b = new StringBuilder();
        foreach (char c in Ed.Text)
        {
            if (c == '\n' || c == '\r' || c == '\a') { if (b.ToString().Trim().Length > 0) break; b.Length = 0; continue; }
            if (!char.IsControl(c) && !(c >= '\uFFF9' && c <= '\uFFFC')) b.Append(c);
            if (b.Length >= 40) break;
        }
        AutoTitle = b.ToString().Trim();
    }
}

// Everything shared by the windows: settings, Memory, and the session that brings all tabs back.
public class Workspace
{
    public readonly List<MainForm> Windows = new List<MainForm>();
    public MainForm Front;
    public event Action AllClosed;
    public Theme Theme = Theme.All[1]; public Font EdFont; public bool Wrap = true, AutoCalc = true;
    public readonly MemoryStore Memory;
    public bool Restoring, Exiting;

    readonly string cfg, sessionDir, index, oldDir;
    readonly System.Windows.Forms.Timer backup = new System.Windows.Forms.Timer { Interval = 1500 };
    readonly System.Windows.Forms.Timer clip = new System.Windows.Forms.Timer { Interval = 30000 };
    readonly Stopwatch dirtySince = new Stopwatch();
    string secret;

    public Workspace(string dir)
    {
        cfg = Path.Combine(dir, "settings.txt"); oldDir = Path.Combine(dir, "session");
        // Version 2 of the app cannot read encrypted backups, so it must never see them: separate folder.
        sessionDir = Path.Combine(dir, "session2"); index = Path.Combine(sessionDir, "tabs.txt");
        LoadCfg();
        Memory = new MemoryStore(Path.Combine(dir, "memory.dat"));
        backup.Tick += delegate { BackupNow(); };
        clip.Tick += delegate { ClearSecret(); };
    }

    public static byte[] Encrypt(byte[] b) { return Vault.Encrypt(b); }
    public static byte[] Decrypt(byte[] b) { return Vault.Decrypt(b); }

    // Writes a temp file first so a crash cannot destroy the existing content.
    public static void AtomicWrite(string target, byte[] data)
    {
        string tmp = target + ".tmp-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        try
        {
            File.WriteAllBytes(tmp, data);
            if (!File.Exists(target)) File.Move(tmp, target);
            else try { File.Replace(tmp, target, null); }
                catch (IOException) { File.Copy(tmp, target, true); }
                catch (PlatformNotSupportedException) { File.Copy(tmp, target, true); }
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    public IEnumerable<Doc> Docs { get { foreach (var w in Windows) foreach (Doc d in w.Docs) yield return d; } }
    public void Notify(string s) { foreach (var w in Windows) w.Say(s); }

    // ---- settings ----
    void LoadCfg()
    {
        string name = "Consolas"; float size = 11.5f; Lang.Load(cfg);
        try
        {
            string[] l = File.ReadAllLines(cfg);
            Theme = Theme.Find(l[0]); Wrap = l[1] == "1"; name = l[2];
            float s; if (float.TryParse(l[3], NumberStyles.Float, CultureInfo.InvariantCulture, out s) && s >= 5 && s <= 100) size = s;
            if (l.Length > 4) AutoCalc = l[4] == "1";
        }
        catch (Exception) { }
        EdFont = new Font(name, size);
    }
    public void SettingsChanged()
    {
        foreach (var w in Windows) w.ApplySettings();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cfg));
            File.WriteAllLines(cfg, new[] { Theme.Name, Wrap ? "1" : "0", EdFont.Name, EdFont.SizeInPoints.ToString(CultureInfo.InvariantCulture), AutoCalc ? "1" : "0", Lang.Name });
        }
        catch (Exception e) { Notify(Lang.T("Settings could not be saved: ") + e.Message); }
    }

    // Portable version only.
    public void ChangePassword(IWin32Window owner)
    {
        try
        {
            if (!Vault.Change(owner)) return;
            foreach (Doc d in Docs) d.NeedsBackup = true; // in case nothing was encrypted before
            Memory.Save(); if (BackupNow()) Notify(Lang.T("The portable password has been changed."));
        }
        catch (Exception e) { Notify(Lang.T("Could not change the password: ") + e.Message); }
    }

    // ---- windows ----
    public MainForm NewWindow()
    {
        var w = new MainForm(this); Windows.Add(w); if (Front == null) Front = w;
        w.Activated += delegate { Front = w; };
        w.FormClosed += delegate
        {
            Windows.Remove(w); if (Front == w) Front = Windows.Count > 0 ? Windows[0] : null;
            if (Windows.Count > 0) { if (!Exiting) Touch(); return; }
            backup.Stop(); ClearSecret(); if (AllClosed != null) AllClosed();
        };
        return w;
    }
    public MainForm WindowAt(Point p)
    {
        IntPtr h = Native.GetAncestor(Native.WindowFromPoint(p), 2);
        return Windows.Find(delegate(MainForm w) { return w.IsHandleCreated && w.Handle == h; });
    }
    public void Move(Doc d, MainForm to, int at)
    {
        MainForm from = d.Owner; if (from == to) return;
        from.Detach(d); to.Adopt(d, at); to.ShowDoc(d);
        if (from.Docs.Count == 0) from.Close(); else from.EnsureCurrent();
        to.Activate(); Touch();
    }
    public MainForm MoveToNewWindow(Doc d, Point? at)
    {
        MainForm w = NewWindow(); w.Size = d.Owner.WindowState == FormWindowState.Normal ? d.Owner.Size : d.Owner.RestoreBounds.Size;
        Point p = at ?? new Point(d.Owner.Left + 40, d.Owner.Top + 40);
        w.StartPosition = FormStartPosition.Manual; w.Location = p;
        w.Show(); w.ApplySettings(); Move(d, w, 0);
        return w;
    }
    public void Exit()
    {
        if (!BackupNow()) { if (Front != null) Front.Close(); return; }
        Exiting = true;
        foreach (var w in Windows.ToArray()) w.Close();
    }

    // ---- secrets on the clipboard ----
    public void CopyMemory(MemoryItem i)
    {
        string t = i.Text.Replace("\n", "\r\n"); var d = new DataObject(); d.SetText(t);
        if (i.Secret) // keep it out of Win+V history, cloud clipboard and clipboard managers
            foreach (string f in new[] { "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" }) d.SetData(f, new MemoryStream(new byte[4]));
        Clipboard.SetDataObject(d, true, 5, 50);
        clip.Stop(); secret = null; if (i.Secret) { secret = t; clip.Start(); }
    }
    void ClearSecret()
    {
        clip.Stop(); if (secret == null) return;
        try { if (Clipboard.GetText() == secret) Clipboard.Clear(); } catch (System.Runtime.InteropServices.ExternalException) { }
        secret = null;
    }

    // ---- session ----
    string BackupPath(Doc d) { return Path.Combine(sessionDir, d.Id + ".rtf"); }

    public void Touch()
    {
        if (Restoring || Exiting) return;
        if (!dirtySince.IsRunning) dirtySince.Restart();
        // Wait for a typing pause, but not longer than 15 seconds.
        if (!backup.Enabled || dirtySince.ElapsedMilliseconds < 15000) { backup.Stop(); backup.Start(); }
    }

    public string LastError = "";
    public bool BackupNow()
    {
        backup.Stop(); dirtySince.Reset();
        var sw = Stopwatch.StartNew();
        try { SaveSession(); }
        catch (Exception e) { LastError = Lang.T("Session backup failed: ") + e.Message; Notify(LastError); dirtySince.Start(); backup.Interval = 10000; backup.Start(); return false; }
        // Large notes are backed up less often so typing stays smooth.
        backup.Interval = (int)Math.Max(1500, Math.Min(60000, sw.ElapsedMilliseconds * 20));
        foreach (var w in Windows) w.UpdateTitle();
        return true;
    }

    void SaveSession()
    {
        Directory.CreateDirectory(sessionDir);
        foreach (Doc d in Docs)
        {
            if (!d.NeedsBackup) continue;
            if (d.FilePath == null) d.UpdateAutoTitle();
            if (d.Ed.Modified || d.FilePath == null || d.Ed.TextLength < 5000000)
                AtomicWrite(BackupPath(d), Encrypt(Encoding.ASCII.GetBytes(SafeRtf.Parse(d.Ed.Rtf).ToRtf(EdFont.Name, EdFont.SizeInPoints, Color.Black))));
            d.NeedsBackup = false;
        }
        WriteIndex();
    }
    public void Forget(Doc d)
    {
        // Index first: a crash in between must never leave it pointing at a deleted backup.
        try { WriteIndex(); File.Delete(BackupPath(d)); }
        catch (Exception e) { Notify(Lang.T("Could not update the session: ") + e.Message); }
    }

    static string N(long v) { return v.ToString(CultureInfo.InvariantCulture); }
    void WriteIndex()
    {
        Directory.CreateDirectory(sessionDir);
        var sb = new StringBuilder("LightNote-session-2\n");
        foreach (var w in Windows)
        {
            Rectangle b = w.WindowState == FormWindowState.Normal ? w.Bounds : w.RestoreBounds;
            sb.Append(string.Join("\t", new[] { "W", N(b.X), N(b.Y), N(b.Width), N(b.Height), w.WindowState == FormWindowState.Maximized ? "1" : "0" })).Append('\n');
            foreach (Doc d in w.Docs)
                sb.Append(string.Join("\t", new[] { "D", d.Ed.LangMode, d.Id, d == w.Current ? "1" : "0", d.Ed.Modified ? "1" : "0", N(d.Stamp),
                    N(d.Enc.CodePage), d.Enc.GetPreamble().Length > 0 ? "1" : "0", d.Eol == "\n" ? "1" : "0", N(d.Ed.SelectionStart), d.FilePath ?? "" })).Append('\n');
        }
        AtomicWrite(index, new UTF8Encoding(false).GetBytes(sb.ToString()));
    }

    static string ReadBackup(string f, out bool plain)
    {
        byte[] b = File.ReadAllBytes(f);
        plain = b.Length > 4 && b[0] == '{' && b[1] == '\\' && b[2] == 'r' && b[3] == 't'; // written by version 1
        return Encoding.ASCII.GetString(plain ? b : Decrypt(b));
    }

    void Load(string dir, ref MainForm w, ref Doc active, ref string note)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                bool ok = false;
                try
                {
                    string[] lines = File.ReadAllLines(Path.Combine(dir, "tabs.txt"), Encoding.UTF8);
                    bool v1 = lines.Length > 0 && lines[0] == "LightNote-session-1";
                    ok = v1 || lines.Length > 0 && lines[0] == "LightNote-session-2";
                    for (int i = 1; ok && i < lines.Length; i++)
                    {
                        string[] v = (v1 ? "D\t\t" + lines[i] : lines[i]).Split('\t'); Guid g; int x, y, cx, cy;
                        if (v[0] == "W" && v.Length == 6 && int.TryParse(v[1], out x) && int.TryParse(v[2], out y) && int.TryParse(v[3], out cx) && int.TryParse(v[4], out cy))
                        {
                            Finish(w, active); active = null;
                            w = NewWindow(); w.Place(new Rectangle(x, y, cx, cy), v[5] == "1");
                            continue;
                        }
                        if (v[0] != "D" || v.Length != 11 || !Guid.TryParseExact(v[2], "N", out g)) { ok = false; break; }
                        if (w == null) w = NewWindow();
                        try { Doc d = RestoreTab(dir, w, v, ref note); if (d != null && v[3] == "1") active = d; }
                        catch (Exception e) { note = Lang.T("One tab could not be restored: ") + e.Message + Lang.T(" (its backup is still in ") + dir + ")"; }
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (!ok) // index lost or damaged: recover from the backups themselves
                    foreach (string f in Directory.GetFiles(dir, "*.rtf"))
                    {
                        string id = Path.GetFileNameWithoutExtension(f); Guid g; bool have = false, plain;
                        foreach (Doc x in Docs) if (x.Id == id) have = true;
                        if (have || !Guid.TryParseExact(id, "N", out g)) continue;
                        try
                        {
                            string raw = ReadBackup(f, out plain);
                            if (w == null) w = NewWindow();
                            Doc d = w.AddDoc(); d.Id = id; MainForm.LoadInto(d, SafeRtf.Parse(raw)); d.UpdateAutoTitle(); d.Ed.Modified = true; d.NeedsBackup = true;
                            note = Lang.T("The tab list was damaged; contents were restored from backups.");
                        }
                        catch (Exception e) { note = Lang.T("A backup could not be read: ") + e.Message; }
                    }
            }
        }
        catch (Exception e) { note = Lang.T("The session could not be restored: ") + e.Message; }
    }

    public void Start()
    {
        Restoring = true; string note = Memory.Problem; MainForm w = null; Doc active = null;
        Load(sessionDir, ref w, ref active, ref note);
        // Tabs left by the previous version (also if it was used again later) are taken over.
        var before = new HashSet<Doc>(Docs); var moved = new List<string>();
        Load(oldDir, ref w, ref active, ref note);
        foreach (Doc d in Docs) if (!before.Contains(d)) { d.NeedsBackup = true; moved.Add(d.Id); }
        Finish(w, active);
        foreach (var x in Windows.ToArray()) if (x.Docs.Count == 0 && Windows.Count > 1) { Windows.Remove(x); x.Dispose(); }
        if (Windows.Count == 0) NewWindow();
        if (Windows[0].Docs.Count == 0) Windows[0].ShowDoc(Windows[0].AddDoc());
        Front = Windows[0];
        foreach (var x in Windows) x.ApplySettings();
        foreach (var x in Windows.ToArray()) x.Show();
        Restoring = false;
        if (moved.Count > 0 && BackupNow()) // only remove the old copies once the new ones are written
            try { File.Delete(Path.Combine(oldDir, "tabs.txt")); foreach (string id in moved) File.Delete(Path.Combine(oldDir, id + ".rtf")); }
            catch (Exception e) { note = Lang.T("The old session could not be deleted: ") + e.Message; }
        foreach (Doc d in Docs) if (d.NeedsBackup) { Touch(); break; }
        if (note != null) Notify(note);
    }
    static void Finish(MainForm w, Doc active) { if (w != null && w.Docs.Count > 0) w.ShowDoc(active ?? w.Docs[0]); }

    Doc RestoreTab(string dir, MainForm w, string[] v, ref string note)
    {
        bool modified = v[4] == "1", plain = false; string file = v[10].Length > 0 ? v[10] : null; Doc d = null;
        string bak = Path.Combine(dir, v[2] + ".rtf");
        if (!modified && file != null && File.Exists(file))
        {
            string msg; bool malware;
            d = w.ReadFile(file, null, out msg, out malware);
            if (malware) { note = msg; return null; }
            if (d != null) d.NeedsBackup = true;
        }
        if (d == null)
        {
            // Unsaved work, or the file is currently unreachable (e.g. Google Drive not mounted yet).
            SafeRtf r = File.Exists(bak) ? SafeRtf.Parse(ReadBackup(bak, out plain)) : null;
            if (r == null && (modified || file != null)) { note = Lang.T("Could not be restored: ") + (file ?? "Untitled"); return null; }
            d = w.AddDoc(); MainForm.LoadInto(d, r ?? new SafeRtf());
            d.FilePath = file; d.Stamp = long.Parse(v[5], CultureInfo.InvariantCulture); d.Eol = v[8] == "1" ? "\n" : "\r\n";
            int cp = int.Parse(v[6], CultureInfo.InvariantCulture);
            d.Enc = cp == 65001 ? new UTF8Encoding(v[7] == "1") : Encoding.GetEncoding(cp);
            d.UpdateAutoTitle();
            d.Ed.Modified = modified || file != null;
            d.NeedsBackup = plain; // rewrite old unencrypted backups
            if (file != null && !File.Exists(file)) note = Lang.T("Original file not found, contents taken from the backup: ") + file;
        }
        d.Id = v[2]; d.Ed.LangMode = v[1];
        int sel; if (int.TryParse(v[9], out sel) && sel >= 0 && sel <= d.Ed.TextLength) { d.Ed.Select(sel, 0); d.Ed.ScrollToCaret(); }
        return d;
    }

    // ---- single instance: a second launch hands its files to this process ----
    public void TakeRequests(string dir)
    {
        MainForm w = Front; if (w == null) return;
        if (w.WindowState == FormWindowState.Minimized) w.WindowState = FormWindowState.Normal;
        w.Activate();
        if (!Directory.Exists(dir)) return;
        foreach (string r in Directory.GetFiles(dir, "*.open"))
        {
            string f = null;
            try { f = File.ReadAllText(r); File.Delete(r); } catch (IOException) { continue; }
            w.OpenFile(f);
        }
    }
}

static class Program
{
    // Usage: LightNote.exe [--data folder] [file...]
    [STAThread]
    static void Main(string[] a)
    {
        try { Native.SetDefaultDllDirectories(0x800); } catch (Exception) { } // load DLLs from System32 only
        string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LightNote");
        var files = new List<string>(a);
        // The portable version is the same program with portable.txt next to it; it keeps its data there too.
        string here = Path.GetDirectoryName(Application.ExecutablePath); bool portable = false;
        if (files.Count >= 2 && files[0] == "--data") { data = Path.GetFullPath(files[1]); files.RemoveRange(0, 2); }
        else if (File.Exists(Path.Combine(here, "portable.txt"))) { data = Path.Combine(here, "Data"); portable = true; }

        string inbox = Path.Combine(data, "inbox"), key = "";
        foreach (char c in data.ToLowerInvariant()) key += char.IsLetterOrDigit(c) ? c : '_';
        if (key.Length > 180) key = key.Substring(key.Length - 180);
        if (files.Count > 0)
        {
            Directory.CreateDirectory(inbox);
            foreach (string f in files) File.WriteAllText(Path.Combine(inbox, Guid.NewGuid().ToString("N") + ".open"), Path.GetFullPath(f));
        }
        bool first;
        using (var mutex = new Mutex(true, "Local\\LightNote-" + key, out first))
        using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\LightNoteWake-" + key))
        {
            if (!first) { Native.AllowSetForegroundWindow(-1); wake.Set(); return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (portable)
                try { Directory.CreateDirectory(data); Lang.Load(Path.Combine(data, "settings.txt")); if (!Vault.Start(data)) return; }
                catch (Exception e) { MessageBox.Show(Lang.T("LightNote Portable cannot use this folder:\n") + data + "\n\n" + e.Message, "LightNote", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            var ws = new Workspace(data); var ctx = new ApplicationContext();
            ws.AllClosed += ctx.ExitThread;
            ws.Start(); ws.TakeRequests(inbox);
            var ui = SynchronizationContext.Current;
            var reg = ThreadPool.RegisterWaitForSingleObject(wake, delegate { ui.Post(delegate { ws.TakeRequests(inbox); }, null); }, null, -1, false);
            Application.Run(ctx);
            reg.Unregister(null);
            GC.KeepAlive(mutex);
        }
    }
}
