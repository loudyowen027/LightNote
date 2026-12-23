using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

// Mouse handling for tables and images: resize cursors, drag to resize, hover buttons, right-click menu, sort and filter.
public partial class Editor
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct RowParm { public byte cbRow, cbCell, Cells, Rows; public int Margin, Indent, Height; public uint Flags; public int Cp; public byte Level, ICell; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct CellParm { public int Width; public ushort F, Shading; public short L, T, R, B; public int CL, CT, CR, CB, Back, Fore; }
    [DllImport("user32.dll", EntryPoint = "SendMessage")] static extern IntPtr TableMessage(IntPtr h, int m, ref RowParm r, [In, Out] CellParm[] c);

    const int HiddenHeight = -10; // twips, exact: a filtered row collapses to a hairline but stays in the document
    static readonly Color Accent = Color.FromArgb(51, 153, 255);

    const int RowGrip = 4; // px on each side of a horizontal table line
    enum Kind { Column, Row, Image }
    class Hot
    {
        public Kind Kind; public Cursor Cursor; public Rectangle Box; // the table, or the image
        public int Cp, Col, Dx, Dy, Start, Size;                      // Start: mouse position, Size: twips at start
    }
    class Overlay : Control // never takes the mouse
    {
        public bool Grip;
        protected override void OnPaint(PaintEventArgs e) { if (Grip) using (var p = new Pen(Accent)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1); }
        public Overlay() { SetStyle(ControlStyles.Selectable, false); BackColor = Accent; Visible = false; }
        protected override void WndProc(ref Message m) { if (m.Msg == 0x84) m.Result = (IntPtr)(-1); else base.WndProc(ref m); }
    }

    public event Action AskTable;
    readonly Overlay[] lines = Array.ConvertAll(new[] { 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1 }, delegate(int i) { var o = new Overlay { Grip = i > 0 }; if (i > 0) o.BackColor = Color.White; return o; }); // 4 edges, 8 grips
    Label menuCol; int hoverTable = -1, hoverCol;
    Hot drag; Point dragAt; string rawCache; bool hinted;

    string RawCached() { return rawCache ?? (rawCache = Raw()); }
    double Scale_ { get { double dpi; using (var g = CreateGraphics()) dpi = g.DpiX; return dpi / 1440 * ZoomFactor; } }

    void InitGrid()
    {
        menuCol = Btn("\u25BE", delegate { Point p = PointToClient(Cursor.Position); GoTo(hoverTable, 0, hoverCol); FilterDialog(PointToScreen(p)); });
        var tip = new ToolTip(); tip.SetToolTip(menuCol, Lang.T("Sort / filter this column"));
        Disposed += delegate { tip.Dispose(); foreach (var l in lines) l.Dispose(); menuCol.Dispose(); };
        var menu = new ContextMenuStrip(); menu.Items.Add("-");
        menu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e) { FillMenu(menu); e.Cancel = false; };
        ContextMenuStrip = menu;
        TextChanged += delegate { HideHover(); };
        MouseLeave += delegate { if (!OverButton()) HideHover(); };
    }
    static Label Btn(string t, Action a)
    {
        var b = new Label { Text = t, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Visible = false, Cursor = Cursors.Hand, Font = new Font("Segoe UI", 8f, FontStyle.Bold), UseMnemonic = false };
        b.Click += delegate { a(); };
        return b;
    }
    void Over(Control c, Rectangle r) // r in editor coordinates
    {
        if (Parent == null) return;
        r.Intersect(ClientRectangle); if (r.Width <= 0 || r.Height <= 0) { c.Visible = false; return; }
        r.Offset(Location);
        if (c.Parent != Parent) Parent.Controls.Add(c);
        if (c.Bounds != r) c.Bounds = r;
        if (!c.Visible) { c.Visible = true; c.BringToFront(); }
    }
    bool OverButton() { Point p = Cursor.Position; return menuCol.Visible && menuCol.RectangleToScreen(menuCol.ClientRectangle).Contains(p); }
    void HideHover() { hoverTable = -1; if (menuCol == null) return; menuCol.Visible = false; if (drag == null) HideLines(); }
    void HideLines() { foreach (var l in lines) l.Visible = false; }
    void Frame(Rectangle r)
    {
        Over(lines[0], new Rectangle(r.Left, r.Top, r.Width, 2)); Over(lines[1], new Rectangle(r.Left, r.Bottom - 2, r.Width, 2));
        Over(lines[2], new Rectangle(r.Left, r.Top, 2, r.Height)); Over(lines[3], new Rectangle(r.Right - 2, r.Top, 2, r.Height));
        int n = 4, g = 8;
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++)
            if (i != 1 || j != 1) Over(lines[n++], new Rectangle(r.Left + (r.Width - g) * i / 2, r.Top + (r.Height - g) * j / 2, g, g));
    }

    // ---- geometry ----
    // The WinForms versions limit positions to Text.Length, which is shorter than the real document when it has tables.
    [DllImport("user32.dll", EntryPoint = "SendMessage")] static extern IntPtr PosMessage(IntPtr h, int m, ref Point p, IntPtr cp);
    [DllImport("user32.dll", EntryPoint = "SendMessage")] static extern IntPtr SelMessage(IntPtr h, int m, IntPtr w, ref Point range);
    public new Point GetPositionFromCharIndex(int cp) { var p = new Point(); PosMessage(Handle, 0xD6, ref p, (IntPtr)cp); return p; }
    public new void Select(int start, int length) { var r = new Point(start, start + length); SelMessage(Handle, 0x437, IntPtr.Zero, ref r); }
    public new int GetCharIndexFromPosition(Point p) { return (int)PosFromPoint(Handle, 0xD7, IntPtr.Zero, ref p); }
    [DllImport("user32.dll", EntryPoint = "SendMessage")] static extern IntPtr PosFromPoint(IntPtr h, int m, IntPtr w, ref Point p);
    public new void SelectAll() { Select(0, -1); }
    static StringComparison How(bool matchCase) { return matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase; }
    // Searches from the cursor and continues at the other end.
    public bool FindNext(string q, bool matchCase = false, bool back = false)
    {
        string t = RawCached(); int i, from = Math.Min(t.Length, SelectionStart + SelectionLength); var how = How(matchCase);
        if (q.Length == 0) return false;
        if (back)
        {
            int before = Math.Min(t.Length, SelectionStart);
            i = before > 0 ? t.LastIndexOf(q, before - 1, how) : -1; if (i < 0 && t.Length > 0) i = t.LastIndexOf(q, t.Length - 1, how);
        }
        else { i = t.IndexOf(q, from, how); if (i < 0) i = t.IndexOf(q, how); }
        if (i < 0) return false;
        Show(i, q.Length); return true;
    }
    public void Show(int at, int length)
    {
        int row = RowAt(RawCached(), at); if (row >= 0 && HiddenRows > 0 && IsHidden(row)) ShowAllRows();
        Select(at, length); ScrollToCaret();
    }
    // Replaces the selected match, then moves on. The first call only finds.
    public bool ReplaceNext(string q, string with, bool matchCase)
    {
        if (q.Length > 0 && SelectionLength == q.Length && string.Equals(SelectedText, q, How(matchCase))) SelectedText = with;
        return FindNext(q, matchCase);
    }
    public int ReplaceAll(string q, string with, bool matchCase)
    {
        string t = RawCached(); var at = new List<int>(); if (q.Length == 0) return 0;
        for (int i = t.IndexOf(q, How(matchCase)); i >= 0; i = t.IndexOf(q, i + q.Length, How(matchCase))) at.Add(i);
        if (at.Count == 0) return 0;
        bulk = true; Native.SendMessage(Handle, 0x0B, IntPtr.Zero, IntPtr.Zero);
        try
        {
            if (t.IndexOf('\uFFF9') < 0 && t.IndexOf('\uFFFC') < 0)
            {
                // Plain text: one edit, so one Ctrl+Z takes it all back.
                int a = at[0], z = at[at.Count - 1] + q.Length, p = a; var b = new StringBuilder();
                foreach (int i in at) { b.Append(t, p, i - p).Append(with); p = i + q.Length; }
                Select(a, z - a); SelectedText = b.ToString().Replace('\r', '\n');
            }
            else // from the end, so earlier positions stay valid and tables and images are not touched
                for (int i = at.Count - 1; i >= 0; i--) { Select(at[i], q.Length); SelectedText = with; }
            Select(at[0], 0);
        }
        finally { bulk = false; Native.SendMessage(Handle, 0x0B, (IntPtr)1, IntPtr.Zero); Invalidate(); base.OnSelectionChanged(EventArgs.Empty); }
        return at.Count;
    }

    // ---- lines and words. A table row counts as one line. Very long notes use the control's own (wrapped) lines. ----
    static bool LineEnd(string t, int i) { return t[i] == '\v' || t[i] == '\r' && (i == 0 || t[i - 1] != '\uFFF9'); }
    public void Position(out int line, out int col)
    {
        int p = SelectionStart; line = 1;
        if (TextLength > MaxHighlight) { line = GetLineFromCharIndex(p) + 1; col = p - GetFirstCharIndexOfCurrentLine() + 1; return; }
        string t = RawCached(); int start = 0; p = Math.Min(p, t.Length);
        for (int i = 0; i < p; i++) if (LineEnd(t, i)) { line++; start = i + 1; }
        col = p - start + 1;
    }
    public int LineCount
    {
        get
        {
            if (TextLength > MaxHighlight) return GetLineFromCharIndex(TextLength) + 1;
            string t = RawCached(); int n = 1; for (int i = 0; i < t.Length - 1; i++) if (LineEnd(t, i)) n++; // the last char is the control's own end mark
            return n;
        }
    }
    public void GoToLine(int line)
    {
        int at = 0;
        if (TextLength > MaxHighlight) at = Math.Max(0, GetFirstCharIndexFromLine(line - 1));
        else { string t = RawCached(); for (int i = 0; i < t.Length && line > 1; i++) if (LineEnd(t, i)) { line--; at = i + 1; } }
        Select(at, 0); ScrollToCaret(); Focus();
    }
    string counted; int words;
    public int Words // -1 for very long notes, to keep typing smooth
    {
        get
        {
            if (TextLength > MaxHighlight) return -1;
            string t = RawCached(); if ((object)t == (object)counted) return words;
            words = 0; bool inside = false;
            foreach (char c in t) { bool w = char.IsLetterOrDigit(c); if (w && !inside) words++; inside = w || inside && (c == '\'' || c == '\u2019' || c == '-' || c == '.' || c == ',' || c == '_'); }
            counted = t; return words;
        }
    }

    bool GetRow(int cp, out RowParm r, out CellParm[] c)
    {
        c = new CellParm[63];
        r = new RowParm { cbRow = (byte)Marshal.SizeOf(typeof(RowParm)), cbCell = (byte)Marshal.SizeOf(typeof(CellParm)), Cells = 63, Rows = 1, Cp = cp };
        return TableMessage(Handle, 0x400 + 265, ref r, c) == IntPtr.Zero && r.Cells > 0;
    }
    bool SetRow(ref RowParm r, CellParm[] c) { return TableMessage(Handle, 0x400 + 307, ref r, c) == IntPtr.Zero; }

    static int RowEnd(string t, int start) { int e = t.IndexOf('\uFFFB', start); return e < 0 ? t.Length : Math.Min(t.Length, e + 2); }
    static int TableStart(string t, int row) { while (row >= 2 && t[row - 1] == '\r' && t[row - 2] == '\uFFFB') { int a = t.LastIndexOf('\uFFF9', row - 2); if (a < 0) break; row = a; } return row; }
    static List<int> RowsOf(string t, int table)
    {
        var l = new List<int>(); int p = table;
        while (p < t.Length && t[p] == '\uFFF9') { l.Add(p); p = RowEnd(t, p); }
        return l;
    }
    static int RowAt(string t, int i)
    {
        if (t.Length == 0) return -1;
        i = Math.Max(0, Math.Min(i, t.Length - 1));
        int a = t.LastIndexOf('\uFFF9', i); return a >= 0 && i < RowEnd(t, a) ? a : -1;
    }
    static string[] CellsOf(string t, int row)
    {
        string s = t.Substring(row, RowEnd(t, row) - row); int e = s.LastIndexOf('\uFFFB');
        s = s.Substring(Math.Min(2, s.Length), Math.Max(0, (e < 0 ? s.Length : e) - 2));
        if (s.EndsWith("\a")) s = s.Substring(0, s.Length - 1);
        return s.Split('\a');
    }
    int Y(int cp) { return GetPositionFromCharIndex(cp).Y; }
    int RowBottom(string t, int row) { return Y(Math.Min(RowEnd(t, row), Math.Max(0, t.Length - 1))); }
    int[] EdgesPx(int row, RowParm r, CellParm[] c, double k)
    {
        var x = new int[r.Cells + 1]; double sum = 0; int left = GetPositionFromCharIndex(row + 2).X - (int)Math.Round(r.Margin * k);
        x[0] = left; for (int i = 0; i < r.Cells; i++) { sum += c[i].Width; x[i + 1] = left + (int)Math.Round(sum * k); }
        return x;
    }

    bool ImageBox(int i, out Rectangle b)
    {
        b = Rectangle.Empty; object ole; Native.SendMessage(Handle, 0x43C, IntPtr.Zero, out ole); ITextRange r = null;
        try
        {
            int x, y, x2, y2; r = ((ITextDocument)ole).Range(i, i + 1);
            r.GetPoint(32 | 256 | 512, out x, out y); r.GetPoint(8 | 256 | 512, out x2, out y2); // top left of start, bottom of end
            b = Rectangle.FromLTRB(x, y, x2, y2); return b.Width > 0 && b.Height > 0;
        }
        catch (COMException) { return false; }
        finally { if (r != null) Marshal.ReleaseComObject(r); Marshal.ReleaseComObject(ole); }
    }
    int ImageAt(string t, Point p, int grow, out Rectangle box)
    {
        box = Rectangle.Empty; int i = GetCharIndexFromPosition(p), i2 = grow == 0 ? i : GetCharIndexFromPosition(new Point(p.X - grow, p.Y - grow));
        foreach (int j in new[] { i, i - 1, i + 1, i2, i2 - 1 }) // i2: just outside the bottom or right edge the nearest char is another line
            if (j >= 0 && j < t.Length && t[j] == '\uFFFC' && ImageBox(j, out box) && Rectangle.Inflate(box, grow, grow).Contains(p)) return j;
        return -1;
    }

    Hot Find(Point p)
    {
        if (TextLength == 0 || !ClientRectangle.Contains(p)) return null;
        string t = RawCached(); Hot image = null;
        if (t.IndexOf('\uFFFC') >= 0)
        {
            Rectangle b; int i = ImageAt(t, p, 5, out b);
            if (i >= 0)
            {
                int m = Math.Min(10, Math.Min(b.Width, b.Height) / 4 + 1), dx = p.X >= b.Right - m ? 1 : p.X <= b.Left + m ? -1 : 0, dy = p.Y >= b.Bottom - m ? 1 : p.Y <= b.Top + m ? -1 : 0;
                if (dx != 0 || dy != 0)
                    image = new Hot { Kind = Kind.Image, Cp = i, Box = b, Dx = dx, Dy = dy, Cursor = dx == 0 ? Cursors.SizeNS : dy == 0 ? Cursors.SizeWE : dx == dy ? Cursors.SizeNWSE : Cursors.SizeNESW };
            }
        }
        // Just outside an image a table line wins, so a table directly above it stays adjustable.
        return image != null && image.Box.Contains(p) ? image : FindLine(t, p) ?? image;
    }
    Hot FindLine(string t, Point p)
    {
        if (t.IndexOf('\uFFF9') < 0) return null;
        int row = RowAt(t, GetCharIndexFromPosition(p));
        if (row < 0) row = RowAt(t, GetCharIndexFromPosition(new Point(p.X, Math.Max(0, p.Y - RowGrip - 1)))); // just below the last border
        RowParm r; CellParm[] c; if (row < 0 || !GetRow(row, out r, out c)) return null;
        double k = Scale_; int[] x = EdgesPx(row, r, c, k); int top = Y(row + 2), bottom = RowBottom(t, row);
        if (p.Y < top - RowGrip || p.Y > bottom + RowGrip) return null;
        // The top border of a row is the bottom border of the row above it.
        if (p.Y - top <= RowGrip && row >= 2 && t[row - 2] == '\uFFFB' && p.X > x[0] && !Array.Exists(x, delegate(int q) { return Math.Abs(p.X - q) <= 4; }))
        {
            int up = t.LastIndexOf('\uFFF9', row - 2); RowParm r2; CellParm[] c2;
            if (up >= 0 && GetRow(up, out r2, out c2) && r2.Height >= 0) { row = up; r = r2; c = c2; x = EdgesPx(row, r, c, k); top = Y(row + 2); bottom = RowBottom(t, row); }
        }
        for (int i = r.Cells; i > 0; i--)
            if (Math.Abs(p.X - x[i]) <= 4)
            {
                var rows = RowsOf(t, TableStart(t, row)); int a = Y(rows[0] + 2), z = RowBottom(t, rows[rows.Count - 1]);
                return new Hot { Kind = Kind.Column, Cursor = Cursors.SizeWE, Cp = row, Col = i - 1, Size = c[i - 1].Width, Box = Rectangle.FromLTRB(x[i - 1], a, x[i], z) };
            }
        if (p.X > x[0] && p.X < x[r.Cells] && Math.Abs(p.Y - bottom) <= RowGrip && r.Height >= 0)
            return new Hot { Kind = Kind.Row, Cursor = Cursors.SizeNS, Cp = row, Size = (int)((bottom - top) / k), Box = Rectangle.FromLTRB(x[0], top, x[r.Cells], bottom) };
        return null;
    }
    public Cursor CursorAt(Point p) { Hot h = Find(p); return h == null ? null : h.Cursor; }

    // ---- mouse ----
    public static Func<Point> MousePos = delegate { return Cursor.Position; }; // replaceable for tests
    static Point At(Message m) { long l = m.LParam.ToInt64(); return new Point((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF)); }
    bool Mouse(ref Message m)
    {
        if (drag == null && (m.Msg == 0x20 || m.Msg == 0x200) && SinceScroll < 150) return false; // no hover work while the content moves
        switch (m.Msg)
        {
            case 0x20: // set cursor
                if ((m.LParam.ToInt64() & 0xFFFF) != 1 || menuCol == null) return false;
                Point at = PointToClient(MousePos()); Hot h = drag ?? Find(at);
                bool hand = h == null && ClientRectangle.Contains(at) && (BoxAt(at) >= 0 || ModifierKeys == Keys.Control && UrlAt(at) != null); if (h == null && !hand) return false;
                Cursor.Current = hand ? Cursors.Hand : h.Cursor; m.Result = (IntPtr)1; return true;
            case 0x200:
                Point p = At(m);
                if (drag != null) { dragAt = p; ShowDrag(); return true; }
                if ((m.WParam.ToInt64() & 3) != 0) return false; // selecting text
                h = Find(p); Hover(p, h);
                if (h == null) return false;
                Cursor.Current = h.Cursor; return true;
            case 0x201:
                h = Find(At(m)); if (h == null) { HideHover(); return ClickExtra(At(m)); }
                Focus(); HideHover(); drag = h; dragAt = At(m); h.Start = h.Kind == Kind.Row ? dragAt.Y : dragAt.X; if (h.Kind == Kind.Image && h.Dx == 0) h.Start = dragAt.Y;
                Capture = true; ShowDrag(); return true;
            case 0x203:
                h = Find(At(m)); if (h == null) return ToggleBox(At(m)); // quick second click on a checkbox
                if (h.Kind == Kind.Column) AutoFit(h.Cp, h.Col);
                return true;
            case 0x202:
                if (drag == null) return false;
                h = drag; drag = null; Capture = false; HideLines(); dragAt = At(m);
                int now = h.Kind == Kind.Row || (h.Kind == Kind.Image && h.Dx == 0) ? dragAt.Y : dragAt.X;
                if (Math.Abs(now - h.Start) > 1) Apply(h);
                return true;
            case 0x215: CancelResize(); return false;
            case 0x204: // right click: act on what is under the mouse
                HideHover(); Focus(); p = At(m); Rectangle b; int i = ImageAt(RawCached(), p, 0, out b);
                if (i >= 0) { Select(i, 1); return true; }
                i = GetCharIndexFromPosition(p); if (i < SelectionStart || i >= SelectionStart + SelectionLength) Select(i, 0);
                return true;
        }
        return false;
    }
    public bool CancelResize() { if (drag == null) return false; drag = null; HideLines(); if (Capture) Capture = false; return true; }

    int NewTwips(Hot h)
    {
        double d = (h.Kind == Kind.Row ? dragAt.Y : dragAt.X) - h.Start;
        return Math.Max(h.Kind == Kind.Row ? 0 : 200, Math.Min(h.Kind == Kind.Row ? 15000 : 20000, h.Size + (int)Math.Round(d / Scale_)));
    }
    Size NewImage(Hot h) // proportional from every side
    {
        double w = h.Box.Width, r = w / h.Box.Height;
        double n = h.Dx != 0 ? w + (dragAt.X - h.Start) * h.Dx : w + (dragAt.Y - h.Start) * h.Dy * r;
        n = Math.Max(16, Math.Min(n, 20000 * Scale_)); return new Size((int)n, Math.Max(1, (int)(n / r)));
    }
    void ShowDrag()
    {
        Hot h = drag; Rectangle b = h.Box;
        if (h.Kind == Kind.Column) { int w = (int)Math.Round(NewTwips(h) * Scale_); Over(lines[0], new Rectangle(b.Left + w - 1, b.Top - 2, 2, b.Height + 4)); Say(Lang.T("Column width: ") + w + " px"); }
        else if (h.Kind == Kind.Row) { int w = (int)Math.Round(NewTwips(h) * Scale_); Over(lines[0], new Rectangle(b.Left, b.Top + w - 1, b.Width, 2)); Say(Lang.T("Row height: ") + w + " px"); }
        else { Size s = NewImage(h); Frame(new Rectangle(h.Dx < 0 ? b.Right - s.Width : b.Left, h.Dy < 0 ? b.Bottom - s.Height : b.Top, s.Width, s.Height)); Say(Lang.T("Image size: ") + s.Width + " x " + s.Height + " px"); }
    }
    void Apply(Hot h)
    {
        if (h.Kind == Kind.Column) SetColumn(h.Cp, h.Col, NewTwips(h));
        else if (h.Kind == Kind.Row) { RowParm r; CellParm[] c; if (GetRow(h.Cp, out r, out c)) { r.Height = NewTwips(h); r.Rows = 1; SetRow(ref r, c); Edited(); } }
        else ResizeImage(h.Cp, (int)(NewImage(h).Width / Scale_));
    }
    void Edited() { rawCache = null; if (!Modified) Modified = true; OnTextChanged(EventArgs.Empty); }

    void Hover(Point p, Hot h)
    {
        // Anywhere over an image: show the frame with its grips, so it is clear that it can be resized.
        Rectangle box; if (h != null && h.Kind == Kind.Image) Frame(h.Box);
        else if (RawCached().IndexOf('\uFFFC') >= 0 && ImageAt(RawCached(), p, 0, out box) >= 0) Frame(box);
        else if (lines[1].Visible) HideLines();
        if (h != null) { Say(h.Kind == Kind.Image ? Lang.T("Drag to resize the image") : h.Kind == Kind.Column ? Lang.T("Drag to change the column width, double-click to fit") : Lang.T("Drag to change the row height")); hinted = true; }
        else if (UrlAt(p) != null) { Say(Lang.T("Ctrl+click to open the link")); hinted = true; }
        else if (hinted) { hinted = false; base.OnSelectionChanged(EventArgs.Empty); } // status bar back to normal

        string t = RawCached(); if (t.IndexOf('\uFFF9') < 0) return;
        int row = RowAt(t, GetCharIndexFromPosition(p)), table = row >= 0 ? TableStart(t, row) : hoverTable; if (table < 0) return;
        var rows = RowsOf(t, table); RowParm r; CellParm[] c; if (rows.Count == 0 || !GetRow(table, out r, out c)) { HideHover(); return; }
        double k = Scale_; int[] x = EdgesPx(table, r, c, k); int top = Y(table + 2), head = RowBottom(t, table), end = RowBottom(t, rows[rows.Count - 1]), s = (int)(15 * k * 15);
        if (!Rectangle.FromLTRB(x[0] - 4, top - 4, x[r.Cells] + 4, end + 4).Contains(p)) { HideHover(); return; }
        hoverTable = table; hoverCol = 0; while (hoverCol < r.Cells - 1 && p.X > x[hoverCol + 1]) hoverCol++;
        menuCol.BackColor = Theme.Hover; menuCol.ForeColor = Theme.Fore;
        Over(menuCol, new Rectangle(x[hoverCol + 1] - s - 5, top + 1, s, Math.Max(8, Math.Min(s, head - top - 2))));
    }
    // ---- sizes ----
    public void SetColumn(int anyRow, int col, int twips)
    {
        string t = RawCached(); var rows = RowsOf(t, TableStart(t, anyRow)); RowParm r; CellParm[] c; if (rows.Count == 0) return;
        // Identical rows in one message (and one undo step); rows that differ keep their own height and borders.
        for (int i = 0; i < rows.Count; )
        {
            if (!GetRow(rows[i], out r, out c)) { i++; continue; }
            int n = 1; RowParm r2; CellParm[] c2;
            while (n < 200 && i + n < rows.Count && GetRow(rows[i + n], out r2, out c2) && r2.Height == r.Height && Same(c, c2, r.Cells, r2.Cells)) n++;
            if (col < r.Cells) { c[col].Width = twips; r.Rows = (byte)n; SetRow(ref r, c); }
            i += n;
        }
        Edited();
    }
    static bool Same(CellParm[] a, CellParm[] b, int n, int m) { if (n != m) return false; for (int i = 0; i < n; i++) if (!a[i].Equals(b[i])) return false; return true; }

    void AutoFit(int row, int col)
    {
        string t = RawCached(); int w = 0;
        foreach (int r in RowsOf(t, TableStart(t, row)))
        {
            string[] c = CellsOf(t, r); if (col >= c.Length) continue;
            foreach (string l in c[col].Split('\r', '\v')) if (l.Length < 500) w = Math.Max(w, TextRenderer.MeasureText(l, Font, Size.Empty, TextFormatFlags.NoPrefix).Width);
        }
        double dpi; using (var g = CreateGraphics()) dpi = g.DpiX;
        SetColumn(row, col, Math.Max(500, Math.Min(12000, (int)(w * 1440 / dpi) + 240)));
    }

    public void ResizeImage(int cp, int twips)
    {
        int at = SelectionStart; Select(cp, 1);
        string body = SafeRtf.Parse(SelectedRtf).Body; int a = body.IndexOf("{\\pict", StringComparison.Ordinal), z = a < 0 ? -1 : body.IndexOf('}', a);
        if (z < 0) { Select(at, 0); return; }
        string pic = body.Substring(a, z - a + 1); var m = Regex.Match(pic, @"\\picwgoal(\d+)\\pichgoal(\d+)"); if (!m.Success) return;
        double w = int.Parse(m.Groups[1].Value), h = int.Parse(m.Groups[2].Value); twips = Math.Max(150, Math.Min(30000, twips));
        pic = pic.Remove(m.Index, m.Length).Insert(m.Index, "\\picwgoal" + twips + "\\pichgoal" + Math.Max(15, (int)(twips * h / w)));
        SelectedRtf = Wrap(new SafeRtf { Body = pic }); Select(cp, 1);
    }
    void ImagePercent(int cp, double f)
    {
        Select(cp, 1); var m = Regex.Match(SafeRtf.Parse(SelectedRtf).Body, @"\\picw(\d+)"); if (!m.Success) return;
        double dpi; using (var g = CreateGraphics()) dpi = g.DpiX;
        ResizeImage(cp, f > 0 ? (int)(int.Parse(m.Groups[1].Value) * 1440 / dpi * f) : (int)((ClientSize.Width - 30) / Scale_));
    }

    // ---- sort and filter ----
    static readonly Regex Cmp = new Regex(@"^\s*(>=|<=|>|<|=)\s*(-?[\d.,]+)\s*$");
    static bool Num(string s, out decimal v) { s = Regex.Replace(s.Trim(), @"^(Rp\.?|\$)\s*", "", RegexOptions.IgnoreCase); v = 0; return Regex.IsMatch(s, @"^-?\d[\d.,]*$") && Calc.Number(s, new Calc.Style(), out v); }
    public static bool Matches(string value, string query)
    {
        Match m = Cmp.Match(query); decimal a, b;
        if (!m.Success || !Num(m.Groups[2].Value, out b)) return value.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
        if (!Num(value, out a)) return false;
        switch (m.Groups[1].Value) { case ">": return a > b; case "<": return a < b; case ">=": return a >= b; case "<=": return a <= b; default: return a == b; }
    }
    public static string Clean(string cell) { return cell.Replace('\r', ' ').Replace('\v', ' ').Trim(); }

    bool IsHidden(int row) { RowParm r; CellParm[] c; return GetRow(row, out r, out c) && r.Height < 0; }
    void Collapse(int row, bool hide)
    {
        RowParm r; CellParm[] c; if (!GetRow(row, out r, out c) || (r.Height < 0) == hide) return;
        r.Height = hide ? HiddenHeight : 0; r.Rows = 1;
        for (int i = 0; i < r.Cells; i++)
        {
            c[i].L = c[i].T = c[i].R = c[i].B = (short)(hide ? 0 : 10);
            c[i].CL = c[i].CT = c[i].CR = c[i].CB = 0x808080;
        }
        SetRow(ref r, c);
    }
    public int HiddenRows; // rows currently filtered out, all tables
    void CountHidden()
    {
        HiddenRows = 0; string t = RawCached();
        for (int p = t.IndexOf('\uFFF9'); p >= 0; p = t.IndexOf('\uFFF9', p + 1)) if (IsHidden(p)) HiddenRows++;
        base.OnSelectionChanged(EventArgs.Empty);
    }

    // Only the view changes: nothing is removed, saving and backups always contain every row. The first row is the header.
    public void Filter(int col, Predicate<string> keep)
    {
        Spot s = FindTable(); if (s == null) { Say(Lang.T("Put the cursor inside a table first.")); return; }
        string t = RawCached(); var rows = RowsOf(t, s.Start);
        Native.SendMessage(Handle, 0x0B, IntPtr.Zero, IntPtr.Zero);
        try
        {
            Quietly(delegate
            {
                for (int i = 1; i < rows.Count; i++) { string[] c = CellsOf(t, rows[i]); if (!keep(Clean(col < c.Length ? c[col] : ""))) Collapse(rows[i], true); }
            });
        }
        finally { Native.SendMessage(Handle, 0x0B, (IntPtr)1, IntPtr.Zero); Invalidate(); Update(); }
        GoTo(s.Start, 0, col); CountHidden();
    }
    public void ShowAllRows()
    {
        string t = RawCached();
        Native.SendMessage(Handle, 0x0B, IntPtr.Zero, IntPtr.Zero);
        try { Quietly(delegate { for (int p = t.IndexOf('\uFFF9'); p >= 0; p = t.IndexOf('\uFFF9', p + 1)) Collapse(p, false); }); }
        finally { Native.SendMessage(Handle, 0x0B, (IntPtr)1, IntPtr.Zero); Invalidate(); Update(); }
        CountHidden();
    }
    // The caret must not end up typing in a row nobody can see.
    void SkipHidden(bool up)
    {
        if (HiddenRows == 0) return;
        string t = RawCached(); int row = RowAt(t, SelectionStart); if (row < 0 || SelectionLength > 0 || !IsHidden(row)) return;
        while (row >= 0 && IsHidden(row))
        {
            int n = up ? (row >= 2 && t[row - 2] == '\uFFFB' ? t.LastIndexOf('\uFFF9', row - 2) : -1) : RowEnd(t, row);
            if (!up && (n >= t.Length || t[n] != '\uFFF9')) { Select(Math.Min(n, t.Length), 0); return; }
            row = n;
        }
        if (row >= 0) Select(row + 2, 0);
    }

    public void Sort(int col, bool descending)
    {
        Spot s = FindTable(); if (s == null) { Say(Lang.T("Put the cursor inside a table first.")); return; }
        var starts = RowsOf(s.Text, s.Start); Select(s.Start, s.End - s.Start); var rows = SafeRtf.Parse(SelectedRtf).Rows;
        if (rows.Count != starts.Count || rows.Count < 3) { GoTo(s.Start, 0, col); return; }
        var idx = new List<int>(); var key = new string[rows.Count]; var num = new decimal[rows.Count]; var isNum = new bool[rows.Count];
        for (int i = 1; i < rows.Count; i++) { string[] c = CellsOf(s.Text, starts[i]); key[i] = Clean(col < c.Length ? c[col] : ""); isNum[i] = Num(key[i], out num[i]); idx.Add(i); }
        idx.Sort(delegate(int a, int b)
        {
            if ((key[a].Length == 0) != (key[b].Length == 0)) return key[a].Length == 0 ? 1 : -1; // blanks last, like Excel
            int d = isNum[a] && isNum[b] ? num[a].CompareTo(num[b]) : isNum[a] != isNum[b] ? (isNum[a] ? -1 : 1) : string.Compare(key[a], key[b], StringComparison.CurrentCultureIgnoreCase);
            if (descending) d = -d; return d != 0 ? d : a.CompareTo(b);
        });
        var o = new StringBuilder(rows[0].ToRtf()); foreach (int i in idx) o.Append(rows[i].ToRtf());
        SelectedRtf = Wrap(new SafeRtf { Body = o.ToString() });
        bool had = HiddenRows > 0; GoTo(s.Start, 0, col); CountHidden(); if (had && HiddenRows == 0) Say(Lang.T("Sorted. Filter removed, all rows are shown."));
    }

    void FilterDialog(Point at)
    {
        Spot s = FindTable(); if (s == null) return;
        string t = RawCached(); var rows = RowsOf(t, s.Start); int col = s.Col; var values = new List<string>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] head = CellsOf(t, rows[0]);
        for (int i = 1; i < rows.Count; i++) { if (IsHidden(rows[i])) continue; string[] c = CellsOf(t, rows[i]); string v = Clean(col < c.Length ? c[col] : ""); if (seen.Add(v)) values.Add(v); }
        using (var d = new FilterForm(Theme, col < head.Length ? Clean(head[col]) : "", values))
        {
            Rectangle wa = Screen.FromPoint(at).WorkingArea; d.StartPosition = FormStartPosition.Manual;
            d.Location = new Point(Math.Max(wa.Left, Math.Min(at.X, wa.Right - d.Width)), Math.Max(wa.Top, Math.Min(at.Y, wa.Bottom - d.Height)));
            DialogResult r = d.ShowDialog(FindForm());
            if (r == DialogResult.OK) { var keep = d.Keep; Filter(col, delegate(string v) { return keep.Contains(v); }); }
            else if (r == DialogResult.Retry) ShowAllRows();
            else if (r == DialogResult.Yes || r == DialogResult.No) Sort(col, r == DialogResult.No);
        }
        Focus();
    }

    // ---- right-click menu ----
    static ToolStripMenuItem Add(ToolStripItemCollection to, string text, string keys, bool on, Action a)
    {
        var i = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = keys, Enabled = on }; if (a != null) i.Click += delegate { a(); };
        to.Add(i); return i;
    }
    public void FillMenu(ContextMenuStrip m)
    {
        while (m.Items.Count > 0) m.Items[0].Dispose();
        m.Renderer = new MenuRenderer(Theme); var q = m.Items; bool sel = SelectionLength > 0; Spot s = FindTable();
        Add(q, "Undo", "Ctrl+Z", CanUndo, Undo); Add(q, "Redo", "Ctrl+Y", CanRedo, Redo); q.Add(new ToolStripSeparator());
        Add(q, "Cut", "Ctrl+X", sel, Cut); Add(q, "Copy", "Ctrl+C", sel, Copy); Add(q, "Paste", "Ctrl+V", true, SafePaste); Add(q, Lang.T("Delete"), "Del", sel, delegate { SelectedText = ""; });
        Add(q, Lang.T("Select all"), "Ctrl+A", TextLength > 0, SelectAll);
        string url = UrlAt(SelectionStart); if (url != null) Add(q, Lang.T("Open link"), "Ctrl+Click", true, delegate { OpenUrl(url); });
        Add(q, Lang.T("Checklist"), "Ctrl+Shift+C", true, Checklist);
        string t = RawCached(); int at = SelectionStart;
        if (SelectionLength == 1 && at < t.Length && t[at] == '\uFFFC')
        {
            q.Add(new ToolStripSeparator()); var im = Add(q, Lang.T("Image size"), "", true, null);
            foreach (int p in new[] { 25, 50, 75, 100 }) { int f = p; Add(im.DropDownItems, p + "%", "", true, delegate { ImagePercent(at, f / 100.0); }); }
            Add(im.DropDownItems, Lang.T("Fit window width"), "", true, delegate { ImagePercent(at, 0); });
        }
        q.Add(new ToolStripSeparator());
        if (s != null)
        {
            int n = s.LastRow - s.Row + 1;
            Add(q, Lang.T("Insert rows above..."), "", true, delegate { AskInsert(TableOp.AddRowAbove); }); Add(q, Lang.T("Insert rows below..."), "", true, delegate { AskInsert(TableOp.AddRow); });
            Add(q, Lang.T("Insert columns left..."), "", true, delegate { AskInsert(TableOp.AddColumnLeft); }); Add(q, Lang.T("Insert columns right..."), "", true, delegate { AskInsert(TableOp.AddColumn); });
            Add(q, n > 1 ? Lang.T("Delete ") + n + Lang.T(" rows") : Lang.T("Delete row"), "", true, delegate { EditTable(TableOp.DeleteRow); }); Add(q, Lang.T("Delete column"), "", true, delegate { EditTable(TableOp.DeleteColumn); }); Add(q, Lang.T("Delete table"), "", true, delegate { EditTable(TableOp.DeleteTable); });
            q.Add(new ToolStripSeparator());
            Add(q, Lang.T("Sort A \u2192 Z / smallest first"), "", true, delegate { Sort(s.Col, false); }); Add(q, Lang.T("Sort Z \u2192 A / largest first"), "", true, delegate { Sort(s.Col, true); });
            Add(q, Lang.T("Filter this column..."), "", true, delegate { FilterDialog(Cursor.Position); });
            if (HiddenRows > 0) Add(q, Lang.T("Show all rows"), "", true, ShowAllRows);
            Add(q, Lang.T("Sum the numbers above"), "Ctrl+Alt+S", true, SumColumn);
        }
        else Add(q, sel && SelectedText.IndexOf('\t') >= 0 ? Lang.T("Convert to table") : Lang.T("Insert table..."), "Ctrl+Alt+T", true, delegate { if (AskTable != null) AskTable(); });
    }
    void AskInsert(TableOp op)
    {
        bool row = op == TableOp.AddRow || op == TableOp.AddRowAbove; Spot s = FindTable(); if (s == null) return;
        int max = row ? MaxInsertRows : MaxColumns - CellsOf(s.Text, RowAt(s.Text, SelectionStart)).Length;
        if (max < 1) { Say(Lang.T("The table has reached the limit of ") + MaxColumns + Lang.T(" columns.")); return; }
        string where = op == TableOp.AddRow ? Lang.T("below") : op == TableOp.AddRowAbove ? Lang.T("above") : op == TableOp.AddColumn ? Lang.T("right") : Lang.T("left");
        using (var d = new CountForm(Theme, Lang.T("Insert ") + (row ? Lang.T("rows ") : Lang.T("columns ")) + where, row ? Lang.T("Number of rows") : Lang.T("Number of columns"), max))
        {
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea; d.StartPosition = FormStartPosition.Manual;
            d.Location = new Point(Math.Max(wa.Left, Math.Min(Cursor.Position.X, wa.Right - d.Width)), Math.Max(wa.Top, Math.Min(Cursor.Position.Y, wa.Bottom - d.Height)));
            if (d.ShowDialog(FindForm()) == DialogResult.OK) EditTable(op, d.Count);
        }
        Focus();
    }
    public void FilterHere() { if (FindTable() == null) Say(Lang.T("Put the cursor inside a table first.")); else FilterDialog(PointToScreen(GetPositionFromCharIndex(SelectionStart))); }
    public void SortHere(bool desc) { Spot s = FindTable(); if (s == null) Say(Lang.T("Put the cursor inside a table first.")); else Sort(s.Col, desc); }
}

public class CountForm : Form
{
    readonly NumericUpDown n = new NumericUpDown { Left = 120, Top = 12, Width = 70, Minimum = 1, Value = 1 };
    public int Count { get { return (int)n.Value; } set { n.Value = value; } }
    public CountForm(Theme t, string title, string label, int max, string button = null)
    {
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Segoe UI", 9f);
        Text = title; FormBorderStyle = FormBorderStyle.FixedToolWindow; ShowInTaskbar = false; ClientSize = new Size(204, 82); BackColor = t.Bar; ForeColor = t.Fore;
        n.Maximum = max; n.BackColor = t.Back; n.ForeColor = t.Fore;
        var ok = new Button { Text = button ?? Lang.T("Insert"), Left = 100, Top = 46, Width = 90, Height = 26, DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat }; ok.FlatAppearance.BorderColor = t.Hover;
        Controls.AddRange(new Control[] { new Label { Text = label, Left = 12, Top = 15, AutoSize = true }, n, ok }); AcceptButton = ok;
        KeyPreview = true; KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
        Shown += delegate { n.Focus(); n.Select(0, 9); }; // type the number right away
    }
}

public class FilterForm : Form
{
    readonly TextBox find = new TextBox { Left = 10, Top = 92, Width = 220, BorderStyle = BorderStyle.FixedSingle };
    readonly CheckBox all = new CheckBox { Left = 13, Top = 120, Width = 217, Text = Lang.T("(Select all)"), Checked = true };
    readonly CheckedListBox list = new CheckedListBox { Left = 10, Top = 144, Width = 220, Height = 170, CheckOnClick = true, BorderStyle = BorderStyle.None, IntegralHeight = false };
    readonly List<string> values; readonly HashSet<string> on = new HashSet<string>(StringComparer.OrdinalIgnoreCase); bool busy;
    static string Blank { get { return Lang.T("(Blank)"); } }
    public HashSet<string> Keep
    {
        get { var k = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (string v in values) if (on.Contains(v) && Hit(v)) k.Add(v); return k; }
    }
    public FilterForm(Theme t, string title, List<string> v)
    {
        values = v; foreach (string x in v) on.Add(x);
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Segoe UI", 9f);
        Text = "Filter" + (title.Length > 0 ? ": " + title : ""); FormBorderStyle = FormBorderStyle.FixedToolWindow; ShowInTaskbar = false; ClientSize = new Size(240, 356);
        BackColor = t.Bar; ForeColor = t.Fore; find.BackColor = list.BackColor = t.Back; find.ForeColor = list.ForeColor = t.Fore;
        Button ok = B(t, Lang.T("Apply"), 126, 322, 104, DialogResult.OK), reset = B(t, Lang.T("Show all"), 10, 322, 110, DialogResult.Retry);
        Controls.AddRange(new Control[] { B(t, Lang.T("Sort A \u2192 Z / smallest first"), 10, 8, 220, DialogResult.Yes), B(t, Lang.T("Sort Z \u2192 A / largest first"), 10, 38, 220, DialogResult.No),
            new Label { Text = Lang.T("Search, or numbers: >100, <=50"), Left = 10, Top = 72, AutoSize = true }, find, all, list, reset, ok });
        AcceptButton = ok; Shown += delegate { find.Focus(); };
        KeyPreview = true; KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
        find.TextChanged += delegate { Fill(); };
        list.ItemCheck += delegate(object s, ItemCheckEventArgs e)
        {
            if (busy) return; string x = shown[e.Index]; if (e.NewValue == CheckState.Checked) on.Add(x); else on.Remove(x);
            busy = true; all.Checked = shown.TrueForAll(on.Contains); busy = false;
        };
        all.CheckedChanged += delegate { if (busy) return; foreach (string x in shown) if (all.Checked) on.Add(x); else on.Remove(x); Fill(); };
        Fill();
    }
    static Button B(Theme t, string s, int x, int y, int w, DialogResult r) { var b = new Button { Text = s, Left = x, Top = y, Width = w, Height = 26, DialogResult = r, FlatStyle = FlatStyle.Flat, BackColor = t.Bar, ForeColor = t.Fore }; b.FlatAppearance.BorderColor = t.Hover; return b; }
    List<string> shown = new List<string>();
    bool Hit(string v) { return find.Text.Trim().Length == 0 || Editor.Matches(v, find.Text); }
    void Fill()
    {
        busy = true; list.BeginUpdate(); list.Items.Clear(); shown = values.FindAll(Hit);
        foreach (string v in shown) list.Items.Add(v.Length == 0 ? Blank : v, on.Contains(v));
        all.Checked = shown.TrueForAll(on.Contains); list.EndUpdate(); busy = false;
    }
    public void Search(string q) { find.Text = q; }
}
