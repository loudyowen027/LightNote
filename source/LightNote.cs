using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("LightNote")]
[assembly: AssemblyProduct("LightNote")]
[assembly: AssemblyCompany("loudyowen027")]
[assembly: AssemblyCopyright("Copyright (c) 2026 loudyowen027")]
[assembly: AssemblyVersion("1.4.0.0")]
// Selects the modern RichEdit control (needed for native PNG images).
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

static class Native
{
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, int flags);
    [DllImport("ole32.dll")] public static extern int RevokeDragDrop(IntPtr h);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr h, string app, string id);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("kernel32.dll")] public static extern bool SetDefaultDllDirectories(uint f);
    [DllImport("amsi.dll", CharSet = CharSet.Unicode)] public static extern int AmsiInitialize(string app, out IntPtr ctx);
    [DllImport("amsi.dll")] public static extern void AmsiUninitialize(IntPtr ctx);
    [DllImport("amsi.dll", CharSet = CharSet.Unicode)] public static extern int AmsiScanBuffer(IntPtr ctx, byte[] b, uint len, string name, IntPtr session, out int result);
}

public enum ScanResult { Clean, Malware, Unavailable }

public static class Antivirus
{
    // Asks the antivirus installed on this PC (e.g. Microsoft Defender) to scan the content.
    public static ScanResult Scan(byte[] data, string name)
    {
        if (data.Length == 0) return ScanResult.Clean;
        IntPtr ctx = IntPtr.Zero;
        try
        {
            if (Native.AmsiInitialize("LightNote", out ctx) != 0) return ScanResult.Unavailable;
            int r;
            if (Native.AmsiScanBuffer(ctx, data, (uint)data.Length, name, IntPtr.Zero, out r) != 0) return ScanResult.Unavailable;
            return r >= 16384 ? ScanResult.Malware : ScanResult.Clean; // 16384+ = blocked by admin, 32768+ = malware
        }
        catch (DllNotFoundException) { return ScanResult.Unavailable; }
        finally { if (ctx != IntPtr.Zero) Native.AmsiUninitialize(ctx); }
    }
}

public class Theme
{
    public string Name; public Color Back, Fore, Bar, Hover; public bool Dark;
    public static readonly Theme[] All = {
        new Theme { Name = "White", Back = Color.White, Fore = Color.FromArgb(30,30,30), Bar = Color.FromArgb(243,243,243), Hover = Color.FromArgb(215,225,238) },
        new Theme { Name = "Gray", Back = Color.FromArgb(48,56,65), Fore = Color.FromArgb(216,222,233), Bar = Color.FromArgb(38,45,52), Hover = Color.FromArgb(70,82,94), Dark = true },
        new Theme { Name = "Black", Back = Color.Black, Fore = Color.FromArgb(225,225,225), Bar = Color.FromArgb(22,22,22), Hover = Color.FromArgb(55,55,55), Dark = true } };
    public static Theme Find(string n)
    {
        foreach (var t in All) if (t.Name == n) return t;
        return All[1];
    }
}

class MenuColors : ProfessionalColorTable
{
    readonly Theme t;
    public MenuColors(Theme t) { this.t = t; UseSystemColors = false; }
    public override Color MenuStripGradientBegin { get { return t.Bar; } }
    public override Color MenuStripGradientEnd { get { return t.Bar; } }
    public override Color ToolStripDropDownBackground { get { return t.Bar; } }
    public override Color ImageMarginGradientBegin { get { return t.Bar; } }
    public override Color ImageMarginGradientMiddle { get { return t.Bar; } }
    public override Color ImageMarginGradientEnd { get { return t.Bar; } }
    public override Color MenuItemSelected { get { return t.Hover; } }
    public override Color MenuItemSelectedGradientBegin { get { return t.Hover; } }
    public override Color MenuItemSelectedGradientEnd { get { return t.Hover; } }
    public override Color MenuItemPressedGradientBegin { get { return t.Hover; } }
    public override Color MenuItemPressedGradientEnd { get { return t.Hover; } }
    public override Color MenuItemBorder { get { return t.Hover; } }
    public override Color MenuBorder { get { return t.Hover; } }
    public override Color SeparatorDark { get { return t.Hover; } }
    public override Color SeparatorLight { get { return t.Bar; } }
    public override Color CheckBackground { get { return t.Hover; } }
    public override Color CheckSelectedBackground { get { return t.Hover; } }
    public override Color CheckPressedBackground { get { return t.Hover; } }
    public override Color ButtonSelectedBorder { get { return t.Fore; } }
}

class MenuRenderer : ToolStripProfessionalRenderer
{
    readonly Theme t;
    public MenuRenderer(Theme t) : base(new MenuColors(t)) { this.t = t; RoundedEdges = false; }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = t.Fore; base.OnRenderItemText(e); }
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = t.Fore; base.OnRenderArrow(e); }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        TextRenderer.DrawText(e.Graphics, "\u2713", e.Item.Font, e.ImageRectangle, t.Fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { if (e.ToolStrip is ToolStripDropDown) base.OnRenderToolStripBorder(e); }
}

