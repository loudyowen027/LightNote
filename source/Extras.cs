using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

// Version 1.4: checklists, links, smaller images, printing, search in all tabs, tab names and version history.

public static class Pictures
{
    // The original JPEG without camera data (EXIF can contain the location), or null when it should be converted instead.
    public static byte[] CleanJpeg(byte[] b, Image im)
    {
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8 || (int)im.PixelFormat == 8207) return null; // 8207 = CMYK
        var o = new MemoryStream(b.Length); o.Write(b, 0, 2); int i = 2;
        while (i + 4 <= b.Length)
        {
            if (b[i] != 0xFF) return null;
            int k = b[i + 1]; if (k == 0xFF) { i++; continue; }
            if (k == 0xDA) { o.Write(b, i, b.Length - i); return o.ToArray(); } // image data starts here
            int n = 2 + (b[i + 2] << 8 | b[i + 3]); if (n < 4 || i + n > b.Length) return null;
            if (k != 0xE1 && k != 0xED && k != 0xFE) o.Write(b, i, n); // EXIF/XMP, IPTC, comment
            i += n;
        }
        return null;
    }

    static byte[] Unhex(string s, int a, int z)
    {
        var o = new byte[(z - a) / 2]; int n = 0, hi = -1;
        for (; a < z; a++)
        {
            char c = s[a]; int v = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1; if (v < 0) continue;
            if (hi < 0) hi = v; else { o[n++] = (byte)(hi << 4 | v); hi = -1; }
        }
        Array.Resize(ref o, n); return o;
    }
    static byte[] Resize(byte[] data, bool png, int w, int h)
    {
        using (var ms = new MemoryStream(data)) using (var im = Image.FromStream(ms)) using (var b = new Bitmap(w, h, png ? PixelFormat.Format32bppArgb : PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(b)) using (var a = new ImageAttributes())
            {
                a.SetWrapMode(WrapMode.TileFlipXY); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(im, new Rectangle(0, 0, w, h), 0, 0, im.Width, im.Height, GraphicsUnit.Pixel, a);
            }
            var o = new MemoryStream();
            if (png) b.Save(o, ImageFormat.Png);
            else using (var p = new EncoderParameters(1)) { p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L); b.Save(o, Array.Find(ImageCodecInfo.GetImageEncoders(), delegate(ImageCodecInfo c) { return c.FormatID == ImageFormat.Jpeg.Guid; }), p); }
            return o.ToArray();
        }
    }
    static readonly Regex Head = new Regex(@"^\{\\pict\\(png|jpeg)blip\\picw(\d+)\\pich(\d+)\\picwgoal(\d+)\\pichgoal(\d+)$");
    // Reduces every picture in a clean RTF body to the size it is displayed at. Works on the output of SafeRtf only.
    public static string Shrink(string body, double dpi, out int count, out long saved)
    {
        count = 0; saved = 0; var o = new StringBuilder(); int p = 0;
        for (;;)
        {
            int a = body.IndexOf("{\\pict", p, StringComparison.Ordinal); if (a < 0) break;
            int nl = body.IndexOf('\r', a), z = body.IndexOf('}', a); if (nl < 0 || z < nl) break;
            o.Append(body, p, a - p); p = z + 1; string neu = null; Match m = Head.Match(body.Substring(a, nl - a));
            if (m.Success)
            {
                bool png = m.Groups[1].Value == "png"; Func<int, int> v = delegate(int i) { return int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture); };
                int w = Math.Max(1, (int)Math.Ceiling(v(4) * dpi / 1440)), h = Math.Max(1, (int)Math.Ceiling(v(5) * dpi / 1440));
                if (v(2) > w * 1.15 && v(3) > h)
                {
                    byte[] old = Unhex(body, nl, z), small = Resize(old, png, w, h);
                    if (small.Length < old.Length * 0.9) { neu = SafeRtf.Picture(small, png, w, h, v(4), v(5)); count++; saved += old.Length - small.Length; }
                }
            }
            if (neu != null) o.Append(neu); else o.Append(body, a, p - a);
        }
        return count == 0 ? body : o.Append(body, p, body.Length - p).ToString();
    }
}

public partial class Editor
{
    public const char Todo = '\u2610', Done = '\u2611';
    public string RawText { get { return RawCached(); } }

    // ---- checklist: the boxes are ordinary characters, so they survive in .txt files too ----
    static bool IsBox(string t, int i) { return i >= 0 && i < t.Length && (t[i] == Todo || t[i] == Done); }
    static int LineStart(string t, int p) { p = Math.Min(p, t.Length); while (p > 0 && !Break(t[p - 1])) p--; return p; }
    bool Near(int i, Point p) // the nearest character can be far away from the mouse
    {
        Point a = GetPositionFromCharIndex(i), b = GetPositionFromCharIndex(i + 1); int h = (int)(Font.Height * zoom * 1.4);
        return p.Y >= a.Y && p.Y <= a.Y + h && p.X >= a.X - 2 && p.X <= (b.Y == a.Y && b.X > a.X ? b.X : a.X + h) + 2;
    }
    int BoxAt(Point p)
    {
        string t = RawCached(); int i = GetCharIndexFromPosition(p);
        foreach (int j in new[] { i, i - 1 }) if (IsBox(t, j) && Near(j, p)) return j;
        return -1;
    }
    public bool ToggleBox(Point p)
    {
        int i = BoxAt(p); if (i < 0) return false;
        int at = SelectionStart, n = SelectionLength; string now = RawCached()[i] == Todo ? Done.ToString() : Todo.ToString();
        bulk = true; try { Select(i, 1); SelectedText = now; Select(at, n); } finally { bulk = false; }
        return true;
    }
    // Adds a box to the selected lines, or removes them when every line has one.
    public void Checklist()
    {
        string t = RawCached(); int a = LineStart(t, SelectionStart), z = Math.Min(t.Length, SelectionStart + SelectionLength);
        if (z > a && SelectionLength > 0 && Break(t[z - 1])) z--;
        var at = new List<int>(); bool all = true;
        for (int s = a; ; )
        {
            int e = s; while (e < t.Length && !Break(t[e])) e++;
            bool single = a == s && e >= z, skip = e < t.Length && t[e] == '\r' && e > 0 && t[e - 1] == '\uFFF9';
            if (!skip && (single || e > s)) { at.Add(s); if (!IsBox(t, s)) all = false; }
            if (e >= z || e >= t.Length) break; s = e + 1;
        }
        bulk = true;
        try
        {
            for (int i = at.Count - 1; i >= 0; i--) // from the end, so earlier positions stay valid
            {
                bool has = IsBox(t, at[i]);
                if (all) { Select(at[i], at[i] + 1 < t.Length && t[at[i] + 1] == ' ' ? 2 : 1); SelectedText = ""; }
                else if (!has) { Select(at[i], 0); SelectedText = Todo + " "; }
            }
        }
        finally { bulk = false; }
        if (at.Count > 0) { string n = Raw(); int e = at[0]; if (at.Count == 1) while (e < n.Length && !Break(n[e])) e++; Select(e, 0); }
    }
    bool ContinueList() // Enter inside a checklist
    {
        if (SelectionLength > 0) return false;
        string t = RawCached(); int p = SelectionStart, a = LineStart(t, p), e = p; if (!IsBox(t, a) || p < a + 1) return false;
        while (e < t.Length && !Break(t[e])) e++;
        if (t.Substring(a + 1, e - a - 1).Trim().Length == 0) { Select(a, e - a); SelectedText = ""; return true; } // empty item: the list ends
        SelectedText = "\n" + Todo + " "; return true;
    }

    // ---- links: only http and https, and always exactly the address that is visible ----
    public string UrlAt(int i)
    {
        string t = RawCached(); if (i < 0 || i >= t.Length || Gap(t[i])) return null;
        int a = i, z = i; while (a > 0 && !Gap(t[a - 1]) && i - a < 2000) a--; while (z < t.Length && !Gap(t[z]) && z - i < 2000) z++;
        string s = t.Substring(a, z - a);
        foreach (Match m in Regex.Matches(s, @"https?://[^\s<>""'\[\]{}|\\^`]+", RegexOptions.IgnoreCase))
        {
            string u = m.Value.TrimEnd('.', ',', ';', ':', '!', '?'); while (u.EndsWith(")") && u.Split('(').Length < u.Split(')').Length) u = u.Substring(0, u.Length - 1).TrimEnd('.', ',');
            Uri x; if (i - a >= m.Index && i - a < m.Index + u.Length && Uri.TryCreate(u, UriKind.Absolute, out x) && x.Host.Length > 0) return x.AbsoluteUri;
        }
        return null;
    }
    static bool Gap(char c) { return char.IsWhiteSpace(c) || char.IsControl(c) || c >= '\uFFF9' && c <= '\uFFFC'; }
    string UrlAt(Point p) { int i = GetCharIndexFromPosition(p); string u = UrlAt(i); return u != null && Near(i, p) ? u : null; }
    public static Action<string> Browse = delegate(string u) { using (Process.Start(new ProcessStartInfo(u) { UseShellExecute = true })) { } }; // replaceable for tests
    void OpenUrl(string u) { try { Browse(u); } catch (Exception e) { Say(Lang.T("The link could not be opened: ") + e.Message); } }
    bool ClickExtra(Point p)
    {
        if (ToggleBox(p)) { Focus(); return true; }
        string u = ModifierKeys == Keys.Control ? UrlAt(p) : null; if (u == null) return false;
        OpenUrl(u); return true;
    }

    // ---- smaller images ----
    public int ShrinkImages(out long saved)
    {
        double dpi; using (var g = CreateGraphics()) dpi = g.DpiX;
        int n, at = SelectionStart; string body = Pictures.Shrink(SafeRtf.Parse(Rtf).Body, dpi, out n, out saved); if (n == 0) return 0;
        LoadClean(new SafeRtf { Body = body }); ClearUndo(); Select(at, 0); ScrollToCaret(); Modified = true; return n;
    }

    // ---- printing ----
    [StructLayout(LayoutKind.Sequential)] struct Box4 { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct FormatRange { public IntPtr Hdc, Target; public Box4 Rc, Page; public int From, To; }
    [DllImport("user32.dll", EntryPoint = "SendMessage")] static extern IntPtr FormatMessage(IntPtr h, int m, IntPtr draw, ref FormatRange r);
    [DllImport("user32.dll", EntryPoint = "SendMessage")] static extern IntPtr FormatDone(IntPtr h, int m, IntPtr draw, IntPtr r);
    int PrintFrom(int from, int to, PrintPageEventArgs e)
    {
        IntPtr dc = e.Graphics.GetHdc();
        try
        {
            Func<int, int> tw = delegate(int v) { return v * 144 / 10; }; // hundredths of an inch
            Rectangle m = e.MarginBounds, p = e.PageBounds;
            var r = new FormatRange { Hdc = dc, Target = dc, From = from, To = to, Rc = new Box4 { L = tw(m.Left), T = tw(m.Top), R = tw(m.Right), B = tw(m.Bottom) }, Page = new Box4 { R = tw(p.Width), B = tw(p.Height) } };
            return (int)FormatMessage(Handle, 0x439, (IntPtr)1, ref r);
        }
        finally { e.Graphics.ReleaseHdc(dc); }
    }
    // The control narrows wide images to the paper but keeps their height, so scale them here.
    static string FitPage(string body, PageSettings p)
    {
        Rectangle b = p.Bounds; double w = (b.Width - p.Margins.Left - p.Margins.Right) * 14.4 - 60, h = (b.Height - p.Margins.Top - p.Margins.Bottom) * 14.4 - 400;
        return Regex.Replace(body, @"\\picwgoal(\d+)\\pichgoal(\d+)", delegate(Match m)
        {
            double x = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), y = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), f = Math.Min(1, Math.Min(w / x, h / y));
            return "\\picwgoal" + Math.Max(1, (int)(x * f)) + "\\pichgoal" + Math.Max(1, (int)(y * f));
        });
    }
    // Prints a black-on-white copy; the note on screen is not touched.
    public void Print(PrintDocument d)
    {
        using (var c = new Editor())
        {
            c.Theme = Theme.All[0]; c.Font = Font; IntPtr force = c.Handle; c.LoadClean(new SafeRtf { Body = FitPage(SafeRtf.Parse(Rtf).Body, d.DefaultPageSettings) });
            int at = 0, end = c.Raw().Length;
            d.BeginPrint += delegate { at = 0; };
            d.PrintPage += delegate(object s, PrintPageEventArgs e) { int n = c.PrintFrom(at, end, e); e.HasMorePages = n > at && n < end; at = n; };
            try { d.Print(); } finally { FormatDone(c.Handle, 0x439, IntPtr.Zero, IntPtr.Zero); }
        }
    }
}

// A list to choose from, with an optional search box above it.
public class PickForm : Form
{
    public readonly TextBox Query = new TextBox { Dock = DockStyle.Top, BorderStyle = BorderStyle.FixedSingle };
    public readonly ListBox List = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false };
    public int Index { get { return List.SelectedIndex; } }
    public PickForm(Theme t, string title, string button, string query, Func<string, List<string>> fill)
    {
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Segoe UI", 9f); Text = title; ClientSize = new Size(560, 380); MinimumSize = new Size(300, 220);
        StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = MaximizeBox = false; ShowIcon = false; Padding = new Padding(10); BackColor = t.Bar; ForeColor = t.Fore;
        Query.BackColor = List.BackColor = t.Back; Query.ForeColor = List.ForeColor = t.Fore;
        var ok = new Button { Text = button, Dock = DockStyle.Bottom, Height = 30, FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.OK }; ok.FlatAppearance.BorderColor = t.Hover;
        Controls.Add(List); if (query != null) Controls.Add(Query); Controls.Add(ok); AcceptButton = ok;
        Action load = delegate { List.BeginUpdate(); List.Items.Clear(); foreach (string s in fill(Query.Text)) List.Items.Add(s); if (List.Items.Count > 0) List.SelectedIndex = 0; List.EndUpdate(); ok.Enabled = List.Items.Count > 0; };
        Query.Text = query ?? ""; load(); Query.TextChanged += delegate { load(); };
        Query.KeyDown += delegate(object s, KeyEventArgs e)
        {
            int by = e.KeyCode == Keys.Down ? 1 : e.KeyCode == Keys.Up ? -1 : 0; if (by == 0 || List.Items.Count == 0) return;
            List.SelectedIndex = Math.Max(0, Math.Min(List.Items.Count - 1, List.SelectedIndex + by)); e.Handled = true;
        };
        List.DoubleClick += delegate { if (Index >= 0) DialogResult = DialogResult.OK; };
        KeyPreview = true; KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
        Shown += delegate { if (query != null) { Query.Focus(); Query.SelectAll(); } else List.Focus(); };
    }
}

public class NameForm : Form
{
    readonly TextBox box = new TextBox { Left = 12, Top = 34, Width = 296, MaxLength = 80 };
    public string Value { get { return box.Text; } }
    public NameForm(Theme t, string now)
    {
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Segoe UI", 9f); Text = Lang.T("Rename tab"); FormBorderStyle = FormBorderStyle.FixedDialog; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(320, 102); BackColor = t.Bar; ForeColor = t.Fore; box.BackColor = t.Back; box.ForeColor = t.Fore; box.Text = now;
        var ok = new Button { Text = "OK", Left = 218, Top = 66, Width = 90, Height = 26, FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.OK }; ok.FlatAppearance.BorderColor = t.Hover;
        Controls.AddRange(new Control[] { new Label { Text = Lang.T("Leave blank to use the first line of the note."), Left = 10, Top = 12, AutoSize = true }, box, ok }); AcceptButton = ok;
        KeyPreview = true; KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
        Shown += delegate { box.Focus(); box.SelectAll(); };
    }
}

public partial class MainForm
{
    // ---- search in all tabs ----
    public class Hit { public Doc Doc; public int At, Length; public string Text; }
    const int MaxHits = 500;
    public List<Hit> SearchAll(string q)
    {
        var l = new List<Hit>(); if (q.Trim().Length == 0) return l;
        foreach (Doc d in ws.Docs)
        {
            string t = d.Ed.RawText;
            for (int i = t.IndexOf(q, StringComparison.OrdinalIgnoreCase); i >= 0; i = t.IndexOf(q, i + q.Length, StringComparison.OrdinalIgnoreCase))
            {
                int a = i, z = i + q.Length; while (a > 0 && i - a < 30 && t[a - 1] >= ' ') a--; while (z < t.Length && z - i < 100 && t[z] >= ' ') z++;
                var b = new StringBuilder(); foreach (char c in t.Substring(a, z - a)) if (c < '\uFFF9') b.Append(c);
                l.Add(new Hit { Doc = d, At = i, Length = q.Length, Text = d.Title + "  \u2014  " + b.ToString().Trim() }); if (l.Count >= MaxHits) return l;
            }
        }
        return l;
    }
    public void Open(Hit h) { if (h.Doc.Owner != this) h.Doc.Owner.Activate(); h.Doc.Owner.ShowDoc(h.Doc); h.Doc.Ed.Show(h.At, h.Length); }
    void SearchDialog()
    {
        List<Hit> hits = null; string sel = Ed.SelectionLength > 0 && Ed.SelectionLength < 100 ? Ed.SelectedText : findBox.Text; if (sel.IndexOf('\n') >= 0) sel = "";
        using (var f = new PickForm(ws.Theme, Lang.T("Search in all tabs"), Lang.T("Go"), sel, delegate(string q) { hits = SearchAll(q); return hits.ConvertAll(delegate(Hit h) { return h.Text; }); }))
            if (f.ShowDialog(this) == DialogResult.OK && f.Index >= 0) { findBox.Text = f.Query.Text; Open(hits[f.Index]); } // F3 goes on from here
    }

    // ---- tab names ----
    public void Rename(Doc d, string name)
    {
        d.Name = Regex.Replace(name, @"[\p{C}\s]+", " ").Trim(); d.UpdateAutoTitle(); UpdateTitle(); ws.Touch();
    }
    void RenameDialog(Doc d)
    {
        if (d.FilePath != null) { Say(Lang.T("This tab is a saved file and shows its file name.")); return; }
        using (var f = new NameForm(ws.Theme, d.Title)) if (f.ShowDialog(this) == DialogResult.OK) Rename(d, f.Value == d.AutoTitle ? "" : f.Value);
    }

    // ---- version history ----
    void HistoryDialog()
    {
        List<string> v = ws.Versions(cur); if (v.Count == 0) { Say(Lang.T("There are no earlier versions of this tab yet.")); return; }
        using (var f = new PickForm(ws.Theme, Lang.T("Version history") + ": " + cur.Title, Lang.T("Open in a new tab"), null, delegate { return v.ConvertAll(delegate(string p) { return Workspace.VersionTime(p).ToLocalTime().ToString("f") + "    " + Math.Max(1, new FileInfo(p).Length / 1024).ToString("N0") + " KB"; }); }))
            if (f.ShowDialog(this) == DialogResult.OK && f.Index >= 0)
                try { OpenVersion(cur, v[f.Index]); } catch (Exception e) { Say(Lang.T("A backup could not be read: ") + e.Message); }
    }
    // Always a new tab: the current text is never overwritten.
    public Doc OpenVersion(Doc of, string path)
    {
        SafeRtf r = ws.ReadVersion(path); string name = of.Title + " (" + Workspace.VersionTime(path).ToLocalTime().ToString("g") + ")";
        Doc d = AddDoc(); LoadInto(d, r); d.Name = name; d.UpdateAutoTitle(); d.Ed.Modified = true; d.NeedsBackup = true; ShowDoc(d); ws.Touch(); return d;
    }

    // ---- smaller images ----
    void ShrinkDialog()
    {
        if (MessageBox.Show(this, Lang.T("Reduce the images in this tab to the size they are shown at?\n\nThe note gets smaller and lighter, but zooming in shows less detail and Ctrl+Z cannot undo it. The current version is kept in File > Version history."), "LightNote", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) Shrink();
    }
    public bool Shrink()
    {
        Cursor = Cursors.WaitCursor;
        try
        {
            ws.KeepVersion(cur); long saved; int n = Ed.ShrinkImages(out saved);
            if (n > 0) { cur.NeedsBackup = true; ws.Touch(); }
            Say(n == 0 ? Lang.T("The images are already as small as they are shown.") : n + Lang.T(" image(s) reduced, saved ") + (saved / 1048576.0).ToString("0.0") + " MB"); return n > 0;
        }
        catch (Exception e) { Say(Lang.T("The images were not changed: ") + e.Message); return false; }
        finally { Cursor = Cursors.Default; }
    }

    // ---- print ----
    const string PdfPrinter = "Microsoft Print to PDF";
    PrintDocument Document() { return new PrintDocument { DocumentName = cur.Title, PrintController = new StandardPrintController() }; }
    void PrintNote()
    {
        using (var d = Document()) using (var p = new PrintDialog { Document = d, UseEXDialog = true })
            try { if (p.ShowDialog(this) == DialogResult.OK) Ed.Print(d); } catch (Exception e) { Say(Lang.T("Printing failed: ") + e.Message); }
    }
    static string FileName(string s) { foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '-'); return s.Trim().TrimEnd('.'); }
    void PdfDialog()
    {
        using (var d = new SaveFileDialog { Filter = "PDF (*.pdf)|*.pdf", DefaultExt = "pdf", FileName = FileName(Path.GetFileNameWithoutExtension(FileName(cur.Title))) })
            if (d.ShowDialog(this) == DialogResult.OK) try { SavePdf(d.FileName); Say(Lang.T("Saved: ") + d.FileName); } catch (Exception e) { Say(Lang.T("Printing failed: ") + e.Message); }
    }
    public void SavePdf(string file)
    {
        using (var d = Document())
        {
            d.PrinterSettings.PrinterName = PdfPrinter; if (!d.PrinterSettings.IsValid) throw new InvalidOperationException(Lang.T("the Windows printer \"Microsoft Print to PDF\" is not available."));
            d.PrinterSettings.PrintToFile = true; d.PrinterSettings.PrintFileName = file; Ed.Print(d);
        }
    }
}

public partial class Workspace
{
    // ---- version history: older copies of the tab backups, encrypted the same way, deleted when the tab is closed ----
    public const int MaxVersions = 10; public const long MaxHistory = 100L * 1024 * 1024; // per tab
    string historyDir, namesFile, namesNow, historyError;
    readonly Dictionary<string, string> names = new Dictionary<string, string>();
    const string Stamp = "yyyyMMddHHmmss";
    static string IdOf(string backupPath) { return Path.GetFileNameWithoutExtension(backupPath); }
    public static DateTime VersionTime(string f) { return DateTime.ParseExact(IdOf(f), Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal); }
    public List<string> Versions(Doc d) { return Versions(Path.Combine(historyDir, d.Id)); }
    static List<string> Versions(string dir) // newest first
    {
        var l = new List<string>(); DateTime x; if (!Directory.Exists(dir)) return l;
        foreach (string f in Directory.GetFiles(dir, "*.rtf")) if (DateTime.TryParseExact(IdOf(f), Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out x)) l.Add(f);
        l.Sort(StringComparer.OrdinalIgnoreCase); l.Reverse(); return l;
    }
    public SafeRtf ReadVersion(string f) { bool plain; return SafeRtf.Parse(ReadBackup(f, out plain)); }

    // Replaces a backup. The previous one becomes a version every 10 minutes, or sooner when much of the note disappeared.
    void Store(string path, byte[] data, bool shrunk)
    {
        try
        {
            var old = new FileInfo(path);
            if (old.Exists)
            {
                List<string> v = Versions(Path.Combine(historyDir, IdOf(path)));
                double age = v.Count == 0 ? double.MaxValue : Math.Abs((old.LastWriteTimeUtc - VersionTime(v[0])).TotalMinutes);
                if (age >= 10 || age >= 1 && (shrunk || old.Length > 4096 && data.Length < old.Length * 0.7)) Keep(path);
            }
        }
        catch (Exception e) { historyError = e.Message; } // the backup itself matters more
        AtomicWrite(path, data);
    }
    void Keep(string path)
    {
        string dir = Path.Combine(historyDir, IdOf(path)); Directory.CreateDirectory(dir);
        string to = Path.Combine(dir, File.GetLastWriteTimeUtc(path).ToString(Stamp, CultureInfo.InvariantCulture) + ".rtf");
        if (!File.Exists(to)) { File.Copy(path, to + ".tmp", true); File.Move(to + ".tmp", to); }
        List<string> v = Versions(dir); long sum = 0;
        for (int i = 0; i < v.Count; i++) { sum += new FileInfo(v[i]).Length; if (i >= MaxVersions || i > 0 && sum > MaxHistory) File.Delete(v[i]); }
    }
    // Stores the tab exactly as it is now; throws when that is not possible.
    public void KeepVersion(Doc d)
    {
        d.NeedsBackup = true; if (!BackupNow()) throw new IOException(LastError);
        Keep(BackupPath(d));
    }
    void DropHistory(string id) { string dir = Path.Combine(historyDir, id); if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    // After a crash: history whose tab and backup are both gone.
    void CleanHistory()
    {
        try
        {
            if (!Directory.Exists(historyDir)) return; Guid g;
            foreach (string dir in Directory.GetDirectories(historyDir))
            {
                string id = Path.GetFileName(dir); bool open = !Guid.TryParseExact(id, "N", out g) || File.Exists(Path.Combine(sessionDir, id + ".rtf"));
                foreach (Doc d in Docs) if (d.Id == id) open = true;
                if (!open) DropHistory(id);
            }
        }
        catch (Exception e) { historyError = e.Message; }
    }
    // A new portable password: versions written before without one must not stay readable.
    void ProtectHistory()
    {
        if (Directory.Exists(historyDir)) foreach (string f in Directory.GetFiles(historyDir, "*.rtf", SearchOption.AllDirectories)) AtomicWrite(f, Encrypt(Decrypt(File.ReadAllBytes(f))));
        namesNow = null;
    }

    // ---- tab names, in their own encrypted file so older versions can still read tabs.txt ----
    void LoadNames(ref string note)
    {
        try
        {
            if (!File.Exists(namesFile)) return;
            foreach (string l in Encoding.UTF8.GetString(Decrypt(File.ReadAllBytes(namesFile))).Split('\n')) { int i = l.IndexOf('\t'); if (i > 0) names[l.Substring(0, i)] = l.Substring(i + 1); }
        }
        catch (Exception e) { note = Lang.T("The tab names could not be read: ") + e.Message; }
    }
    string NameOf(string id) { string s; return names.TryGetValue(id, out s) ? s : ""; }
    void SaveNames()
    {
        var b = new StringBuilder(); foreach (Doc d in Docs) if (d.Name.Length > 0) b.Append(d.Id).Append('\t').Append(d.Name).Append('\n');
        string s = b.ToString(); if (s == namesNow || s.Length == 0 && !File.Exists(namesFile)) return;
        if (s.Length == 0) File.Delete(namesFile); else AtomicWrite(namesFile, Encrypt(Encoding.UTF8.GetBytes(s)));
        namesNow = s;
    }
}
