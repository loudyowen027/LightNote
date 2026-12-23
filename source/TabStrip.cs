using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

public class TabStrip : Control
{
    public Func<int> Count; public Func<int, string> Title; public Func<int, bool> Dirty;
    public event Action<int> Picked, CloseClicked; public event Action NewClicked; public event Action<int, int> Moved;
    public event Action<int, Point> TearMove, TearDrop, MenuAsked; public event Action TearEnd;
    public Theme Theme = Theme.All[1];
    int active, offset, hover = -1, drag = -1; bool hoverX, torn; Point down;
    readonly float k;

    public TabStrip()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f;
        Dock = DockStyle.Top; Height = 24; Font = new Font("Segoe UI", 8.25f);
    }

    int Px(int v) { return (int)(v * k); }
    int Room { get { return Math.Max(1, Width - Px(26)); } }
    int TabW { get { return Math.Max(Px(64), Math.Min(Px(124), Room / Math.Max(1, Count()))); } }
    Rectangle Tab(int i) { return new Rectangle(i * TabW - offset, 0, TabW, Height); }
    Rectangle Cross(int i) { var r = Tab(i); return new Rectangle(r.Right - Px(18), (Height - Px(14)) / 2, Px(14), Px(14)); }
    Rectangle Plus { get { return new Rectangle(Math.Min(Count() * TabW - offset, Room) + Px(2), (Height - Px(20)) / 2, Px(22), Px(20)); } }
    int Hit(Point p)
    {
        if (p.X < 0 || p.X >= Room) return -1;
        int i = (p.X + offset) / TabW;
        return i < Count() ? i : -1;
    }
    void Clamp() { offset = Math.Max(0, Math.Min(offset, Count() * TabW - Room)); }

    public void Show(int index)
    {
        active = index;
        if (index * TabW < offset) offset = index * TabW;
        if ((index + 1) * TabW > offset + Room) offset = (index + 1) * TabW - Room;
        Clamp(); Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Theme.Bar); Clamp();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.SetClip(new Rectangle(0, 0, Room, Height));
        for (int i = 0; i < Count(); i++)
        {
            Rectangle r = Tab(i); if (r.Right < 0 || r.Left > Room) continue;
            Color back = i == active ? Theme.Back : i == hover ? Theme.Hover : Theme.Bar;
            using (var b = new SolidBrush(back)) g.FillRectangle(b, r);
            using (var p = new Pen(Theme.Hover)) g.DrawLine(p, r.Right - 1, Px(6), r.Right - 1, Height - Px(6));
            var tr = new Rectangle(r.Left + Px(6), 0, r.Width - Px(24), Height);
            TextRenderer.DrawText(g, Title(i), Font, tr, Theme.Fore, back, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping);
            Rectangle x = Cross(i); bool overX = i == hover && hoverX;
            if (Dirty(i) && !overX) using (var b = new SolidBrush(Theme.Fore)) g.FillEllipse(b, x.X + x.Width / 2 - Px(3), x.Y + x.Height / 2 - Px(3), Px(6), Px(6));
            else if (i == active || i == hover)
                using (var p = new Pen(Theme.Fore, overX ? 2 * k : k)) { int m = Px(4); g.DrawLine(p, x.Left + m, x.Top + m, x.Right - m, x.Bottom - m); g.DrawLine(p, x.Right - m, x.Top + m, x.Left + m, x.Bottom - m); }
        }
        g.ResetClip();
        Rectangle q = Plus; int cx = q.X + q.Width / 2, cy = q.Y + q.Height / 2, l = Px(4);
        using (var p = new Pen(Theme.Fore, 1.5f * k)) { g.DrawLine(p, cx - l, cy, cx + l, cy); g.DrawLine(p, cx, cy - l, cx, cy + l); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int i = Hit(e.Location);
        if (e.Button == MouseButtons.Middle) { if (i >= 0) CloseClicked(i); return; }
        if (e.Button == MouseButtons.Right) { if (i >= 0) { Picked(i); MenuAsked(i, e.Location); } return; }
        if (e.Button != MouseButtons.Left) return;
        if (Plus.Contains(e.Location)) { NewClicked(); return; }
        if (i < 0) { if (e.Clicks == 2) NewClicked(); return; }
        if (Cross(i).Contains(e.Location)) { CloseClicked(i); return; }
        drag = i; down = e.Location; Picked(i);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = Hit(e.Location);
        if (drag >= 0) // reset on button up and on capture loss
        {
            // Pulled clearly out of the strip: tear the tab off. Back inside: plain reordering again.
            bool inside = e.X > -Px(20) && e.X < Width + Px(20) && e.Y > -Px(14) && e.Y < Height + Px(14);
            if (!inside) { torn = true; TearMove(drag, PointToScreen(e.Location)); }
            else
            {
                if (torn) { torn = false; TearEnd(); }
                if (i >= 0 && i != drag && Math.Abs(e.X - down.X) > Px(5)) { Moved(drag, i); drag = i; }
            }
            return;
        }
        bool x = i >= 0 && Cross(i).Contains(e.Location);
        if (i != hover || x != hoverX) { hover = i; hoverX = x; Invalidate(); }
    }
    public void CancelDrag() { bool t = torn; drag = -1; torn = false; if (t) TearEnd(); }
    public bool Dragging { get { return torn; } }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x202) // button up: read the state before the base class releases the mouse capture
        {
            int d = drag; bool t = torn; CancelDrag();
            long xy = m.LParam.ToInt64(); Point at = PointToScreen(new Point((short)(xy & 0xFFFF), (short)((xy >> 16) & 0xFFFF)));
            base.WndProc(ref m);
            if (t && d >= 0 && d < Count()) TearDrop(d, at);
            return;
        }
        if (m.Msg == 0x215) CancelDrag();
        base.WndProc(ref m);
    }
    // Where a tab dropped at this screen position should go.
    public int DropIndex(Point screen)
    {
        Point p = PointToClient(screen);
        if (!ClientRectangle.Contains(p)) return Count();
        return Math.Max(0, Math.Min(Count(), (p.X + offset + TabW / 2) / TabW));
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; hoverX = false; Invalidate(); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); offset -= Math.Sign(e.Delta) * Px(90); Clamp(); Invalidate(); }
}
