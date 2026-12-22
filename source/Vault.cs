using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

// Encryption of everything the app stores by itself (Memory and session backups).
// Installed version: DPAPI, tied to the Windows account. Portable version: a password, so it works on any PC.
public static class Vault
{
    enum Mode { Windows, Password, None }
    static Mode mode = Mode.Windows; static byte[] key; static string file;
    public static bool Portable { get { return file != null; } }
    const int Rounds = 600000;
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("LNP1"), Open_ = Encoding.ASCII.GetBytes("LNP0");

    static bool Has(byte[] b, byte[] m) { for (int i = 0; i < m.Length; i++) if (b.Length <= i || b[i] != m[i]) return false; return true; }
    static byte[] Join(params byte[][] p) { var m = new MemoryStream(); foreach (var x in p) m.Write(x, 0, x.Length); return m.ToArray(); }
    static byte[] Cut(byte[] b, int at, int n) { var r = new byte[n]; Buffer.BlockCopy(b, at, r, 0, n); return r; }
    static byte[] Random(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }

    // AES-256-CBC, then HMAC-SHA256 over IV and ciphertext. k = 32 bytes for AES + 32 bytes for the HMAC.
    static byte[] Seal(byte[] k, byte[] data)
    {
        using (var aes = Aes.Create()) using (var mac = new HMACSHA256(Cut(k, 32, 32)))
        {
            aes.Key = Cut(k, 0, 32); aes.IV = Random(16);
            using (var e = aes.CreateEncryptor()) { byte[] c = Join(aes.IV, e.TransformFinalBlock(data, 0, data.Length)); return Join(c, mac.ComputeHash(c)); }
        }
    }
    static byte[] Unseal(byte[] k, byte[] s)
    {
        if (s.Length < 64) throw new CryptographicException(Lang.T("The data is truncated."));
        using (var aes = Aes.Create()) using (var mac = new HMACSHA256(Cut(k, 32, 32)))
        {
            byte[] want = mac.ComputeHash(s, 0, s.Length - 32); int diff = 0;
            for (int i = 0; i < 32; i++) diff |= want[i] ^ s[s.Length - 32 + i];
            if (diff != 0) throw new CryptographicException(Lang.T("Wrong password or damaged data."));
            aes.Key = Cut(k, 0, 32); aes.IV = Cut(s, 0, 16);
            using (var d = aes.CreateDecryptor()) return d.TransformFinalBlock(s, 16, s.Length - 48);
        }
    }
    // PBKDF2-HMAC-SHA256 from Windows itself; the managed .NET Framework version is many times slower.
    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptOpenAlgorithmProvider(out IntPtr h, string id, string impl, uint flags);
    [DllImport("bcrypt.dll")] static extern int BCryptCloseAlgorithmProvider(IntPtr h, uint flags);
    [DllImport("bcrypt.dll")] static extern int BCryptDeriveKeyPBKDF2(IntPtr h, byte[] pw, int npw, byte[] salt, int nsalt, ulong rounds, byte[] o, int no, uint flags);
    // One 32-byte PBKDF2 result, expanded into separate encryption and authentication keys.
    static byte[] Derive(string password, byte[] salt, int rounds)
    {
        using (var m = new HMACSHA256(Pbkdf2(password, salt, rounds))) return Join(m.ComputeHash(Encoding.ASCII.GetBytes("LightNote enc")), m.ComputeHash(Encoding.ASCII.GetBytes("LightNote mac")));
    }
    public static byte[] Pbkdf2(string password, byte[] salt, int rounds)
    {
        IntPtr h; byte[] pw = Encoding.UTF8.GetBytes(password), o = new byte[32];
        if (BCryptOpenAlgorithmProvider(out h, "SHA256", null, 8) != 0) throw new CryptographicException(Lang.T("SHA256 is not available.")); // 8 = HMAC
        try { if (BCryptDeriveKeyPBKDF2(h, pw, pw.Length, salt, salt.Length, (ulong)rounds, o, o.Length, 0) != 0) throw new CryptographicException(Lang.T("PBKDF2 failed.")); }
        finally { BCryptCloseAlgorithmProvider(h, 0); }
        return o;
    }

    public static byte[] Encrypt(byte[] b)
    {
        if (mode == Mode.Windows) return ProtectedData.Protect(b, null, DataProtectionScope.CurrentUser);
        return mode == Mode.None ? Join(Open_, b) : Join(Magic, Seal(key, b));
    }
    public static byte[] Decrypt(byte[] b)
    {
        if (Has(b, Open_)) return Cut(b, 4, b.Length - 4);
        if (!Has(b, Magic)) return ProtectedData.Unprotect(b, null, DataProtectionScope.CurrentUser);
        if (key == null) throw new CryptographicException(Lang.T("A password is required."));
        return Unseal(key, Cut(b, 4, b.Length - 4));
    }

    // key.dat holds a random key, itself encrypted with the password; changing the password does not touch the data.
    public static void SetPassword(string dataDir, string password)
    {
        string f = Path.Combine(dataDir, "key.dat"); Directory.CreateDirectory(dataDir);
        if (password.Length == 0) { Workspace.AtomicWrite(f, Encoding.ASCII.GetBytes("LNK0")); mode = Mode.None; key = null; file = f; return; }
        byte[] k = mode == Mode.Password && file == f ? key : Random(64), salt = Random(16);
        Workspace.AtomicWrite(f, Join(Encoding.ASCII.GetBytes("LNK1"), BitConverter.GetBytes(Rounds), salt, Seal(Derive(password, salt, Rounds), k)));
        mode = Mode.Password; key = k; file = f;
    }
    public static bool Unlock(string dataDir, string password)
    {
        string f = Path.Combine(dataDir, "key.dat"); byte[] b = File.ReadAllBytes(f);
        if (Has(b, Encoding.ASCII.GetBytes("LNK0"))) { mode = Mode.None; key = null; file = f; return true; }
        if (!Has(b, Encoding.ASCII.GetBytes("LNK1")) || b.Length < 24 + 64) throw new InvalidDataException(Lang.T("key.dat is damaged."));
        int rounds = BitConverter.ToInt32(b, 4); if (rounds < 1000 || rounds > 10000000) throw new InvalidDataException(Lang.T("key.dat is damaged."));
        try { key = Unseal(Derive(password, Cut(b, 8, 16), rounds), Cut(b, 24, b.Length - 24)); }
        catch (CryptographicException) { return false; }
        mode = Mode.Password; file = f; return true;
    }
    public static void UseWindows() { mode = Mode.Windows; key = null; file = null; }

    // Returns false when the user cancels: the app must then not start, so nothing gets overwritten.
    public static bool Start(string dataDir)
    {
        string f = Path.Combine(dataDir, "key.dat");
        if (!File.Exists(f))
        {
            using (var d = new PasswordForm(true)) { if (d.ShowDialog() != DialogResult.OK) return false; SetPassword(dataDir, d.Password); return true; }
        }
        if (Has(File.ReadAllBytes(f), Encoding.ASCII.GetBytes("LNK0"))) return Unlock(dataDir, "");
        string error = "";
        for (;;)
            using (var d = new PasswordForm(false, error)) { if (d.ShowDialog() != DialogResult.OK) return false; if (Unlock(dataDir, d.Password)) return true; error = Lang.T("Wrong password, try again."); }
    }
    public static bool Change(IWin32Window owner)
    {
        using (var d = new PasswordForm(true)) { if (d.ShowDialog(owner) != DialogResult.OK || d.Password.Length == 0) return false; SetPassword(Path.GetDirectoryName(file), d.Password); return true; }
    }
}

public class PasswordForm : Form
{
    readonly TextBox a = new TextBox { Left = 14, Width = 332, UseSystemPasswordChar = true }, b = new TextBox { Left = 14, Width = 332, UseSystemPasswordChar = true };
    public string Password { get { return a.Text; } }
    public PasswordForm(bool create, string error = "")
    {
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Segoe UI", 9f);
        Text = "LightNote Portable"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        var info = new Label { Left = 14, Top = 12, Width = 332, Height = create ? 70 : 20, Text = create ? Lang.T("Create a password to lock Memory and unsaved tabs. You will need it every time you open LightNote Portable, and it cannot be recovered.\nLeave it blank for no lock (data is not encrypted).") : Lang.T("Enter your password:") };
        a.Top = create ? 90 : 36; b.Top = 144; int y = create ? 188 : 88;
        var err = new Label { Left = 14, Top = create ? 192 : 64, Width = 160, AutoSize = true, ForeColor = Color.Firebrick, Text = error };
        var ok = new Button { Text = "OK", Left = 176, Top = y, Width = 80, DialogResult = DialogResult.OK }; var no = new Button { Text = Lang.T("Cancel"), Left = 266, Top = y, Width = 80, DialogResult = DialogResult.Cancel };
        Controls.Add(info); if (create) { info.Height = 64; Controls.Add(new Label { Text = "Password", Left = 14, Top = 82, AutoSize = true }); a.Top = 100; Controls.Add(a); Controls.Add(new Label { Text = Lang.T("Repeat password"), Left = 14, Top = 132, AutoSize = true }); b.Top = 150; Controls.Add(b); } else Controls.Add(a);
        Controls.Add(err); Controls.Add(ok); Controls.Add(no); ClientSize = new Size(360, y + 38); AcceptButton = ok; CancelButton = no;
        FormClosing += delegate(object s, FormClosingEventArgs e) { if (create && DialogResult == DialogResult.OK && a.Text != b.Text) { err.Text = Lang.T("Passwords do not match."); e.Cancel = true; } };
    }
}
