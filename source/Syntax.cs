using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text.RegularExpressions;

// Small hand-written highlighter. Classes: 0 text, 1 keyword, 2 control, 3 string, 4 comment, 5 number, 6 type, 7 function, 8 property
public static class Syntax
{
    public class Lang
    {
        public string Name, Ext, Quotes = "\"'", Open, Close; public string[] Line = new string[0];
        public HashSet<string> Kw, Ctl, Types; public int Mode; public bool NoCase, UpperTypes, NoEscape;
        public Regex[] Strong = new Regex[0], Weak = new Regex[0];
    }
    public class Region { public int Start, End; public Lang Lang; }

    static readonly Color[] Dark = { Color.Empty, C(0x569CD6), C(0xC586C0), C(0xCE9178), C(0x6A9955), C(0xB5CEA8), C(0x4EC9B0), C(0xDCDCAA), C(0x9CDCFE) };
    static readonly Color[] Light = { Color.Empty, C(0x0000FF), C(0xAF00DB), C(0xA31515), C(0x008000), C(0x098658), C(0x267F99), C(0x795E26), C(0x001080) };
    static Color C(int rgb) { return Color.FromArgb(unchecked((int)0xFF000000) | rgb); }
    public static Color ColorOf(int cls, Theme t) { return cls <= 0 || cls > 8 ? t.Fore : (t.Dark ? Dark : Light)[cls]; }

    const string CtlC = "if else for while do switch case default break continue return goto throw try catch finally yield await foreach in of";
    public static readonly List<Lang> All = Build();

    static HashSet<string> W(string s, bool nocase = false) { return new HashSet<string>(s.Split(' '), nocase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal); }
    static Regex[] R(params string[] p)
    {
        return Array.ConvertAll(p, delegate(string x) { return new Regex(x, RegexOptions.Multiline | RegexOptions.Compiled & 0, TimeSpan.FromMilliseconds(200)); });
    }
    static Lang CLike(string name, string ext, string kw, string types, Regex[] strong, Regex[] weak)
    {
        return new Lang { Name = name, Ext = ext, Kw = W(kw), Ctl = W(CtlC), Types = W(types), Line = new[] { "//" }, Open = "/*", Close = "*/", UpperTypes = true, Strong = strong, Weak = weak };
    }

    static List<Lang> Build()
    {
        var l = new List<Lang>();
        const string prim = "int long short byte char float double bool void";
        l.Add(CLike("JavaScript / TypeScript", ".js .jsx .ts .tsx .mjs .cjs", "const let var function class extends new this super typeof instanceof delete import export from as async static get set null undefined true false void interface type enum implements public private protected readonly declare namespace", "string number boolean any unknown never object",
            R(@"\b(const|let|var)\s+[\w${\[][^=\n]*=", @"\bfunction\b\s*\w*\s*\(", @"\bconsole\.\w+\(", @"^\s*import\b.*\bfrom\s+['""]", @"\bdocument\.\w+"), R(@"=>", @"===|!==")));
        l[0].Quotes = "\"'`";
        l.Add(CLike("C#", ".cs", "abstract as base class const delegate enum event explicit extern false fixed get implicit interface internal is lock namespace new null object operator out override params partial private protected public readonly ref sealed set sizeof static string struct this true typeof unchecked unsafe using value var virtual volatile where async decimal uint ulong ushort sbyte dynamic " + prim, "String",
            R(@"^\s*using\s+[\w.]+;", @"^\s*namespace\s+[\w.]+", @"\bConsole\.(Write|Read)", @"\{\s*get;"), R(@"\b(public|private|protected|internal)\s+\w+.*[({;]\s*$")));
        l.Add(CLike("Java", ".java .kt", "abstract assert class const enum extends final implements import instanceof interface native new package private protected public static strictfp super synchronized this throws transient volatile true false null boolean var fun val when object override " + prim, "String",
            R(@"^\s*import\s+(java|javax|org|com|android)\.[\w.*]+;?", @"\bSystem\.out\.", @"\bpublic\s+static\s+void\s+main"), R(@"\bpublic\s+class\s")));
        l.Add(CLike("C / C++", ".c .h .cpp .hpp .cc .ino", "auto class const constexpr delete enum explicit extern false friend inline namespace new noexcept nullptr operator override private protected public register signed sizeof static struct template this true typedef typename union unsigned using virtual volatile NULL " + prim, "string vector map size_t uint8_t uint16_t uint32_t uint64_t int32_t int64_t",
            R(@"^\s*#include\s*[<""]", @"\bstd::", @"\bint\s+main\s*\("), R(@"\bprintf\s*\(", @"->\w+")));
        l.Add(CLike("Go", ".go", "package import func var const type struct interface map chan go defer select range nil true false fallthrough", "string int int64 int32 uint byte rune float64 error bool", R(@"^package\s+\w+\s*$", @"^func\s+(\(.*\)\s*)?\w+\("), R(@":=")));
        l[4].Quotes = "\"'`";
        l.Add(CLike("Rust", ".rs", "fn let mut pub struct enum impl trait use mod crate self Self super const static ref move match loop where as dyn unsafe async true false type", "i8 i16 i32 i64 u8 u16 u32 u64 usize isize f32 f64 bool str char", R(@"\bfn\s+\w+.*\{", @"\blet\s+mut\s", @"\b\w+!\("), R(@"^\s*use\s+\w+::")));
        l[5].Quotes = "\"";
        l.Add(CLike("PHP", ".php", "function class extends implements public private protected static const new echo print array true false null use namespace as global isset unset require require_once include include_once abstract final interface trait fn", "string int float bool", R(@"<\?php", @"\$\w+->\w+", @"\becho\s+['""$]"), R(@"\$\w+\s*=")));
        l[6].Line = new[] { "//", "#" };
        l.Add(new Lang { Name = "Python", Ext = ".py .pyw", Line = new[] { "#" }, UpperTypes = true, Kw = W("def class lambda None True False and or not is in global nonlocal self async"), Ctl = W("if elif else for while break continue return try except finally raise with as import from pass yield await assert del match case"), Types = W("int str float bool list dict set tuple bytes object"),
            Strong = R(@"^\s*(async\s+)?def\s+\w+\s*\(.*", @"^\s*(from\s+[\w.]+\s+)import\s+\w", @"^\s*import\s+\w+(\s+as\s+\w+)?\s*$", @"^\s*(elif|except|with)\b.*:\s*$", @"^\s*class\s+\w+.*:\s*$", @"^\s*(for\s+\w+.*\sin\s|if\s|while\s).*:\s*$"), Weak = R(@"\bprint\(") });
        l.Add(new Lang { Name = "SQL", Ext = ".sql", NoCase = true, NoEscape = true, Line = new[] { "--" }, Open = "/*", Close = "*/", Kw = W("select from where insert into values update set delete create table alter drop index view join inner left right outer full on group by order having limit offset union all distinct as and or not null is in like between exists primary key foreign references default unique top with asc desc begin commit rollback database if", true), Ctl = W("case when then else end", true), Types = W("int integer bigint varchar nvarchar char text date datetime timestamp decimal numeric float boolean bit", true),
            Strong = R(@"(?i)^\s*select\b[\s\S]{1,400}?^?\s*\bfrom\s+[\w\[`""]", @"(?i)^\s*insert\s+into\s+\S+", @"(?i)^\s*update\s+\S+\s+set\s", @"(?i)^\s*delete\s+from\s", @"(?i)^\s*(create|alter|drop)\s+(table|view|index|database)\s") });
        l.Add(new Lang { Name = "HTML / XML", Ext = ".html .htm .xml .svg .vue .xaml .csproj .config", Mode = 1, Strong = R(@"</[a-zA-Z][\w:-]*>", @"<!DOCTYPE|<\?xml", @"<(div|span|html|body|head|script|a|p|img|input|br)\b[^>]*>") });
        l.Add(new Lang { Name = "CSS", Ext = ".css .scss .less", Mode = 2, Open = "/*", Close = "*/", Strong = R(@"^[^\n{};=()]*[.#\w\]\*][^\n{};=()]*\{\s*\n?\s*[\w-]+\s*:[^;{}\n]+;", @"^\s*@(media|import|keyframes)\b") });
        l.Add(new Lang { Name = "JSON", Ext = ".json", Mode = 3, Quotes = "\"", Line = new[] { "//" }, Open = "/*", Close = "*/", Kw = W("true false null"), Ctl = W(""), Types = W(""), Strong = R(@"^\s*[\[{]\s*[\s\S]{0,50}?""[^""\n]+""\s*:") });
        l.Add(new Lang { Name = "PowerShell", Ext = ".ps1 .psm1", NoCase = true, NoEscape = true, Line = new[] { "#" }, Open = "<#", Close = "#>", Kw = W("function param begin process end filter class using", true), Ctl = W("if else elseif for foreach while do switch break continue return try catch finally throw in", true), Types = W(""),
            Strong = R(@"\b(Get|Set|New|Remove|Write|Start|Stop|Import|Select|Where|ForEach)-[A-Z]\w+"), Weak = R(@"^\s*\$\w+\s*=") });
        l.Add(new Lang { Name = "Shell / Batch", Ext = ".sh .bash .bat .cmd", Line = new[] { "#", "REM ", "::" }, Kw = W("echo cd export source alias sudo set local readonly unset exit apt npm git docker pip curl ls rm cp mv mkdir chmod grep sed awk cat"), Ctl = W("if then else elif fi for while do done case esac in function return break continue goto call"), Types = W(""),
            Strong = R(@"^#!", @"^\s*(sudo|apt-get|npm|git|docker|pip|curl|chmod)\s+[\w-]", @"^\s*(fi|done|esac)\s*$", @"(?i)^@echo off"), Weak = R(@"^\s*(cd|echo|export)\s") });
        l.Add(new Lang { Name = "YAML / INI", Ext = ".yml .yaml .ini .toml .env .properties", Mode = 4 });
        return l;
    }

    public static Lang Find(string name) { return All.Find(delegate(Lang x) { return x.Name == name; }); }

    static readonly Regex Codeish = new Regex(@"[;{}(\[,>)\]]\s*$|^\s*(//|#|--|/\*|\*/|<|@|\}|import |from |def |class |return\b|const |let |var |if |for |while |else|elif |try|except)|\w\s*[=:]=?\s*\S|\w\(.*\)|^\s*(?i:select|where|insert|update|delete|create|join|left|inner|order|group|values|set|and|or)\b|^\s*(sudo|npm|git|docker|pip|curl|cd|echo|export|fi|done)\b|\$\w|^\s*(pass|break|continue|do|then)\s*$");

    // mode: "" = automatic, "off", or a language name.
    public static List<Region> Regions(string t, string mode, string ext)
    {
        var r = new List<Region>();
        if (mode == "off") return r;
        Lang fix = mode.Length > 0 ? Find(mode) : null;
        if (fix == null && ext.Length > 1) fix = All.Find(delegate(Lang x) { return Array.IndexOf(x.Ext.Split(' '), ext) >= 0; });
        if (fix != null) { r.Add(new Region { Start = 0, End = t.Length, Lang = fix }); return r; }

        // ``` fenced blocks
        int at = 0;
        while ((at = t.IndexOf("```", at, StringComparison.Ordinal)) >= 0)
        {
            int nl = Eol(t, at), end = nl < t.Length ? t.IndexOf("```", nl, StringComparison.Ordinal) : -1;
            if (nl >= t.Length) break;
            if (end < 0) end = t.Length;
            string tag = t.Substring(at + 3, nl - at - 3).Trim().ToLowerInvariant();
            Lang f = tag.Length == 0 ? null : All.Find(delegate(Lang x) { return Array.IndexOf(x.Ext.Split(' '), "." + tag) >= 0 || x.Name.ToLowerInvariant().StartsWith(tag) || (tag == "typescript" && x == All[0]); });
            r.Add(new Region { Start = nl, End = end, Lang = f ?? Best(Unify(t.Substring(nl, end - nl))) ?? All[0] });
            at = end + 3; if (at >= t.Length) break;
        }
        if (r.Count > 0) return r;

        // Otherwise colour only paragraphs that look like code, so ordinary notes stay plain.
        int i = 0, start = -1, stop = 0; bool any = false;
        var parts = new List<Region>();
        while (i < t.Length)
        {
            int a = i, lines = 0, code = 0;
            while (i < t.Length)
            {
                int e = Eol(t, i); string line = t.Substring(i, Math.Min(e - i, 400)); i = e + 1;
                if (line.Trim().Length == 0) break;
                lines++; if (Codeish.IsMatch(line)) code++;
            }
            int b = Math.Min(i, t.Length);
            if (lines == 0) continue;
            if (code * 2 >= lines) { if (start < 0) start = a; stop = b; any = true; }
            else if (start >= 0) { parts.Add(new Region { Start = start, End = stop }); start = -1; }
        }
        if (start >= 0) parts.Add(new Region { Start = start, End = stop });
        if (!any) return r;
        foreach (Region p in parts)
        {
            p.Lang = Best(Unify(t.Substring(p.Start, Math.Min(p.End - p.Start, 20000))));
            if (p.Lang != null) r.Add(p);
        }
        return r;
    }

    static string Unify(string s) { return s.Replace('\r', '\n').Replace('\v', '\n').Replace('\a', '\n'); }

    static Lang Best(string s)
    {
        if (s.Length > 20000) s = s.Substring(0, 20000);
        Lang best = null; int top = 1;
        foreach (Lang l in All)
        {
            int score = 0;
            try
            {
                foreach (Regex x in l.Strong) score += 2 * Math.Min(4, x.Matches(s).Count);
                foreach (Regex x in l.Weak) score += Math.Min(3, x.Matches(s).Count);
            }
            catch (RegexMatchTimeoutException) { }
            if (score > top) { top = score; best = l; }
        }
        return best;
    }

    static bool IsEol(char c) { return c == '\r' || c == '\n' || c == '\v' || c == '\a' || c == '\uFFF9' || c == '\uFFFB'; }
    static int Eol(string t, int i) { while (i < t.Length && !IsEol(t[i])) i++; return i; }
    static bool At(string t, int i, string s) { return s != null && string.CompareOrdinal(t, i, s, 0, s.Length) == 0; }
    static bool Id(char c) { return char.IsLetterOrDigit(c) || c == '_' || c == '$'; }
    static void Fill(byte[] o, int a, int b, byte c) { for (; a < b; a++) o[a] = c; }

    public static byte[] Paint(string t, List<Region> regions)
    {
        var o = new byte[t.Length];
        foreach (Region r in regions) if (r.Lang.Mode == 1) Markup(t, r.Start, r.End, o); else Scan(t, r.Start, r.End, r.Lang, o);
        return o;
    }

    static int Str(string t, int i, int end, Lang l)
    {
        char q = t[i];
        if (l.Name == "Python" && i + 2 < end && t[i + 1] == q && t[i + 2] == q) { int e = t.IndexOf(new string(q, 3), i + 3, end - i - 3, StringComparison.Ordinal); return e < 0 ? end : e + 3; }
        for (int j = i + 1; j < end; j++)
        {
            if (t[j] == '\\' && !l.NoEscape) { j++; continue; }
            if (t[j] == q) return j + 1;
            if (IsEol(t[j]) && q != '`') return j;
        }
        return end;
    }

    static void Scan(string t, int i, int end, Lang l, byte[] o)
    {
        int depth = 0; bool bol = true;
        while (i < end)
        {
            char c = t[i];
            if (IsEol(c)) { bol = true; i++; continue; }
            if (char.IsWhiteSpace(c)) { i++; continue; }
            bool first = bol; bol = false;
            if (At(t, i, l.Open)) { int e = t.IndexOf(l.Close, i + l.Open.Length, end - Math.Min(end, i + l.Open.Length), StringComparison.Ordinal); e = e < 0 ? end : e + l.Close.Length; Fill(o, i, e, 4); i = e; continue; }
            bool cm = false;
            foreach (string s in l.Line)
                if (At(t, i, s) && (first || s != "#" && s != "::" && s != "REM " || s == "#" && char.IsWhiteSpace(t[i - 1]) || s == "#" && l.Name == "Python")) cm = true;
            if (l.Mode == 4 && (c == '#' || (c == ';' && first))) cm = true;
            if (cm) { int e = Math.Min(end, Eol(t, i)); Fill(o, i, e, 4); i = e; continue; }
            if (l.Quotes.IndexOf(c) >= 0)
            {
                int e = Str(t, i, end, l); byte k = 3;
                if (l.Mode == 3) { int n = e; while (n < end && char.IsWhiteSpace(t[n])) n++; if (n < end && t[n] == ':') k = 8; }
                Fill(o, i, e, k); i = e; continue;
            }
            if (c == '#' && l.Name.StartsWith("C /") && first) { int e = i + 1; while (e < end && char.IsLetter(t[e])) e++; Fill(o, i, e, 2); i = e; continue; }
            if (l.Mode == 4)
            {
                int e = Eol(t, i);
                if (first && c == '[') { Fill(o, i, Math.Min(end, e), 6); i = e; continue; }
                if (first)
                {
                    int s = i; if (c == '-' && s + 1 < end && t[s + 1] == ' ') s += 2;
                    int k = s; while (k < e && t[k] != ':' && t[k] != '=') k++;
                    if (k < e && k < end) { Fill(o, s, k, 8); i = k + 1; continue; }
                }
            }
            if (l.Mode == 2)
            {
                if (c == '{') { depth++; i++; continue; }
                if (c == '}') { depth = Math.Max(0, depth - 1); i++; continue; }
                if (c == '#' && depth > 0 || char.IsDigit(c)) { int e = i + 1; while (e < end && (char.IsLetterOrDigit(t[e]) || t[e] == '.' || t[e] == '%')) e++; Fill(o, i, e, 5); i = e; continue; }
                if (char.IsLetter(c) || c == '-' || c == '@' || c == '.' || c == '#' || c == '_')
                {
                    int e = i + 1; while (e < end && (char.IsLetterOrDigit(t[e]) || t[e] == '-' || t[e] == '_')) e++;
                    int n = e; while (n < end && t[n] == ' ') n++;
                    Fill(o, i, e, (byte)(c == '@' ? 2 : n < end && t[n] == '(' ? 7 : depth > 0 && first && n < end && t[n] == ':' ? 8 : depth == 0 || first ? 7 : 3)); i = e; continue;
                }
                i++; continue;
            }
            if (c >= '0' && c <= '9') { int e = i + 1; while (e < end && (char.IsLetterOrDigit(t[e]) || t[e] == '_' || t[e] == '.' && e + 1 < end && char.IsDigit(t[e + 1]))) e++; Fill(o, i, e, 5); i = e; continue; }
            if (char.IsLetter(c) || c == '_' || c == '$' || c == '@')
            {
                int e = i + 1; while (e < end && (Id(t[e]) || t[e] == '-' && l.Name == "PowerShell" && e + 1 < end && char.IsLetter(t[e + 1]))) e++;
                string w = t.Substring(i, e - i); int n = e; while (n < end && t[n] == ' ') n++;
                bool member = i > 0 && t[i - 1] == '.'; byte k = 0;
                if (l.Mode == 4) k = (byte)(w == "true" || w == "false" || w == "null" ? 1 : 0);
                else if (!member && l.Ctl.Contains(w)) k = 2;
                else if (!member && l.Kw.Contains(w)) k = 1;
                else if (!member && l.Types.Contains(w)) k = 6;
                else if (c == '@') k = 7;
                else if (c == '$' && w.Length > 1) k = 8;
                else if (n < end && t[n] == '(' && n == e || w.IndexOf('-') > 0) k = 7;
                else if (l.UpperTypes && char.IsUpper(c)) k = 6;
                else if (l.Name != "SQL" && !l.Name.StartsWith("Shell") && l.Mode == 0) k = 8;
                if (k > 0) Fill(o, i, e, k);
                i = e; continue;
            }
            i++;
        }
    }

    static void Markup(string t, int i, int end, byte[] o)
    {
        Lang js = All[0], css = Find("CSS");
        while (i < end)
        {
            if (t[i] != '<') { i++; continue; }
            if (At(t, i, "<!--")) { int e = t.IndexOf("-->", i, end - i, StringComparison.Ordinal); e = e < 0 ? end : e + 3; Fill(o, i, e, 4); i = e; continue; }
            int s = i + 1; while (s < end && (t[s] == '/' || t[s] == '!' || t[s] == '?')) s++;
            if (s >= end || !char.IsLetter(t[s])) { i++; continue; }
            int n = s; while (n < end && (char.IsLetterOrDigit(t[n]) || t[n] == '-' || t[n] == ':' || t[n] == '.')) n++;
            string tag = t.Substring(s, n - s).ToLowerInvariant(); bool open = s == i + 1;
            Fill(o, i, n, 1); i = n;
            while (i < end && t[i] != '>' && t[i] != '<')
            {
                if (t[i] == '"' || t[i] == '\'') { int e = t.IndexOf(t[i], i + 1, end - i - 1); e = e < 0 ? end : e + 1; Fill(o, i, e, 3); i = e; }
                else if (char.IsLetter(t[i]) || t[i] == '@' || t[i] == ':') { int e = i + 1; while (e < end && (char.IsLetterOrDigit(t[e]) || t[e] == '-' || t[e] == ':' || t[e] == '.')) e++; Fill(o, i, e, 8); i = e; }
                else i++;
            }
            if (i < end && t[i] == '>') { o[i] = 1; i++; }
            if (open && (tag == "script" || tag == "style"))
            {
                int e = t.IndexOf("</" + tag, i, end - i, StringComparison.OrdinalIgnoreCase); if (e < 0) e = end;
                Scan(t, i, e, tag == "script" ? js : css, o); i = e;
            }
        }
    }
}
