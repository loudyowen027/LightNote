using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

// The label that follows the mouse while a tab is dragged out of its window.
class Ghost : Form
{
    readonly Label l = new Label { AutoSize = true, Padding = new Padding(8, 5, 8, 5), UseMnemonic = false };
    public Ghost() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true; Opacity = 0.9; AutoSize = true; Font = new Font("Segoe UI", 9f); Controls.Add(l); }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var c = base.CreateParams; c.ExStyle |= 0x08000000 | 0x20 | 0x80; return c; } } // no activate, click-through, tool window
    public void Follow(Point p, string text, Theme t) { l.Text = text; BackColor = t.Hover; ForeColor = t.Fore; Location = new Point(p.X + 14, p.Y + 14); if (!Visible) Show(); Update(); }
}

public class MainForm : Form
{
    readonly Workspace ws;
    readonly List<Doc> docs = new List<Doc>();
    Doc cur;
    public List<Doc> Docs { get { return docs; } }
    public Doc Current { get { return cur; } }
    public Editor Ed { get { return cur.Ed; } }
    public int TabCount { get { return docs.Count; } }

    readonly MenuStrip menu = new MenuStrip();
    readonly TabStrip tabs = new TabStrip();
    readonly Panel pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 6, 0, 0) };
    readonly Panel findBar = new Panel { Dock = DockStyle.Bottom, Height = 34, Visible = false };
    readonly TextBox findBox = new TextBox { Left = 10, Top = 5, Width = 280, BorderStyle = BorderStyle.FixedSingle };
    readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 24, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0), AutoEllipsis = true, UseMnemonic = false };
    readonly List<ToolStripMenuItem> themeItems = new List<ToolStripMenuItem>();
    readonly MemoryPanel memory;
    ToolStripMenuItem wrapItem, calcItem, langMenu; Ghost ghost;
    const string Filter = "Semua catatan|*.txt;*.rtf;*.md;*.log;*.csv;*.json;*.xml;*.ini|Kode|*.cs;*.js;*.ts;*.py;*.java;*.c;*.cpp;*.h;*.go;*.rs;*.php;*.html;*.css;*.sql;*.sh;*.ps1;*.bat;*.yml;*.yaml|Semua file|*.*";
    const long MaxFile = 100L * 1024 * 1024;

    static readonly Icon AppIcon = LoadIcon();
    static Icon LoadIcon()
    {
        using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("LightNote.ico")) return s == null ? SystemIcons.Application : new Icon(s);
    }

    public MainForm(Workspace w)
    {
        ws = w; memory = new MemoryPanel(ws.Memory);
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9f); ClientSize = new Size(900, 600); StartPosition = FormStartPosition.CenterScreen;
        Icon = AppIcon;

        var file = AddMenu("&File");
        Item(file, "&New Tab", Keys.Control | Keys.N, delegate { NewTab(); });
        Item(file, "&Open...", Keys.Control | Keys.O, delegate { OpenDialog(); });
        Item(file, "&Save", Keys.Control | Keys.S, delegate { Save(false); });
        Item(file, "Save &As...", Keys.Control | Keys.Shift | Keys.S, delegate { Save(true); });
        Item(file, "&Close Tab", Keys.Control | Keys.W, delegate { CloseTab(docs.IndexOf(cur), false); });
        Item(file, "Pindah Tab ke &Window Baru", Keys.Control | Keys.Shift | Keys.N, delegate { if (docs.Count > 1) ws.MoveToNewWindow(cur, null); else Say("Tab ini sudah sendirian di window ini."); });
        file.DropDownItems.Add(new ToolStripSeparator());
        Item(file, "E&xit", Keys.None, delegate { ws.Exit(); });

        var edit = AddMenu("&Edit");
        Hint(edit, "&Undo", "Ctrl+Z", delegate { Ed.Undo(); });
        Hint(edit, "&Redo", "Ctrl+Y", delegate { Ed.Redo(); });
        edit.DropDownItems.Add(new ToolStripSeparator());
        Hint(edit, "Cu&t", "Ctrl+X", delegate { Ed.Cut(); });
        Hint(edit, "&Copy", "Ctrl+C", delegate { Ed.Copy(); });
        Hint(edit, "&Paste (teks / gambar)", "Ctrl+V", delegate { Ed.SafePaste(); });
        Hint(edit, "Select &All", "Ctrl+A", delegate { Ed.SelectAll(); });
        edit.DropDownItems.Add(new ToolStripSeparator());
        Item(edit, "Insert &Image...", Keys.Control | Keys.Shift | Keys.I, delegate { ImageDialog(); });
        Item(edit, "&Find...", Keys.Control | Keys.F, delegate { ShowFind(); });
        Item(edit, "Find &Next", Keys.F3, delegate { FindNext(); });

        var view = AddMenu("&View");
        for (int i = 0; i < Theme.All.Length; i++)
        {
            Theme t = Theme.All[i];
            themeItems.Add(Item(view, "Background: " + t.Name, Keys.Control | (Keys)((int)Keys.D1 + i), delegate { ws.Theme = t; ws.SettingsChanged(); }));
        }
        view.DropDownItems.Add(new ToolStripSeparator());
        wrapItem = Item(view, "&Word Wrap", Keys.Alt | Keys.Z, delegate { ws.Wrap = !ws.Wrap; ws.SettingsChanged(); });
        langMenu = new ToolStripMenuItem("Warna &kode"); view.DropDownItems.Add(langMenu);
        LangItem("Otomatis", ""); LangItem("Mati", "off"); langMenu.DropDownItems.Add(new ToolStripSeparator());
        foreach (var l in Syntax.All) LangItem(l.Name, l.Name);
        langMenu.DropDownOpening += delegate { foreach (ToolStripItem i in langMenu.DropDownItems) { var m = i as ToolStripMenuItem; if (m != null) m.Checked = (string)m.Tag == Ed.LangMode; } };
        Item(view, "&Font...", Keys.None, delegate { FontDialog(); });
        view.DropDownItems.Add(new ToolStripSeparator());
        Hint(view, "Tab &berikutnya", "Ctrl+Tab", delegate { Step(1); });
        Hint(view, "Tab &sebelumnya", "Ctrl+Shift+Tab", delegate { Step(-1); });

        var table = AddMenu("&Tabel");
        Item(table, "&Buat tabel / kolom...", Keys.Control | Keys.Alt | Keys.T, delegate { TableDialog(); });
        table.DropDownItems.Add(new ToolStripSeparator());
        Item(table, "Tambah b&aris di bawah", Keys.Control | Keys.Alt | Keys.Down, delegate { Ed.EditTable(Editor.TableOp.AddRow); });
        Item(table, "Tambah &kolom di kanan", Keys.Control | Keys.Alt | Keys.Right, delegate { Ed.EditTable(Editor.TableOp.AddColumn); });
        Item(table, "Hapus baris ini", Keys.None, delegate { Ed.EditTable(Editor.TableOp.DeleteRow); });
        Item(table, "Hapus kolom ini", Keys.None, delegate { Ed.EditTable(Editor.TableOp.DeleteColumn); });
        Item(table, "Hapus tabel", Keys.None, delegate { Ed.EditTable(Editor.TableOp.DeleteTable); });
        table.DropDownItems.Add(new ToolStripSeparator());
        Item(table, "Urutkan A \u2192 Z", Keys.None, delegate { Ed.SortHere(false); });
        Item(table, "Urutkan Z \u2192 A", Keys.None, delegate { Ed.SortHere(true); });
        Item(table, "&Filter kolom ini...", Keys.Control | Keys.Shift | Keys.L, delegate { Ed.FilterHere(); });
        Item(table, "Tampilkan semua baris", Keys.None, delegate { Ed.ShowAllRows(); });
        table.DropDownItems.Add(new ToolStripSeparator());
        Item(table, "&Jumlahkan angka di atas", Keys.Control | Keys.Alt | Keys.S, delegate { Ed.SumColumn(); });
        calcItem = Item(table, "Hitung &otomatis saat ketik =", Keys.None, delegate { ws.AutoCalc = !ws.AutoCalc; ws.SettingsChanged(); });

        var mem = AddMenu("&Memory");
        Item(mem, "&Buka / tutup Memory", Keys.Control | Keys.M, delegate { ToggleMemory(); });
        Item(mem, "&Simpan teks terpilih...", Keys.Control | Keys.Shift | Keys.M, delegate { memory.AddNew(Ed.SelectedText); });
        if (Vault.Portable) Item(mem, "Ganti &password portable...", Keys.None, delegate { ws.ChangePassword(this); });
        memory.Insert += delegate(MemoryItem i) { Ed.SelectedText = i.Text; Ed.Focus(); };
        memory.CopyItem += delegate(MemoryItem i)
        {
            try { ws.CopyMemory(i); Say(i.Secret ? "\"" + i.Name + "\" di-copy. Clipboard dikosongkan 30 detik lagi." : "\"" + i.Name + "\" di-copy."); }
            catch (Exception e) { Say("Copy gagal: " + e.Message); }
        };
        memory.Leave2 += delegate { Ed.Focus(); };

        findBar.Controls.Add(findBox);
        findBar.Controls.Add(new Label { Text = "Enter = cari berikutnya, Esc = tutup", Left = 300, Top = 8, AutoSize = true });
        findBox.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { FindNext(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape) { findBar.Visible = false; Ed.Focus(); e.SuppressKeyPress = true; }
        };

        tabs.Count = delegate { return docs.Count; };
        tabs.Title = delegate(int i) { return docs[i].Title; };
        tabs.Dirty = delegate(int i) { return docs[i].Ed.Modified; };
        tabs.Picked += delegate(int i) { ShowDoc(docs[i]); };
        tabs.CloseClicked += delegate(int i) { CloseTab(i, false); };
        tabs.NewClicked += NewTab;
        tabs.Moved += delegate(int a, int b) { Doc d = docs[a]; docs.RemoveAt(a); docs.Insert(b, d); tabs.Show(docs.IndexOf(cur)); ws.Touch(); };
        tabs.TearMove += delegate(int i, Point p)
        {
            if (ghost == null) ghost = new Ghost();
            MainForm t = ws.WindowAt(p);
            ghost.Follow(p, docs[i].Title + (t != null && t != this ? "  \u2192 jadi tab di sini" : docs.Count > 1 ? "  \u2192 window baru" : "  \u2192 pindah window"), ws.Theme);
        };
        tabs.TearEnd += delegate { if (ghost != null) { ghost.Dispose(); ghost = null; } };
        // Posted: dropping the last tab closes this window, which must not happen inside its own mouse event.
        tabs.TearDrop += delegate(int i, Point p) { Doc d = docs[i]; BeginInvoke((Action)delegate { Drop(d, p); }); };

        Controls.Add(pad); Controls.Add(memory); Controls.Add(findBar); Controls.Add(status); Controls.Add(tabs); Controls.Add(menu);
        MainMenuStrip = menu;

        FormClosing += OnClosingForm;
        Shown += delegate { if (cur != null) Ed.Focus(); };
        ResizeEnd += delegate { ws.Touch(); };
    }

    void LangItem(string text, string mode)
    {
        langMenu.DropDownItems.Add(new ToolStripMenuItem(text, null, delegate { Ed.LangMode = mode; Ed.Highlight(); ws.Touch(); }) { Tag = mode });
    }
    public void Say(string s) { status.Text = s; }
    public void Place(Rectangle r, bool max)
    {
        bool seen = false; foreach (Screen s in Screen.AllScreens) { Rectangle x = Rectangle.Intersect(s.WorkingArea, r); if (x.Width > 80 && x.Height > 40) seen = true; }
        if (seen && r.Width >= 200 && r.Height >= 120) { StartPosition = FormStartPosition.Manual; Bounds = r; Load += delegate { Bounds = r; if (max) WindowState = FormWindowState.Maximized; }; }
    }

    ToolStripMenuItem AddMenu(string t) { var m = new ToolStripMenuItem(t); menu.Items.Add(m); return m; }
    static ToolStripMenuItem Item(ToolStripMenuItem p, string t, Keys k, EventHandler h)
    {
        var m = new ToolStripMenuItem(t, null, h); if (k != Keys.None) m.ShortcutKeys = k;
        p.DropDownItems.Add(m); return m;
    }
    static void Hint(ToolStripMenuItem p, string t, string k, EventHandler h)
    {
        p.DropDownItems.Add(new ToolStripMenuItem(t, null, h) { ShortcutKeyDisplayString = k });
    }

    // ---- tabs ----
    protected override bool ProcessCmdKey(ref Message m, Keys k)
    {
        if (k == Keys.Escape && tabs.Dragging) { tabs.CancelDrag(); return true; }
        if (k == (Keys.Control | Keys.Tab) || k == (Keys.Control | Keys.PageDown)) { Step(1); return true; }
        if (k == (Keys.Control | Keys.Shift | Keys.Tab) || k == (Keys.Control | Keys.PageUp)) { Step(-1); return true; }
        if (k == (Keys.Control | Keys.T)) { NewTab(); return true; }
        int n = (int)(k & Keys.KeyCode) - (int)Keys.D1;
        if ((k & Keys.Modifiers) == Keys.Alt && n >= 0 && n < 9) { if (n < docs.Count) ShowDoc(docs[n]); return true; }
        return base.ProcessCmdKey(ref m, k);
    }

    public Doc AddDoc()
    {
        var d = new Doc(); Editor e = d.Ed;
        e.Visible = false; e.Font = ws.EdFont; e.WordWrap = ws.Wrap; e.AutoCalc = ws.AutoCalc;
        Adopt(d, docs.Count); IntPtr force = e.Handle;
        e.SetTheme(ws.Theme); e.Modified = false; e.ClearUndo();
        // The tab can move to another window, so always go through its current owner.
        e.Notice += delegate(string m) { d.Owner.Say(m); };
        e.SaveToMemory += delegate(string t) { d.Owner.memory.AddNew(t); };
        e.AskTable += delegate { d.Owner.TableDialog(); };
        e.ModifiedChanged += delegate { d.Owner.UpdateTitle(); };
        e.SelectionChanged += delegate { if (d == d.Owner.cur) d.Owner.ShowPosition(); };
        e.TextChanged += delegate { if (!ws.Restoring) { d.NeedsBackup = true; ws.Touch(); } };
        return d;
    }
    public void Adopt(Doc d, int at) { d.Owner = this; docs.Insert(Math.Max(0, Math.Min(at, docs.Count)), d); pad.Controls.Add(d.Ed); tabs.Invalidate(); }
    int lastIndex;
    public void Detach(Doc d) { lastIndex = docs.IndexOf(d); docs.Remove(d); if (cur == d) cur = null; }
    public void EnsureCurrent() { if (cur == null) ShowDoc(docs[Math.Min(lastIndex, docs.Count - 1)]); else tabs.Show(docs.IndexOf(cur)); }

    public void NewTab() { ShowDoc(AddDoc()); ws.Touch(); }
    public void SelectTab(int i) { ShowDoc(docs[i]); }
    void Step(int by) { ShowDoc(docs[(docs.IndexOf(cur) + by + docs.Count) % docs.Count]); }

    public void ShowDoc(Doc d)
    {
        Doc old = cur; cur = d;
        d.Ed.Visible = true; d.Ed.BringToFront();
        if (old != null && old != d) old.Ed.Visible = false;
        d.Ed.Focus();
        tabs.Show(docs.IndexOf(d)); UpdateTitle(); ShowPosition();
        if (old != d) ws.Touch(); // remember the active tab too
    }

    public void Drop(Doc d, Point p)
    {
        if (d.Owner != this) return;
        MainForm t = ws.WindowAt(p);
        if (t != null && t != this) ws.Move(d, t, t.tabs.DropIndex(p));
        else if (docs.Count > 1) ws.MoveToNewWindow(d, new Point(p.X - 60, p.Y - 45));
        else if (WindowState == FormWindowState.Normal) { Location = new Point(p.X - 60, p.Y - 45); ws.Touch(); }
    }

    public bool CloseTab(int i, bool discard)
    {
        Doc d = docs[i];
        if (d.Ed.Modified && !discard)
        {
            ShowDoc(d);
            if (d.FilePath != null || d.Ed.TextLength > 0)
            {
                var r = MessageBox.Show(this, "Simpan perubahan di \"" + d.Title + "\" sebelum tab ditutup?", "LightNote", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel || (r == DialogResult.Yes && !Save(false))) return false;
            }
        }
        bool last = docs.Count == 1;
        if (last && ws.Windows.Count == 1) AddDoc();
        Detach(d);
        if (docs.Count > 0) EnsureCurrent();
        pad.Controls.Remove(d.Ed); d.Ed.Dispose();
        ws.Forget(d);
        if (docs.Count == 0) Close();
        return true;
    }

    void OnClosingForm(object s, FormClosingEventArgs e)
    {
        if (docs.Count == 0 || ws.Exiting) return;
        if (ws.Windows.Count > 1 && e.CloseReason == CloseReason.UserClosing)
        {
            // Nothing gets lost: the tabs continue in another window.
            MainForm to = ws.Windows.Find(delegate(MainForm w) { return w != this; }); int n = 0;
            foreach (Doc d in docs.ToArray())
            {
                Detach(d);
                if (d.FilePath == null && !d.Ed.Modified && d.Ed.TextLength == 0) { d.Ed.Dispose(); ws.Forget(d); continue; }
                d.Ed.Visible = false; to.Adopt(d, to.docs.Count); n++;
            }
            to.EnsureCurrent();
            if (n > 0) to.Say(n + " tab dari window yang ditutup dipindah ke sini.");
            return;
        }
        if (ws.BackupNow()) return; // everything is stored, no need to ask
        bool unsaved = false; foreach (Doc d in ws.Docs) if (d.Ed.Modified) unsaved = true;
        if (unsaved && MessageBox.Show(this, ws.LastError + "\n\nPerubahan yang belum disimpan akan HILANG. Tetap tutup?", "LightNote", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            e.Cancel = true;
    }

    void ToggleMemory()
    {
        if (memory.Visible && memory.ContainsFocus) { memory.Visible = false; Ed.Focus(); } else memory.Open();
    }
    public void OpenMemory(string q) { memory.Open(); memory.Search(q); }

    void TableDialog()
    {
        if (Ed.SelectedText.IndexOf('\t') >= 0) { Ed.InsertTable(0, 0); return; }
        using (var f = new Form { Text = "Buat tabel", AutoScaleDimensions = new SizeF(96, 96), AutoScaleMode = AutoScaleMode.Dpi, Font = Font, ClientSize = new Size(230, 112), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent })
        {
            var c = new NumericUpDown { Left = 130, Top = 10, Width = 80, Minimum = 1, Maximum = 30, Value = 3 }; var r = new NumericUpDown { Left = 130, Top = 40, Width = 80, Minimum = 1, Maximum = 200, Value = 4 };
            var ok = new Button { Text = "Buat", Left = 130, Top = 74, Width = 80, DialogResult = DialogResult.OK };
            f.Controls.AddRange(new Control[] { new Label { Text = "Jumlah kolom", Left = 14, Top = 13, AutoSize = true }, c, new Label { Text = "Jumlah baris", Left = 14, Top = 43, AutoSize = true }, r, ok });
            f.AcceptButton = ok;
            if (f.ShowDialog(this) == DialogResult.OK) { Ed.InsertTable((int)r.Value, (int)c.Value); Ed.Focus(); }
        }
    }

    // ---- appearance ----
    public void ApplySettings()
    {
        Theme t = ws.Theme;
        foreach (Doc d in docs)
        {
            if (d.Ed.WordWrap != ws.Wrap) { bool m = d.Ed.Modified; d.Ed.WordWrap = ws.Wrap; d.Ed.Modified = m; }
            if (!d.Ed.Font.Equals(ws.EdFont)) d.Ed.SetFont(ws.EdFont);
            if (d.Ed.Theme != t) d.Ed.SetTheme(t);
            d.Ed.AutoCalc = ws.AutoCalc;
        }
        wrapItem.Checked = ws.Wrap; calcItem.Checked = ws.AutoCalc; memory.SetTheme(t);
        pad.BackColor = t.Back; BackColor = t.Bar; ForeColor = t.Fore;
        status.BackColor = findBar.BackColor = t.Bar; status.ForeColor = findBar.ForeColor = t.Fore;
        findBox.BackColor = t.Back; findBox.ForeColor = t.Fore;
        tabs.Theme = t; tabs.Invalidate();
        menu.Renderer = new MenuRenderer(t);
        for (int i = 0; i < themeItems.Count; i++) themeItems[i].Checked = Theme.All[i] == t;
        TitleBar();
    }
    void TitleBar() { if (IsHandleCreated) { int v = ws.Theme.Dark ? 1 : 0; Native.DwmSetWindowAttribute(Handle, 20, ref v, 4); } }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); TitleBar(); }
    void FontDialog()
    {
        using (var d = new FontDialog { Font = ws.EdFont, ShowEffects = false })
            try { if (d.ShowDialog(this) == DialogResult.OK) { ws.EdFont = d.Font; ws.SettingsChanged(); } }
            catch (ArgumentException) { status.Text = "Font itu tidak didukung (hanya TrueType)."; }
    }

    public void UpdateTitle()
    {
        if (cur == null) return;
        Text = (Ed.Modified ? "*" : "") + cur.Title + " - LightNote"; tabs.Invalidate();
    }
    void ShowPosition()
    {
        int p = Ed.SelectionStart, line = Ed.GetLineFromCharIndex(p);
        status.Text = "Baris " + (line + 1) + ", Kolom " + (p - Ed.GetFirstCharIndexOfCurrentLine() + 1) + "    " + Ed.TextLength + " karakter" + (Ed.HiddenRows > 0 ? "    |    FILTER AKTIF: " + Ed.HiddenRows + " baris disembunyikan" : "");
        string sum, avg, res; int n;
        if (Ed.SelectionLength < 2 || Ed.SelectionLength > 20000) return;
        string sel = Ed.SelectedText;
        if (Calc.Eval(sel.Trim(), out res)) status.Text += "    |    Hasil: " + res;
        else if (Calc.Stats(sel, out sum, out avg, out n) && n > 1) status.Text += "    |    Jumlah: " + sum + "    Rata-rata: " + avg + "    Banyak: " + n;
    }

    // ---- find ----
    void ShowFind() { findBar.Visible = true; if (Ed.SelectionLength > 0 && Ed.SelectionLength < 100) findBox.Text = Ed.SelectedText; findBox.Focus(); findBox.SelectAll(); }
    void FindNext()
    {
        string q = findBox.Text; if (q.Length == 0) { ShowFind(); return; }
        if (!Ed.FindNext(q)) status.Text = "Tidak ketemu: " + q;
    }

    // ---- files ----
    void OpenDialog()
    {
        using (var d = new OpenFileDialog { Filter = Filter, Multiselect = true })
            if (d.ShowDialog(this) == DialogResult.OK) foreach (string f in d.FileNames) OpenFile(f);
    }
    void ImageDialog()
    {
        using (var d = new OpenFileDialog { Filter = "Gambar|*.png;*.jpg;*.jpeg;*.bmp;*.gif" })
            if (d.ShowDialog(this) == DialogResult.OK)
                try { Ed.InsertImageFile(d.FileName); } catch (Exception e) { status.Text = "Gambar gagal dibuka: " + e.Message; }
    }

    public void OpenFile(string f)
    {
        string warn;
        if (!TryOpen(f, out warn)) { MessageBox.Show(this, warn, "LightNote", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        if (warn != null) status.Text = warn;
    }

    public bool TryOpen(string f, out string msg)
    {
        msg = null; bool malware;
        try { f = Path.GetFullPath(f); } catch (Exception e) { msg = "Gagal membuka file: " + e.Message; return false; }
        foreach (Doc x in ws.Docs)
            if (string.Equals(x.FilePath, f, StringComparison.OrdinalIgnoreCase)) { x.Owner.ShowDoc(x); if (x.Owner != this) x.Owner.Activate(); return true; }
        Doc blank = cur != null && cur.FilePath == null && !Ed.Modified && Ed.TextLength == 0 ? cur : null;
        Doc d = ReadFile(f, blank, out msg, out malware);
        if (d == null) return false;
        d.NeedsBackup = true; ShowDoc(d); ws.Touch();
        return true;
    }

    public static void LoadInto(Doc d, SafeRtf r) { d.Ed.LoadClean(r); Fresh(d); }
    static void Fresh(Doc d) { d.Ed.ClearUndo(); d.Ed.Modified = false; d.Ed.Select(0, 0); }

    // Loads into 'target', or into a new tab when it is null. A tab is only added on success.
    public Doc ReadFile(string f, Doc target, out string msg, out bool malware)
    {
        msg = null; malware = false;
        try
        {
            if (new FileInfo(f).Length > MaxFile) { msg = "File lebih dari 100 MB, tidak dibuka."; return null; }
            long stamp = File.GetLastWriteTimeUtc(f).Ticks;
            byte[] b = File.ReadAllBytes(f);
            ScanResult scan = Antivirus.Scan(b, f);
            if (scan == ScanResult.Malware) { malware = true; msg = "DIBLOKIR: antivirus mendeteksi ancaman di file ini.\n\n" + f; return null; }

            Doc d;
            if (Encoding.ASCII.GetString(b, 0, Math.Min(5, b.Length)).StartsWith("{\\rt"))
            {
                SafeRtf r = SafeRtf.Parse(Encoding.GetEncoding(28591).GetString(b));
                d = target ?? AddDoc();
                LoadInto(d, r);
                // Content was dropped: do not let Ctrl+S overwrite the original.
                d.FilePath = r.Blocked > 0 ? null : f;
                if (r.Blocked > 0) msg = r.Blocked + " objek/gambar tidak aman dibuang. Dibuka sebagai salinan; file asli tidak diubah.";
            }
            else
            {
                Encoding e; string t = Decode(b, out e);
                if (t.IndexOf('\0') >= 0) { msg = "Ini file biner (bukan teks), tidak dibuka."; return null; }
                d = target ?? AddDoc();
                d.Ed.Text = t; Fresh(d);
                d.FilePath = f; d.Enc = e; d.Eol = t.Contains("\r\n") || !t.Contains("\n") ? "\r\n" : "\n";
            }
            d.Stamp = stamp;
            if (msg == null && scan == ScanResult.Unavailable) msg = "Dibuka tanpa scan tambahan: antivirus di PC ini tidak menyediakan AMSI.";
            return d;
        }
        catch (Exception e) { msg = "Gagal membuka file: " + e.Message; return null; }
    }

    static string Decode(byte[] b, out Encoding e)
    {
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) { e = new UTF8Encoding(true); return e.GetString(b, 3, b.Length - 3); }
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) { e = Encoding.Unicode; return e.GetString(b, 2, b.Length - 2); }
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) { e = Encoding.BigEndianUnicode; return e.GetString(b, 2, b.Length - 2); }
        try { e = new UTF8Encoding(false, true); string s = e.GetString(b); e = new UTF8Encoding(false); return s; }
        catch (DecoderFallbackException) { e = Encoding.Default; return e.GetString(b); }
    }

    // The file on disk is not the version this tab was based on (2 s tolerance for synced drives).
    public bool ChangedOnDisk()
    {
        return cur.FilePath != null && File.Exists(cur.FilePath)
            && Math.Abs(File.GetLastWriteTimeUtc(cur.FilePath).Ticks - cur.Stamp) > 2 * TimeSpan.TicksPerSecond;
    }

    bool Save(bool ask)
    {
        SafeRtf doc = SafeRtf.Parse(Ed.Rtf);
        string target = cur.FilePath;
        bool isRtf = target != null && Path.GetExtension(target).ToLowerInvariant() == ".rtf";
        if (doc.Rich && !isRtf && target != null && !ask)
        {
            MessageBox.Show(this, "Catatan ini berisi gambar atau tabel. File teks biasa tidak bisa menyimpannya, jadi simpan sebagai .rtf.", "LightNote");
            ask = true;
        }
        if (target == null || ask)
            using (var d = new SaveFileDialog { AddExtension = true })
            {
                d.Filter = doc.Rich ? "Catatan + gambar/tabel (*.rtf)|*.rtf" : "Teks (*.txt)|*.txt|Catatan + gambar/tabel (*.rtf)|*.rtf|Semua file|*.*";
                d.DefaultExt = doc.Rich ? "rtf" : "txt";
                if (target != null) d.FileName = doc.Rich ? Path.GetFileNameWithoutExtension(target) : Path.GetFileName(target);
                if (d.ShowDialog(this) != DialogResult.OK) return false;
                target = d.FileName;
                if (doc.Rich && !target.EndsWith(".rtf", StringComparison.OrdinalIgnoreCase)) target += ".rtf";
            }
        else if (ChangedOnDisk() && MessageBox.Show(this, "File ini sudah diubah oleh program lain sejak dibuka di sini. Timpa dengan versi di tab ini?", "LightNote", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return false;
        try { SaveTo(target, doc); return true; }
        catch (Exception e) { MessageBox.Show(this, "Gagal menyimpan: " + e.Message, "LightNote", MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
    }

    public void SaveTo(string target, SafeRtf doc)
    {
        byte[] data;
        if (target.EndsWith(".rtf", StringComparison.OrdinalIgnoreCase))
            data = Encoding.ASCII.GetBytes(doc.ToRtf(ws.EdFont.Name, ws.EdFont.SizeInPoints, Color.Black));
        else
        {
            string t = Ed.Text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\v", "\n").Replace("\n", cur.Eol);
            if (cur.Enc.GetString(cur.Enc.GetBytes(t)) != t) cur.Enc = new UTF8Encoding(false);
            byte[] bom = cur.Enc.GetPreamble(), body = cur.Enc.GetBytes(t);
            data = new byte[bom.Length + body.Length];
            bom.CopyTo(data, 0); body.CopyTo(data, bom.Length);
        }
        Workspace.AtomicWrite(target, data);
        cur.FilePath = target; cur.Stamp = File.GetLastWriteTimeUtc(target).Ticks;
        Ed.Modified = false; UpdateTitle(); Ed.Highlight(); ws.Touch();
        status.Text = "Tersimpan: " + target;
    }

}
