using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Text Object Model of the RichEdit control; only the used methods are named, the rest keep the slots in order.
[ComImport, Guid("8CC497C0-A1DF-11CE-8098-00AA0047BE5D"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
interface ITextDocument
{
    void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12(); void _13(); void _14(); void _15();
    int Undo(int count); int Redo(int count);
    ITextRange Range(int a, int b);
}
[ComImport, Guid("8CC497C2-A1DF-11CE-8098-00AA0047BE5D"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
interface ITextRange
{
    [return: MarshalAs(UnmanagedType.BStr)] string GetText();
    void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11();
    ITextFont GetFont();
    void _13(); void _14(); void _15(); void _16(); void _17(); void _18(); void _19(); void _20(); void _21();
    void SetRange(int a, int b);
    void _23(); void _24(); void _25(); void _26(); void _27(); void _28(); void _29(); void _30(); void _31(); void _32(); void _33(); void _34(); void _35(); void _36(); void _37(); void _38(); void _39(); void _40(); void _41(); void _42(); void _43(); void _44(); void _45(); void _46(); void _47();
    void GetPoint(int type, out int x, out int y);
}
[ComImport, Guid("8CC497C3-A1DF-11CE-8098-00AA0047BE5D"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
interface ITextFont
{
    void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12(); void _13(); void _14(); void _15(); void _16(); void _17();
    int GetForeColor(); void SetForeColor(int c);
}

public partial class Editor : RichTextBox
{
    public Theme Theme = Theme.All[1];
    public event Action<string> Notice;
    public string LangMode = "", Ext = "";   // LangMode: "" automatic, "off", or a language name
    public bool AutoCalc = true;
    public List<Syntax.Region> Code = new List<Syntax.Region>();
    const int MaxHighlight = 300000;

    readonly Timer paint = new Timer { Interval = 180 }, scroll = new Timer { Interval = 40 };
    bool quiet, bulk, painted; string shownText; byte[] shown, want;

    public Editor()
    {
        BorderStyle = BorderStyle.None; Dock = DockStyle.Fill; AcceptsTab = true; HideSelection = false;
        DetectUrls = false; AllowDrop = false; RichTextShortcutsEnabled = false; Multiline = true;
        ScrollBars = RichTextBoxScrollBars.Both;
        InitGrid();
        paint.Tick += delegate { paint.Stop(); Highlight(); };
        scroll.Tick += delegate { scroll.Stop(); if (!paint.Enabled) PaintVisible(); };
    }
    protected override void Dispose(bool d) { if (d) { paint.Dispose(); scroll.Dispose(); } base.Dispose(d); }

    public event Action<int> ZoomWheel;
    float zoom = 1f; // the control forgets it when a document is loaded
    public void SetZoom(float z) { zoom = z; if (Math.Abs(ZoomFactor - z) > 0.001f) ZoomFactor = z; HideHover(); }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e); ThemeScrollbars();
        Native.RevokeDragDrop(Handle); // the control would embed dropped files as objects; the window handles drops instead
    }
    void ThemeScrollbars() { Native.SetWindowTheme(Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null); }
    protected override void OnTextChanged(EventArgs e) { if (quiet) return; rawCache = null; scroll.Stop(); want = null; paint.Stop(); paint.Start(); base.OnTextChanged(e); }

    // Restyling must not land in the undo history, mark the document as changed or move the view.
    void Quietly(Action<ITextDocument> a)
    {
        bool mod = Modified, was = quiet; object ole = null; ITextDocument doc = null; quiet = true;
        try { Native.SendMessage(Handle, 0x43C, IntPtr.Zero, out ole); doc = ole as ITextDocument; if (doc != null) doc.Undo(-9999995); } catch (COMException) { }
        try { a(doc); }
        finally
        {
            try { if (doc != null) doc.Undo(-9999994); } catch (COMException) { }
            if (ole != null) Marshal.ReleaseComObject(ole);
            Modified = mod; quiet = was;
        }
    }

    // Text with one char per document position: images are U+FFFC, table rows U+FFF9 ... BEL ... U+FFFB.
    public string Raw()
    {
        object ole; Native.SendMessage(Handle, 0x43C, IntPtr.Zero, out ole);
        ITextRange r = null;
        try { r = ((ITextDocument)ole).Range(0, 0x3FFFFFFF); return r.GetText() ?? ""; }
        finally { if (r != null) Marshal.ReleaseComObject(r); Marshal.ReleaseComObject(ole); }
    }

    public void SetTheme(Theme t)
    {
        bool change = t.Fore != ForeColor; Theme = t; BackColor = t.Back;
        Quietly(delegate { ForeColor = t.Fore; });
        ThemeScrollbars(); shown = null; want = null;
        if (change && TextLength > 0) painted = true; // undo may bring back text in the old colour
        if (painted) Highlight();
    }
    public void SetFont(Font f) { Quietly(delegate { Font = f; }); }

    // 'want' is the wanted class per char, 'shown' what the control displays now (255 = unknown).
    // Only the part around the visible area is applied; scrolling applies the rest.
    public void Highlight()
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (TextLength > MaxHighlight) { Code.Clear(); want = null; return; }
        string t = Raw();
        Code = Syntax.Regions(t, LangMode, Ext);
        if (Code.Count == 0 && !painted) return;
        painted = true;
        var have = new byte[t.Length]; // freshly loaded or re-themed text is entirely in the base colour (0)
        if (shown != null)
        {
            int pre = 0, post = 0, m = Math.Min(t.Length, shownText.Length);
            while (pre < m && t[pre] == shownText[pre]) pre++;
            while (post < m - pre && t[t.Length - 1 - post] == shownText[shownText.Length - 1 - post]) post++;
            Array.Copy(shown, 0, have, 0, pre); Array.Copy(shown, shown.Length - post, have, t.Length - post, post);
            for (int i = pre; i < t.Length - post; i++) have[i] = 255;
        }
        want = Syntax.Paint(t, Code); shown = have; shownText = t;
        PaintVisible();
    }

    void PaintVisible()
    {
        if (want == null || shown == null || IsDisposed || !IsHandleCreated) return;
        int from = Math.Max(0, GetCharIndexFromPosition(new Point(1, 1)) - 1500);
        int to = Math.Min(want.Length, GetCharIndexFromPosition(new Point(ClientSize.Width - 1, ClientSize.Height - 1)) + 1500);
        while (from < to && shown[from] == want[from]) from++;
        if (from >= to) return;

        Native.SendMessage(Handle, 0x0B, IntPtr.Zero, IntPtr.Zero);
        try
        {
            Quietly(delegate(ITextDocument doc)
            {
                if (doc == null) return;
                ITextRange r = doc.Range(0, 0); ITextFont f = null;
                try
                {
                    f = r.GetFont();
                    for (int i = from; i < to; )
                    {
                        if (shown[i] == want[i]) { i++; continue; }
                        int e = i + 1; while (e < want.Length && want[e] == want[i] && shown[e] != want[e]) e++;
                        r.SetRange(i, e); f.SetForeColor(ColorTranslator.ToWin32(Syntax.ColorOf(want[i], Theme)));
                        for (; i < e; i++) shown[i] = want[i];
                    }
                }
                finally { if (f != null) Marshal.ReleaseComObject(f); Marshal.ReleaseComObject(r); }
            });
        }
        catch (COMException) { }
        finally { Native.SendMessage(Handle, 0x0B, (IntPtr)1, IntPtr.Zero); Invalidate(); }
    }
    // The control animates every wheel notch and falls seconds behind in long notes, so the view is moved directly.
    [DllImport("user32.dll", EntryPoint = "SendMessage")] static extern IntPtr ScrollPos(IntPtr h, int m, IntPtr w, ref Point p);
    static int scrolledAt = Environment.TickCount - 60000; double wheelRest;
    public static int SinceScroll { get { return unchecked(Environment.TickCount - scrolledAt) & int.MaxValue; } } // ms, any editor
    bool WheelScroll(int delta)
    {
        int lines = SystemInformation.MouseWheelScrollLines; if (delta == 0 || lines == 0) return true;
        double notch = lines < 0 ? ClientSize.Height * 0.9 : Math.Min(ClientSize.Height * 0.9, lines * 36 * DeviceDpi / 96.0);
        if (delta > 0 != wheelRest < 0) wheelRest = 0; // direction changed
        wheelRest -= delta / 120.0 * notch; int by = (int)wheelRest; wheelRest -= by; // touchpads send small steps
        scrolledAt = Environment.TickCount; HideHover(); if (by == 0) return true;
        var p = new Point(); ScrollPos(Handle, 0x4DD, IntPtr.Zero, ref p); p.Y = Math.Max(0, p.Y + by); ScrollPos(Handle, 0x4DE, IntPtr.Zero, ref p);
        Scrolled(); return true;
    }
    void Scrolled() { if (want != null && !quiet && !paint.Enabled && !scroll.Enabled) scroll.Start(); }
    protected override void OnVScroll(EventArgs e) { scrolledAt = Environment.TickCount; base.OnVScroll(e); Scrolled(); }
    protected override void OnSelectionChanged(EventArgs e) { if (quiet || bulk) return; base.OnSelectionChanged(e); Scrolled(); }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Scrolled(); }
    bool InCode(int p) { return Code.Exists(delegate(Syntax.Region r) { return p >= r.Start && p <= r.End; }); }

    string Wrap(SafeRtf r) { return r.ToRtf(Font.Name, Font.SizeInPoints, Theme.Fore); }
    public void LoadClean(SafeRtf r) { shown = null; want = null; rawCache = null; HiddenRows = 0; Rtf = Wrap(r); rawCache = null; SetZoom(zoom); }

    // WM_PASTE is the only other route in (context menus, accessibility tools).
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x302) { SafePaste(); return; }
        if (m.Msg == 0x20A && (m.WParam.ToInt64() & 8) != 0) { if (ZoomWheel != null) ZoomWheel((short)((m.WParam.ToInt64() >> 16) & 0xFFFF) > 0 ? 1 : -1); return; } // Ctrl + wheel
        if (m.Msg == 0x20A && (m.WParam.ToInt64() & 4) == 0 && WheelScroll((short)((m.WParam.ToInt64() >> 16) & 0xFFFF))) { m.Result = IntPtr.Zero; return; }
        if (menuCol != null && Mouse(ref m)) return;
        base.WndProc(ref m);
        if (m.Msg == 0x115 || m.Msg == 0x20A) { HideHover(); Scrolled(); }
        if (m.Msg == 0x100) { int k = (int)m.WParam; HideHover(); if (k == 9 || (k >= 33 && k <= 40)) SkipHidden(k == 33 || k == 37 || k == 38 || (k == 9 && ModifierKeys == Keys.Shift)); }
        if (m.Msg == 0x102 && (int)m.WParam == '=' && AutoCalc) Calculate();
    }
    protected override bool ProcessCmdKey(ref Message m, Keys k)
    {
        if (k == (Keys.Control | Keys.V) || k == (Keys.Shift | Keys.Insert) || k == (Keys.Control | Keys.Shift | Keys.V)) { SafePaste(); return true; }
        if (k == Keys.Escape && CancelResize()) return true;
        if (k == Keys.Enter && ContinueList()) return true;
        return base.ProcessCmdKey(ref m, k);
    }

    // ---- calculator: called right after '=' was typed ----
    static bool Break(char c) { return c == '\r' || c == '\n' || c == '\v' || c == '\a'; }
    public void Calculate()
    {
        if (SelectionLength > 0 || InCode(SelectionStart)) return;
        string t = Raw(); int p = SelectionStart;
        if (p < 1 || p > t.Length || t[p - 1] != '=' || (p < t.Length && !Break(t[p]))) return;
        int a = p - 1; while (a > 0 && !Break(t[a - 1])) a--;
        var above = new List<string>(); int b = a - 1;
        while (b > 0 && above.Count < 1000)
        {
            int s = b; while (s > 0 && !Break(t[s - 1])) s--;
            above.Insert(0, t.Substring(s, b - s)); b = s - 1;
            if (above[0].Trim().Length == 0) break;
        }
        string res;
        if (Calc.Line(t.Substring(a, p - 1 - a), above, out res)) SelectedText = " " + res;
    }

    // ---- tables ----
    class Spot { public int Start, End, Row, Col, LastRow; public string Text; }
    Spot FindTable()
    {
        string t = Raw(); int p = Math.Min(SelectionStart, t.Length - 1); if (p < 0) return null;
        int a = t.LastIndexOf('\uFFF9', p), z = p > 0 ? t.LastIndexOf('\uFFFB', p - 1) : -1;
        if (a < 0 || z > a) return null;
        var s = new Spot { Text = t };
        for (int i = a; i < p; i++) if (t[i] == '\a') s.Col++;
        while (a >= 2 && t[a - 1] == '\r' && t[a - 2] == '\uFFFB') { a = t.LastIndexOf('\uFFF9', a - 2); s.Row++; }
        s.Start = a; s.LastRow = s.Row;
        for (int i = p; i < SelectionStart + SelectionLength - 1 && i + 1 < t.Length; i++) if (t[i] == '\uFFFB' && i + 2 < SelectionStart + SelectionLength && i + 2 < t.Length && t[i + 2] == '\uFFF9') s.LastRow++; else if (t[i] == '\uFFFB') break;
        int e = t.IndexOf('\uFFFB', p); if (e < 0) return null;
        while (e + 2 < t.Length && t[e + 2] == '\uFFF9') e = t.IndexOf('\uFFFB', e + 2);
        s.End = e + 2;
        return s;
    }
    public bool InTable { get { return FindTable() != null; } }

    void GoTo(int start, int row, int col)
    {
        string t = Raw(); int p = start;
        for (; row > 0; row--) { int n = t.IndexOf('\uFFFB', p); if (n < 0 || n + 2 >= t.Length || t[n + 2] != '\uFFF9') break; p = n + 2; }
        p += 2;
        for (; col > 0; col--) { int n = t.IndexOf('\a', p); if (n < 0 || t[n + 1] == '\uFFFB') break; p = n + 1; }
        Select(p, 0);
    }

    public void InsertTable(int rows, int cols)
    {
        if (InTable) { Say(Lang.T("The cursor is already inside a table.")); return; }
        var cells = new List<string[]>();
        string sel = SelectedText;
        if (sel.IndexOf('\t') >= 0) // tab-separated text becomes the table
        {
            cols = 1;
            foreach (string l in sel.TrimEnd('\n', '\r').Split('\n')) { string[] c = l.Split('\t'); cells.Add(c); cols = Math.Max(cols, Math.Min(60, c.Length)); }
        }
        else { if (SelectionLength > 0) Select(SelectionStart + SelectionLength, 0); for (int i = 0; i < rows; i++) cells.Add(new string[0]); }
        double dpi; using (var g = CreateGraphics()) dpi = g.DpiX;
        int width = Math.Min(2200, Math.Max(500, (int)((ClientSize.Width - 40) * 1440 / dpi) / cols));
        var body = new System.Text.StringBuilder(); int at = SelectionStart;
        if (at > 0 && GetFirstCharIndexOfCurrentLine() != at) { body.Append("\\par\r\n"); at++; }
        foreach (string[] c in cells)
        {
            var r = new SafeRtf.TableRow();
            for (int i = 0; i < cols; i++) { r.Cells.Add(i < c.Length ? SafeRtf.Escape(c[i]) : ""); r.Edges.Add((i + 1) * width); }
            body.Append(r.ToRtf());
        }
        SelectedRtf = Wrap(new SafeRtf { Body = body.ToString() });
        GoTo(at, 0, 0);
    }

    public enum TableOp { AddRow, AddRowAbove, AddColumn, AddColumnLeft, DeleteRow, DeleteColumn, DeleteTable }
    public const int MaxColumns = 60, MaxInsertRows = 500;
    public void EditTable(TableOp op, int count = 1)
    {
        Spot s = FindTable(); if (s == null) { Say(Lang.T("Put the cursor inside a table first.")); return; }
        bool filtered = HiddenRows > 0, left = op == TableOp.AddColumnLeft; if (left) op = TableOp.AddColumn;
        Select(s.Start, s.End - s.Start);
        SafeRtf r = SafeRtf.Parse(SelectedRtf); var rows = r.Rows;
        if (s.Row >= rows.Count) { Select(s.Start, 0); Say(Lang.T("This table cannot be edited.")); return; }
        int row = s.Row, col = Math.Min(s.Col, rows[row].Cells.Count - 1);
        if (op == TableOp.AddRow || op == TableOp.AddRowAbove)
        {
            SafeRtf.TableRow like = rows[row]; if (op == TableOp.AddRow) row++;
            for (int k = 0; k < Math.Min(count, MaxInsertRows); k++)
            {
                var n = new SafeRtf.TableRow { Edges = new List<int>(like.Edges) };
                foreach (string c in like.Cells) n.Cells.Add("");
                rows.Insert(row, n);
            }
        }
        else if (op == TableOp.DeleteRow) { rows.RemoveRange(row, Math.Min(s.LastRow, rows.Count - 1) - row + 1); row = Math.Max(0, Math.Min(row, rows.Count - 1)); }
        else if (op == TableOp.DeleteTable) rows.Clear();
        else
        {
            foreach (var x in rows)
            {
                if (op == TableOp.AddColumn)
                {
                    if (x.Cells.Count + count > MaxColumns) { Select(s.Start, 0); Say(Lang.T("60 columns at most.")); return; }
                    int i = Math.Min(col, x.Cells.Count - 1), w = i < x.Edges.Count ? x.Edges[i] - (i > 0 ? x.Edges[i - 1] : 0) : 1800;
                    for (int k = 0; k < count; k++)
                    {
                        x.Cells.Insert(left ? i : i + 1, ""); if (i < x.Edges.Count) x.Edges.Insert(i + 1, x.Edges[i]);
                        for (int j = i + 1; j < x.Edges.Count; j++) x.Edges[j] += w;
                    }
                    // Wider than RichEdit allows: shrink all columns evenly.
                    int total = x.Edges.Count > 0 ? x.Edges[x.Edges.Count - 1] : 0;
                    if (total > 30000) for (int j = 0; j < x.Edges.Count; j++) x.Edges[j] = (int)(x.Edges[j] * 30000L / total);
                }
                else if (col < x.Cells.Count)
                {
                    int w = col < x.Edges.Count ? x.Edges[col] - (col > 0 ? x.Edges[col - 1] : 0) : 0;
                    x.Cells.RemoveAt(col); if (col < x.Edges.Count) x.Edges.RemoveAt(col);
                    for (int j = col; j < x.Edges.Count; j++) x.Edges[j] -= w;
                }
            }
            rows.RemoveAll(delegate(SafeRtf.TableRow x) { return x.Cells.Count == 0; });
            if (op == TableOp.AddColumn) { if (!left) col++; } else if (col > 0) col--;
        }
        if (rows.Count == 0) { SelectedText = ""; if (filtered) CountHidden(); return; }
        var b = new System.Text.StringBuilder(); foreach (var x in rows) b.Append(x.ToRtf());
        SelectedRtf = Wrap(new SafeRtf { Body = b.ToString() });
        GoTo(s.Start, row, col);
        if (filtered) { CountHidden(); Say(Lang.T("Filter removed, all rows are shown.")); }
    }

    // Writes the sum of the cells above into the current cell.
    public void SumColumn()
    {
        Spot s = FindTable(); if (s == null) { Say(Lang.T("Put the cursor in a table cell first.")); return; }
        string[] rows = s.Text.Substring(s.Start, s.End - s.Start).Split(new[] { "\uFFFB\r" }, StringSplitOptions.RemoveEmptyEntries);
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < s.Row; i++) { string[] c = rows[i].Substring(2).Split('\a'); if (s.Col < c.Length) sb.Append(c[s.Col]).Append('\n'); }
        string sum, avg; int n;
        if (!Calc.Stats(sb.ToString(), out sum, out avg, out n)) { Say(Lang.T("There are no numbers above this cell.")); return; }
        int a = SelectionStart; while (a > 0 && s.Text[a - 1] != '\a' && !(s.Text[a - 1] == '\r' && s.Text[a - 2] == '\uFFF9')) a--;
        Select(a, s.Text.IndexOf('\a', a) - a); SelectedText = sum;
    }

    // ---- paste ----
    public void SafePaste()
    {
        try { PasteData(Clipboard.GetDataObject()); }
        catch (Exception e) { Say(Lang.T("Paste failed: ") + e.Message); }
    }

    public void PasteData(IDataObject d)
    {
        if (d == null) return;
        if (d.GetDataPresent(DataFormats.Rtf))
        {
            string raw = d.GetData(DataFormats.Rtf) as string;
            if (raw != null && (raw.Contains("\\pict") || raw.Contains("\\trowd")))
            {
                SafeRtf r = SafeRtf.Parse(raw);
                if (r.Rich && !(r.Rows.Count > 0 && InTable)) { SelectedRtf = Wrap(r); return; }
            }
        }
        if (d.GetDataPresent(DataFormats.UnicodeText))
        {
            string t = d.GetData(DataFormats.UnicodeText) as string;
            if (!string.IsNullOrEmpty(t)) { SelectedText = t.Replace("\0", ""); return; }
        }
        var png = d.GetDataPresent("PNG") ? d.GetData("PNG") as Stream : null;
        if (png != null) { using (var im = Image.FromStream(png)) InsertImage(im); return; }
        var bmp = d.GetData(DataFormats.Bitmap, true) as Image;
        if (bmp != null) { using (bmp) InsertImage(bmp); return; }
        var files = d.GetData(DataFormats.FileDrop) as string[];
        if (files != null) foreach (string f in files) InsertImageFile(f);
    }

    public void InsertImageFile(string f)
    {
        string x = Path.GetExtension(f).ToLowerInvariant();
        if (Array.IndexOf(new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif" }, x) < 0) { Say(Lang.T("Skipped, not an image: ") + Path.GetFileName(f)); return; }
        byte[] b = File.ReadAllBytes(f);
        if (Antivirus.Scan(b, f) == ScanResult.Malware) { Say(Lang.T("BLOCKED by antivirus: ") + Path.GetFileName(f)); return; }
        using (var ms = new MemoryStream(b)) using (var im = Image.FromStream(ms)) InsertImage(im, Pictures.CleanJpeg(b, im));
    }

    // jpeg: the file as it is. Photos stored as PNG would be several times larger.
    public void InsertImage(Image im, byte[] jpeg = null)
    {
        byte[] data = jpeg;
        if (jpeg == null) using (var ms = new MemoryStream()) { im.Save(ms, ImageFormat.Png); data = ms.ToArray(); }
        // Shown at most as wide as the window; the full resolution stays in the file.
        double scale = Math.Min(1.0, Math.Max(200, ClientSize.Width - 30) / (double)im.Width), dpi;
        using (var g = CreateGraphics()) dpi = g.DpiX;
        int w = Math.Max(1, (int)(im.Width * scale * 1440 / dpi)), h = Math.Max(1, (int)(im.Height * scale * 1440 / dpi));
        SelectedRtf = Wrap(new SafeRtf { Body = SafeRtf.Picture(data, jpeg == null, im.Width, im.Height, w, h) });
    }
    void Say(string s) { if (Notice != null) Notice(s); }
}
