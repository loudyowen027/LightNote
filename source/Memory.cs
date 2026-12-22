using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

public class MemoryItem { public string Name = "", Text = ""; public bool Secret; }

// Saved snippets, encrypted on disk for this Windows account.
public class MemoryStore
{
    readonly string path;
    public readonly List<MemoryItem> Items = new List<MemoryItem>();
    public event Action Changed;
    public string Problem;

    public MemoryStore(string path)
    {
        this.path = path;
        if (!File.Exists(path)) return;
        try
        {
            using (var r = new BinaryReader(new MemoryStream(Workspace.Decrypt(File.ReadAllBytes(path)))))
            {
                if (r.ReadInt32() != 1) throw new InvalidDataException(Lang.T("unknown version"));
                for (int n = r.ReadInt32(); n > 0; n--) Items.Add(new MemoryItem { Name = r.ReadString(), Text = r.ReadString(), Secret = r.ReadBoolean() });
            }
        }
        catch (Exception e)
        {
            // Keep the unreadable file: the next save must not destroy it.
            string keep = path + ".damaged-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            Problem = Lang.T("Memory could not be read (") + e.Message + Lang.T("). The old file was kept at ") + keep;
            Items.Clear(); File.Copy(path, keep, true);
        }
    }
    public void Save()
    {
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        w.Write(1); w.Write(Items.Count);
        foreach (var i in Items) { w.Write(i.Name); w.Write(i.Text); w.Write(i.Secret); }
        w.Flush();
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        Workspace.AtomicWrite(path, Workspace.Encrypt(ms.ToArray()));
        if (Changed != null) Changed();
    }
}

class MemoryDialog : Form
{
    readonly TextBox name = new TextBox { Left = 12, Top = 30, Width = 376 };
    readonly TextBox text = new TextBox { Left = 12, Top = 80, Width = 376, Height = 130, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical };
    readonly CheckBox secret = new CheckBox { Left = 12, Top = 216, Width = 376, Text = Lang.T("Secret / password (hidden in the list)") };
    public MemoryDialog(MemoryItem i)
    {
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Segoe UI", 9f);
        Text = Lang.T("Save to Memory"); ClientSize = new Size(400, 284); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
        var ok = new Button { Text = Lang.T("Save"), Left = 212, Top = 248, Width = 84, DialogResult = DialogResult.OK };
        var no = new Button { Text = Lang.T("Cancel"), Left = 304, Top = 248, Width = 84, DialogResult = DialogResult.Cancel };
        Controls.AddRange(new Control[] { new Label { Text = Lang.T("Name (example: Office Wi-Fi)"), Left = 12, Top = 10, AutoSize = true }, name, new Label { Text = Lang.T("Content"), Left = 12, Top = 60, AutoSize = true }, text, secret, ok, no });
        AcceptButton = ok; CancelButton = no;
        name.Text = i.Name; text.Text = i.Text.Replace("\r\n", "\n").Replace("\n", "\r\n"); secret.Checked = i.Secret;
    }
    public void Apply(MemoryItem i)
    {
        i.Text = text.Text.Replace("\r\n", "\n"); i.Secret = secret.Checked; i.Name = name.Text.Trim();
        if (i.Name.Length == 0) { string f = i.Text.Trim().Split('\n')[0]; i.Name = i.Secret ? Lang.T("Secret") : f.Length > 40 ? f.Substring(0, 40) : f; }
    }
    public bool Empty { get { return text.TextLength == 0; } }
}

class MemoryPanel : Panel
{
    readonly MemoryStore store;
    readonly TextBox find = new TextBox { Dock = DockStyle.Top, BorderStyle = BorderStyle.FixedSingle };
    readonly ListBox list = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false };
    readonly Button add = new Button { Dock = DockStyle.Bottom, Height = 28, FlatStyle = FlatStyle.Flat, Text = "+ Add new" };
    readonly Label head = new Label { Dock = DockStyle.Top, Height = 20, Text = "MEMORY  (type to search)" };
    readonly Label help = new Label { Dock = DockStyle.Bottom, Height = 34, Text = "Enter = insert into note\nCtrl+C = copy, right-click = menu" };
    Theme theme = Theme.All[1];
    public event Action<MemoryItem> Insert, CopyItem; public event Action Leave2;

    public void Translate() { Lang.Apply(add); Lang.Apply(head); Lang.Apply(help); Lang.Apply(list.ContextMenuStrip.Items); }
    public MemoryPanel(MemoryStore s)
    {
        store = s; Dock = DockStyle.Right; Width = 230; Padding = new Padding(8, 6, 8, 6); Visible = false;
        Controls.Add(list); Controls.Add(find); Controls.Add(head); Controls.Add(help); Controls.Add(add);
        list.ItemHeight = (int)(list.Font.Height * 2.6);
        list.DrawItem += Draw;
        find.TextChanged += delegate { Fill(); };
        find.KeyDown += Keys_; list.KeyDown += Keys_;
        list.DoubleClick += delegate { Use(Insert); };
        list.MouseDown += delegate(object o, MouseEventArgs e) { int i = list.IndexFromPoint(e.Location); if (i >= 0) list.SelectedIndex = i; };
        add.Click += delegate { AddNew(""); };
        var m = new ContextMenuStrip();
        m.Items.Add("Insert into note", null, delegate { Use(Insert); });
        m.Items.Add("Copy", null, delegate { Use(CopyItem); });
        m.Items.Add("Edit...", null, delegate { Edit(Sel); });
        m.Items.Add("Delete", null, delegate { Remove(); });
        m.Opening += delegate(object o, System.ComponentModel.CancelEventArgs e) { if (Sel == null) e.Cancel = true; };
        list.ContextMenuStrip = m;
        store.Changed += Fill; Fill();
    }
    protected override void Dispose(bool d) { if (d) store.Changed -= Fill; base.Dispose(d); }

    MemoryItem Sel { get { return list.SelectedItem as MemoryItem; } }
    void Use(Action<MemoryItem> a) { if (Sel != null) a(Sel); }
    void Fill()
    {
        object old = list.SelectedItem; string q = find.Text.Trim();
        list.BeginUpdate(); list.Items.Clear();
        foreach (var i in store.Items)
            if (q.Length == 0 || i.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (!i.Secret && i.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)) list.Items.Add(i);
        if (old != null && list.Items.Contains(old)) list.SelectedItem = old; else if (list.Items.Count > 0) list.SelectedIndex = 0;
        list.EndUpdate();
    }
    public int Shown { get { return list.Items.Count; } }
    public void Search(string q) { find.Text = q; }
    public void Open() { Visible = true; find.Focus(); find.SelectAll(); }

    void Keys_(object s, KeyEventArgs e)
    {
        bool h = true;
        if (e.KeyCode == Keys.Enter) Use(Insert);
        else if (e.KeyCode == Keys.Escape) { Visible = false; Leave2(); }
        else if (e.KeyData == (Keys.Control | Keys.C) && (s == list || find.SelectionLength == 0)) Use(CopyItem);
        else if (s == find && e.KeyCode == Keys.Down) { if (list.SelectedIndex < list.Items.Count - 1) list.SelectedIndex++; }
        else if (s == find && e.KeyCode == Keys.Up) { if (list.SelectedIndex > 0) list.SelectedIndex--; }
        else if (s == list && e.KeyCode == Keys.Delete) Remove();
        else h = false;
        if (h) { e.Handled = true; e.SuppressKeyPress = true; }
    }

    void Try(Action a) { try { a(); } catch (Exception e) { MessageBox.Show(FindForm(), Lang.T("Memory could not be saved: ") + e.Message, "LightNote", MessageBoxButtons.OK, MessageBoxIcon.Error); } }
    public void AddNew(string text)
    {
        var i = new MemoryItem { Text = text };
        using (var d = new MemoryDialog(i))
            if (d.ShowDialog(FindForm()) == DialogResult.OK && !d.Empty) { d.Apply(i); store.Items.Insert(0, i); Try(store.Save); }
    }
    void Edit(MemoryItem i)
    {
        if (i == null) return;
        using (var d = new MemoryDialog(i)) if (d.ShowDialog(FindForm()) == DialogResult.OK && !d.Empty) { d.Apply(i); Try(store.Save); }
    }
    void Remove()
    {
        MemoryItem i = Sel; if (i == null) return;
        if (MessageBox.Show(FindForm(), Lang.T("Delete \"") + i.Name + Lang.T("\" from Memory?"), "LightNote", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        store.Items.Remove(i); Try(store.Save);
    }

    public void SetTheme(Theme t)
    {
        theme = t; BackColor = list.BackColor = add.BackColor = t.Bar; ForeColor = list.ForeColor = add.ForeColor = t.Fore;
        find.BackColor = t.Back; find.ForeColor = t.Fore; add.FlatAppearance.BorderColor = t.Hover;
        if (list.IsHandleCreated) Native.SetWindowTheme(list.Handle, t.Dark ? "DarkMode_Explorer" : "Explorer", null);
        list.Invalidate();
    }
    void Draw(object s, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var i = (MemoryItem)list.Items[e.Index]; Color back = (e.State & DrawItemState.Selected) != 0 ? theme.Hover : theme.Bar;
        using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
        int h = e.Bounds.Height / 2; var f = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        using (var bold = new Font(list.Font, FontStyle.Bold)) TextRenderer.DrawText(e.Graphics, i.Name, bold, new Rectangle(e.Bounds.X + 4, e.Bounds.Y + 1, e.Bounds.Width - 8, h), theme.Fore, f);
        string t = i.Secret ? "\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022" : (i.Text.Length > 80 ? i.Text.Substring(0, 80) : i.Text).Replace('\n', ' ');
        TextRenderer.DrawText(e.Graphics, t, list.Font, new Rectangle(e.Bounds.X + 4, e.Bounds.Y + h - 1, e.Bounds.Width - 8, h), Color.Gray, f);
    }
}
