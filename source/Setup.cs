using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("LightNote Setup")]
[assembly: AssemblyProduct("LightNote")]
[assembly: AssemblyCompany("loudyowen027")]
[assembly: AssemblyCopyright("Copyright (c) 2026 loudyowen027")]
[assembly: AssemblyVersion("1.4.0.0")]

// Per-user installer and uninstaller in one file. Needs no administrator rights.
// Switches: /uninstall /silent /deletedata /update (used by the app itself: waits for it to close, keeps the shortcut choices, reopens it), and "/root <folder>" to redirect everything for testing.
static class Setup
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder f, int n, IntPtr d, uint flags);
        void _1(); void _2(); void _3();
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void _5(); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        void _7(); void _8(); void _9(); void _10(); void _11(); void _12(); void _13();
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
        void _15(); void _16(); void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
    }
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);
    [DllImport("kernel32.dll")] static extern bool SetDefaultDllDirectories(uint f);

    static string dir, menu, desk, data, classes, unins, root;
    static bool silent;
    static string App { get { return Path.Combine(dir, "LightNote.exe"); } }
    static string Un { get { return Path.Combine(dir, "Uninstall.exe"); } }

    static void Places()
    {
        Func<Environment.SpecialFolder, string> f = Environment.GetFolderPath;
        if (root == null)
        {
            dir = Path.Combine(f(Environment.SpecialFolder.LocalApplicationData), "Programs", "LightNote"); menu = f(Environment.SpecialFolder.Programs); desk = f(Environment.SpecialFolder.DesktopDirectory);
            data = Path.Combine(f(Environment.SpecialFolder.ApplicationData), "LightNote"); classes = @"Software\Classes"; unins = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LightNote";
        }
        else
        {
            dir = Path.Combine(root, "app"); menu = Path.Combine(root, "menu"); desk = Path.Combine(root, "desktop"); data = Path.Combine(root, "data");
            string k = @"Software\LightNoteSetupTest\" + Path.GetFileName(root); classes = k + @"\Classes"; unins = k + @"\Uninstall";
            Directory.CreateDirectory(menu); Directory.CreateDirectory(desk);
        }
    }

    static void Link(string folder)
    {
        var l = (IShellLinkW)new ShellLink(); l.SetPath(App); l.SetWorkingDirectory(dir); l.SetDescription("LightNote"); l.SetIconLocation(App, 0);
        ((IPersistFile)l).Save(Path.Combine(folder, "LightNote.lnk"), true); Marshal.ReleaseComObject(l);
    }
    // A shortcut with our name that points elsewhere is not ours: leave it alone.
    static bool Ours(string folder)
    {
        string f = Path.Combine(folder, "LightNote.lnk"); if (!File.Exists(f)) return false;
        var l = (IShellLinkW)new ShellLink(); ((IPersistFile)l).Load(f, 0); var b = new StringBuilder(1024); l.GetPath(b, b.Capacity, IntPtr.Zero, 4); Marshal.ReleaseComObject(l);
        return string.Equals(b.ToString(), App, StringComparison.OrdinalIgnoreCase);
    }
    static void Unlink(string folder) { if (Ours(folder)) File.Delete(Path.Combine(folder, "LightNote.lnk")); }
    static void Reg(string key, string name, object v) { using (var k = Registry.CurrentUser.CreateSubKey(key)) k.SetValue(name, v); }

    static bool Running()
    {
        if (!File.Exists(App)) return false;
        try { using (File.Open(App, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return false; }
        catch (IOException) { return true; }
    }

    static void Install(bool desktop, bool context)
    {
        Directory.CreateDirectory(dir);
        string tmp = App + ".new";
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app")) using (var o = File.Create(tmp)) s.CopyTo(o);
        if (File.Exists(App)) File.Replace(tmp, App, null); else File.Move(tmp, App);
        string me = Application.ExecutablePath; if (!string.Equals(me, Un, StringComparison.OrdinalIgnoreCase)) File.Copy(me, Un, true);
        Link(menu); if (desktop) Link(desk); else Unlink(desk);

        string cmd = "\"" + App + "\" \"%1\"";
        Reg(classes + @"\Applications\LightNote.exe\shell\open\command", "", cmd); // makes it selectable under "Open with"
        foreach (string x in new[] { ".txt", ".rtf", ".md", ".log" }) Reg(classes + @"\Applications\LightNote.exe\SupportedTypes", x, "");
        if (context) { Reg(classes + @"\*\shell\LightNote", "", "Open with LightNote"); Reg(classes + @"\*\shell\LightNote", "Icon", App); Reg(classes + @"\*\shell\LightNote\command", "", cmd); }
        else Registry.CurrentUser.DeleteSubKeyTree(classes + @"\*\shell\LightNote", false);

        string un = "\"" + Un + "\" /uninstall" + (root == null ? "" : " /root \"" + root + "\"");
        Reg(unins, "DisplayName", "LightNote"); Reg(unins, "DisplayVersion", "1.4.0"); Reg(unins, "Publisher", "loudyowen027"); Reg(unins, "DisplayIcon", App); Reg(unins, "InstallLocation", dir);
        Reg(unins, "UninstallString", un); Reg(unins, "QuietUninstallString", un + " /silent"); Reg(unins, "NoModify", 1); Reg(unins, "NoRepair", 1);
        Reg(unins, "EstimatedSize", (int)((new FileInfo(App).Length + new FileInfo(Un).Length) / 1024));
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    static void Uninstall(bool deleteData)
    {
        Unlink(menu); Unlink(desk);
        Registry.CurrentUser.DeleteSubKeyTree(classes + @"\Applications\LightNote.exe", false);
        Registry.CurrentUser.DeleteSubKeyTree(classes + @"\*\shell\LightNote", false);
        // Only our own files; anything else in the folder stays.
        foreach (string f in new[] { App, App + ".new", Un })
            for (int i = 0; File.Exists(f); i++) try { File.Delete(f); } catch (Exception) { if (i > 20) throw; System.Threading.Thread.Sleep(250); }
        if (Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
        if (deleteData && Directory.Exists(data)) Directory.Delete(data, true);
        Registry.CurrentUser.DeleteSubKeyTree(unins, false); // last, so a failed uninstall can be repeated
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    static bool WaitClosed()
    {
        while (Running())
        {
            if (silent) return false;
            if (MessageBox.Show("LightNote is still running. Close it, then click Retry.\n\nUnsaved tabs will come back the next time you open it.", "LightNote", MessageBoxButtons.RetryCancel, MessageBoxIcon.Information) != DialogResult.Retry) return false;
        }
        return true;
    }

    static int Update()
    {
        int code = 0;
        try
        {
            for (int i = 0; Running(); i++) { if (i >= 120) throw new IOException("LightNote is still running."); System.Threading.Thread.Sleep(250); }
            bool context; using (var k = Registry.CurrentUser.OpenSubKey(classes + @"\*\shell\LightNote")) context = k != null;
            Install(Ours(desk), context);
        }
        catch (Exception e)
        {
            code = 1; if (silent) Console.Error.WriteLine(e); else MessageBox.Show("The update failed: " + e.Message, "LightNote", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        if (!silent && File.Exists(App)) using (Process.Start(new ProcessStartInfo(App) { WorkingDirectory = dir, UseShellExecute = false })) { }
        return code;
    }

    public static Form Window(bool un)
    {
        var f = new Form { Text = un ? "Uninstall LightNote" : "Install LightNote", AutoScaleDimensions = new SizeF(96, 96), AutoScaleMode = AutoScaleMode.Dpi, Font = new Font("Segoe UI", 9f), ClientSize = new Size(420, 226), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, StartPosition = FormStartPosition.CenterScreen, BackColor = Color.White };
        try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
        if (f.Icon != null) f.Controls.Add(new PictureBox { Image = f.Icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Left = 18, Top = 16, Width = 40, Height = 40 });
        f.Controls.Add(new Label { Text = un ? "Remove LightNote from this PC?" : "LightNote", Font = new Font("Segoe UI Semibold", 13f), Left = 70, Top = 12, AutoSize = true });
        f.Controls.Add(new Label { Text = un ? "Notes you saved as files will not be deleted." : "Installs for this Windows account only. No admin rights needed.", Left = 72, Top = 40, AutoSize = true, ForeColor = Color.DimGray });
        Func<string, int, bool, CheckBox> box = delegate(string t, int y, bool on) { var c = new CheckBox { Text = t, Left = 22, Top = y, Width = 385, Checked = on }; f.Controls.Add(c); return c; };
        CheckBox a = un ? box("Also delete settings and unsaved tabs", 82, false) : box("Create a desktop shortcut", 78, true);
        CheckBox b = un ? null : box("Add \"Open with LightNote\" to the file right-click menu", 104, true), run = un ? null : box("Open LightNote when finished", 130, true);
        var ok = new Button { Text = un ? "Uninstall" : "Install", Left = 222, Top = 182, Width = 90, Height = 28 }; var no = new Button { Text = "Cancel", Left = 320, Top = 182, Width = 84, Height = 28, DialogResult = DialogResult.Cancel };
        f.Controls.Add(ok); f.Controls.Add(no); f.AcceptButton = ok; f.CancelButton = no;
        ok.Click += delegate
        {
            try
            {
                if (!WaitClosed()) return;
                if (un)
                {
                    if (a.Checked && MessageBox.Show(f, "Settings and unsaved tabs will be permanently deleted. Continue?", "LightNote", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                    Uninstall(a.Checked); MessageBox.Show(f, "LightNote has been removed.", "LightNote");
                }
                else { Install(a.Checked, b.Checked); if (run.Checked) Process.Start(new ProcessStartInfo(App) { WorkingDirectory = dir, UseShellExecute = false }); else MessageBox.Show(f, "LightNote has been installed.", "LightNote"); }
                f.DialogResult = DialogResult.OK; f.Close();
            }
            catch (Exception e) { MessageBox.Show(f, "Failed: " + e.Message, "LightNote", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };
        return f;
    }

    [STAThread]
    static int Main(string[] a)
    {
        try { SetDefaultDllDirectories(0x800); } catch (Exception) { }
        bool un = false, del = false, moved = false, update = false;
        for (int i = 0; i < a.Length; i++)
        {
            string s = a[i].ToLowerInvariant();
            if (s == "/uninstall") un = true; else if (s == "/silent") silent = true; else if (s == "/deletedata") del = true; else if (s == "/moved") moved = true; else if (s == "/update") update = true;
            else if (s == "/root" && i + 1 < a.Length) root = Path.GetFullPath(a[++i]);
        }
        Places();
        if (un && !moved)
        {
            // A running program cannot delete itself: continue from a copy in the temp folder.
            string d = Path.Combine(Path.GetTempPath(), "LightNote-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); string t = Path.Combine(d, "Uninstall.exe"); File.Copy(Application.ExecutablePath, t);
            using (var p = Process.Start(new ProcessStartInfo(t, "/uninstall /moved" + (silent ? " /silent" : "") + (del ? " /deletedata" : "") + (root == null ? "" : " /root \"" + root + "\"")) { UseShellExecute = false, WorkingDirectory = d })) { }
            return 0;
        }
        Application.EnableVisualStyles();
        if (update && !un) return Update();
        if (!silent) { Application.Run(Window(un)); return 0; }
        try { if (!WaitClosed()) return 2; if (un) Uninstall(del); else Install(true, true); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
