using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

// Never hands foreign RTF to the RichEdit control. The input is parsed and a NEW document is
// written containing only text, line breaks, tabs and PNG/JPEG images. Everything else
// (OLE objects, macros, links, templates, WMF/EMF) has no way through.
public class SafeRtf
{
    public int Images;
    public int Blocked;
    public bool Styled;   // had bold, colours, links... which LightNote does not keep
    public string Body = "";
    public readonly List<TableRow> Rows = new List<TableRow>();
    public bool Rich { get { return Images > 0 || Rows.Count > 0; } }   // needs .rtf, plain text would lose it

    public class TableRow
    {
        public List<string> Cells = new List<string>();   // already clean RTF
        public List<int> Edges = new List<int>();         // right edge of each cell in twips
        public int Height; // minimum height in twips, 0 = automatic
        public string ToRtf()
        {
            var b = new StringBuilder("\\trowd\\trgaph80\\trleft0" + (Height > 0 ? "\\trrh" + Height : ""));
            int last = 0;
            for (int i = 0; i < Cells.Count; i++)
            {
                int x = i < Edges.Count ? Edges[i] : last + 1800;
                x = Math.Max(last + 200, Math.Min(x, 31000 + i)); last = x;
                foreach (string side in new[] { "t", "l", "b", "r" }) b.Append("\\clbrdr").Append(side).Append("\\brdrs\\brdrw10\\brdrcf2");
                b.Append("\\cellx").Append(x);
            }
            b.Append("\r\n\\pard\\intbl ");
            foreach (string c in Cells) b.Append(c).Append("\\cell ");
            return b.Append("\\row\\pard\r\n").ToString();
        }
    }

    public static string Escape(string t) { var b = new StringBuilder(); foreach (char c in t) AppendChar(b, c); return b.ToString(); }

    class State
    {
        public bool Skip, FontTable, Pict;
        public int Uc = 1, CodePage;
        public State Copy() { return (State)MemberwiseClone(); }
    }

    static readonly HashSet<string> SkipDest = new HashSet<string>(new[] {
        "colortbl", "stylesheet", "info", "header", "headerl", "headerr", "headerf", "footer", "footerl",
        "footerr", "footerf", "footnote", "object", "objdata", "objclass", "objname", "fldinst", "nonshppict",
        "template", "filetbl", "listtable", "listoverridetable", "revtbl", "private", "xe", "tc", "txe", "rxe",
        "bkmkstart", "bkmkend", "comment", "datafield", "themedata", "datastore", "generator" });
    static readonly HashSet<string> Dangerous = new HashSet<string>(new[] {
        "object", "objdata", "template", "datastore" });

    static readonly HashSet<string> Style = new HashSet<string>(new[] { "b", "i", "ul", "strike", "highlight", "cb", "field", "qc", "qr", "qj", "li", "fi", "super", "sub", "pntext", "ls" });
    StringBuilder o = new StringBuilder();
    readonly List<byte> pending = new List<byte>();
    int pendingCp;

    public static SafeRtf Parse(string s)
    {
        var r = new SafeRtf();
        r.Run(s);
        r.Body = r.o.ToString(); r.o = null; // with images this is tens of MB: do not keep it twice
        return r;
    }

    public string ToRtf(string font, float size, Color c)
    {
        var f = new StringBuilder();
        foreach (char ch in font) if (ch != ';') AppendChar(f, ch);
        return "{\\rtf1\\ansi\\ansicpg1252\\deff0\\uc1{\\fonttbl{\\f0\\fnil " + f + ";}}"
            + "{\\colortbl ;\\red" + c.R + "\\green" + c.G + "\\blue" + c.B + ";\\red128\\green128\\blue128;}\r\n"
            + "\\pard\\cf1\\f0\\fs" + (int)Math.Round(size * 2) + " " + Body + "}";
    }

    public static string Picture(byte[] data, bool png, int w, int h, int wTwips, int hTwips)
    {
        var sb = new StringBuilder(data.Length * 2 + 120);
        sb.Append("{\\pict").Append(png ? "\\pngblip" : "\\jpegblip")
          .Append("\\picw").Append(w).Append("\\pich").Append(h)
          .Append("\\picwgoal").Append(wTwips).Append("\\pichgoal").Append(hTwips).Append("\r\n");
        const string hex = "0123456789abcdef";
        for (int i = 0; i < data.Length; i++)
        {
            sb.Append(hex[data[i] >> 4]).Append(hex[data[i] & 15]);
            if (i % 64 == 63) sb.Append("\r\n");
        }
        return sb.Append("}").ToString();
    }

    static void AppendChar(StringBuilder b, char c)
    {
        if (c == '\\' || c == '{' || c == '}') b.Append('\\').Append(c);
        else if (c == '\t') b.Append("\\tab ");
        else if (c >= 32 && c < 127) b.Append(c);
        else if (c >= 127) b.Append("\\u").Append((int)(short)c).Append('?');
    }

    void Flush()
    {
        if (pending.Count == 0) return;
        string t;
        try { t = Encoding.GetEncoding(pendingCp).GetString(pending.ToArray()); }
        catch (Exception) { t = Encoding.GetEncoding(1252).GetString(pending.ToArray()); }
        pending.Clear();
        foreach (char c in t) AppendChar(o, c);
    }

    static int CharsetToCp(int cs, int def)
    {
        switch (cs)
        {
            case 0: return 1252; case 128: return 932; case 129: return 949; case 134: return 936;
            case 136: return 950; case 161: return 1253; case 162: return 1254; case 163: return 1258;
            case 177: return 1255; case 178: return 1256; case 186: return 1257; case 204: return 1251;
            case 222: return 874; case 238: return 1250; default: return def;
        }
    }

    static int Hex(char c)
    {
        if (c >= '0' && c <= '9') return c - '0';
        if (c >= 'a' && c <= 'f') return c - 'a' + 10;
        if (c >= 'A' && c <= 'F') return c - 'A' + 10;
        return -1;
    }

    void Run(string s)
    {
        int defCp = 1252, curFont = 0, uSkip = 0;
        var fonts = new Dictionary<int, int>();
        var stack = new Stack<State>();
        var st = new State { CodePage = defCp };
        List<byte> pic = null; int nibble = -1, wGoal = 0, hGoal = 0, sx = 100, sy = 100; bool picOk = false;
        int n = s.Length, i = 0;
        TableRow row = null; int cellStart = 0, paraStart = 0; var edges = new List<int>(); int rowHeight = 0;

        while (i < n)
        {
            char c = s[i++];
            if (c == '{')
            {
                Flush(); uSkip = 0;
                if (stack.Count > 2000) throw new InvalidDataException(Lang.T("Damaged RTF (nested too deeply)."));
                stack.Push(st); st = st.Copy();
                continue;
            }
            if (c == '}')
            {
                Flush(); uSkip = 0;
                if (stack.Count == 0) break;
                State prev = stack.Pop();
                if (st.Pict && !prev.Pict && pic != null)
                {
                    if (!picOk || !EmitPicture(pic.ToArray(), wGoal, hGoal, sx, sy)) Blocked++;
                    pic = null;
                }
                st = prev;
                if (stack.Count == 0) break;
                continue;
            }
            if (c == '\r' || c == '\n' || c == '\0') continue;

            if (c != '\\')
            {
                if (st.Skip || st.FontTable) continue;
                if (st.Pict)
                {
                    int h = Hex(c);
                    if (h < 0 || pic == null) continue;
                    if (nibble < 0) nibble = h; else { pic.Add((byte)(nibble << 4 | h)); nibble = -1; }
                    continue;
                }
                if (uSkip > 0) { uSkip--; continue; }
                // A raw ASCII byte may be the trail byte of a double-byte character.
                if (c >= 128 || pending.Count > 0) { AddByte((byte)c, st.CodePage); continue; }
                AppendChar(o, c);
                continue;
            }

            if (i >= n) break;
            c = s[i++];
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')))
            {
                if (c == '\'')
                {
                    int a = i < n ? Hex(s[i]) : -1, b = i + 1 < n ? Hex(s[i + 1]) : -1;
                    if (a < 0 || b < 0) continue;
                    i += 2;
                    if (st.Skip || st.FontTable || st.Pict) continue;
                    if (uSkip > 0) { uSkip--; continue; }
                    AddByte((byte)(a << 4 | b), st.CodePage);
                    continue;
                }
                Flush();
                if (c == '*')
                {
                    // Optional destination: drop it, except the wrapper Word uses for pictures.
                    if (string.CompareOrdinal(s, i, "\\shppict", 0, 8) != 0)
                    {
                        if (!st.Skip && string.CompareOrdinal(s, i, "\\obj", 0, 4) == 0) Blocked++;
                        st.Skip = true;
                    }
                    continue;
                }
                if (st.Skip || st.FontTable || st.Pict) continue;
                if (uSkip > 0) { uSkip--; continue; }
                if (c == '\\' || c == '{' || c == '}') AppendChar(o, c);
                else if (c == '~') AppendChar(o, '\u00a0');
                else if (c == '_') AppendChar(o, '-');
                else if (c == '\r' || c == '\n') o.Append("\\par\r\n");
                continue;
            }

            int start = i - 1;
            while (i < n && ((s[i] >= 'a' && s[i] <= 'z') || (s[i] >= 'A' && s[i] <= 'Z'))) i++;
            string w = s.Substring(start, i - start);
            int ps = i;
            if (i < n && s[i] == '-') i++;
            while (i < n && s[i] >= '0' && s[i] <= '9') i++;
            int p; bool has = int.TryParse(s.Substring(ps, i - ps), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out p);
            if (i < n && s[i] == ' ') i++;

            if (w == "bin")
            {
                if (has && p > 0) i = (int)Math.Min((long)n, (long)i + p);
                picOk = false;
                continue;
            }
            if (st.Skip) { continue; }
            Flush();
            if (SkipDest.Contains(w))
            {
                if (Dangerous.Contains(w)) Blocked++;
                st.Skip = true;
                continue;
            }
            if (st.Pict)
            {
                switch (w)
                {
                    case "pngblip": case "jpegblip": picOk = true; break;
                    case "picwgoal": wGoal = p; break;
                    case "pichgoal": hGoal = p; break;
                    case "picscalex": sx = p; break;
                    case "picscaley": sy = p; break;
                }
                continue;
            }
            if (st.FontTable)
            {
                if (w == "f") curFont = p;
                else if (w == "fcharset") fonts[curFont] = CharsetToCp(p, defCp);
                continue;
            }
            if (uSkip > 0) { uSkip--; continue; }
            if ((!has || p != 0) && Style.Contains(w)) Styled = true;
            switch (w)
            {
                case "fonttbl": st.FontTable = true; break;
                case "pict":
                    st.Pict = true; pic = new List<byte>(); nibble = -1; picOk = false;
                    wGoal = hGoal = 0; sx = sy = 100; break;
                case "ansicpg": if (p > 0) { defCp = p; st.CodePage = p; } break;
                case "f": int cp; st.CodePage = fonts.TryGetValue(p, out cp) ? cp : defCp; break;
                case "plain": st.CodePage = defCp; break;
                case "uc": st.Uc = Math.Max(0, Math.Min(p, 16)); break;
                case "u": if (has) { AppendChar(o, (char)(ushort)p); uSkip = st.Uc; } break;
                case "par": case "sect": case "page": case "nestrow":
                    o.Append("\\par\r\n"); if (row == null) paraStart = o.Length; break;
                case "trowd":
                    edges = new List<int>(); rowHeight = 0;
                    if (row == null) { row = new TableRow(); cellStart = o.Length; }
                    break;
                case "trrh": rowHeight = Math.Max(0, Math.Min(p, 15000)); break; // negative = a filtered row: always written back visible
                case "cellx": if (has && edges.Count < 60) edges.Add(p); break;
                case "cell":
                    if (row == null) { row = new TableRow(); cellStart = paraStart; }
                    if (row.Cells.Count >= 60) { o.Append("\\tab "); break; }
                    row.Cells.Add(o.ToString(cellStart, o.Length - cellStart)); o.Length = cellStart;
                    break;
                case "row":
                    if (row != null && row.Cells.Count > 0)
                    {
                        o.Length = cellStart; row.Edges = edges; row.Height = rowHeight; edges = new List<int>(edges);
                        Rows.Add(row); o.Append(row.ToRtf());
                    }
                    row = null; paraStart = o.Length;
                    break;
                case "line": o.Append("\\line\r\n"); break;
                case "tab": case "nestcell": o.Append("\\tab "); break;
                case "emdash": AppendChar(o, '\u2014'); break;
                case "endash": AppendChar(o, '\u2013'); break;
                case "bullet": AppendChar(o, '\u2022'); break;
                case "lquote": AppendChar(o, '\u2018'); break;
                case "rquote": AppendChar(o, '\u2019'); break;
                case "ldblquote": AppendChar(o, '\u201c'); break;
                case "rdblquote": AppendChar(o, '\u201d'); break;
            }
        }
        Flush();
        // Truncated table row: keep its text.
        if (row != null && row.Cells.Count > 0) o.Insert(cellStart, string.Join("\\tab ", row.Cells.ToArray()) + "\\tab ");
    }

    void AddByte(byte b, int cp)
    {
        if (pending.Count > 0 && pendingCp != cp) Flush();
        pendingCp = cp;
        pending.Add(b);
    }

    bool EmitPicture(byte[] d, int wg, int hg, int sx, int sy)
    {
        bool png = d.Length > 8 && d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47;
        bool jpg = d.Length > 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF;
        if (!png && !jpg) return false;
        try
        {
            using (var ms = new MemoryStream(d))
            using (var im = Image.FromStream(ms, false, true))
            {
                if ((long)im.Width * im.Height > 100000000L) return false;
                if (wg <= 0 || wg > 100000) wg = im.Width * 15;
                if (hg <= 0 || hg > 100000) hg = im.Height * 15;
                if (sx > 0 && sx <= 1000) wg = Math.Max(1, wg * sx / 100);
                if (sy > 0 && sy <= 1000) hg = Math.Max(1, hg * sy / 100);
                o.Append(Picture(d, png, im.Width, im.Height, wg, hg));
                Images++;
                return true;
            }
        }
        catch (Exception) { return false; }
    }
}
