using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

// Arithmetic on decimals. Understands 1.500.000,50 as well as 1,500,000.50.
public static class Calc
{
    public class Style { public char Group, Dec; }

    static readonly Regex GroupDot = new Regex(@"^[1-9]\d{0,2}(\.\d{3})+(,\d+)?$"), GroupComma = new Regex(@"^[1-9]\d{0,2}(,\d{3})+(\.\d+)?$");
    static readonly Regex NumberInText = new Regex(@"(?<![\w.,])-?\d+(?:[.,]\d+)*(?!\w)");
    static readonly Regex TotalWord = new Regex(@"^\s*(sub)?(total|jumlah|sum)\s*:?\s*$", RegexOptions.IgnoreCase);
    static readonly Regex TotalLine = new Regex(@"^\s*(sub)?(total|jumlah|sum)\b", RegexOptions.IgnoreCase);

    public static bool Number(string t, Style st, out decimal v)
    {
        bool neg = t.StartsWith("-"); if (neg) t = t.Substring(1);
        if (GroupDot.IsMatch(t)) { st.Group = '.'; t = t.Replace(".", "").Replace(',', '.'); }
        else if (GroupComma.IsMatch(t)) { st.Group = ','; t = t.Replace(",", ""); }
        else if (t.IndexOf(',') >= 0 && t.IndexOf('.') < 0) { st.Dec = ','; t = t.Replace(',', '.'); }
        else if (t.IndexOf('.') >= 0) st.Dec = '.';
        bool ok = decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v);
        if (neg) v = -v;
        return ok;
    }

    public static string Format(decimal v, Style st)
    {
        v = Math.Round(v, 10);
        string s = Math.Abs(v).ToString("0.##########", CultureInfo.InvariantCulture);
        int dot = s.IndexOf('.'); string whole = dot < 0 ? s : s.Substring(0, dot), frac = dot < 0 ? "" : s.Substring(dot + 1);
        if (frac.Length == 3) frac += "0"; // "1.234" would read back as 1234
        char dec = st.Group == '.' ? ',' : st.Group == ',' ? '.' : st.Dec == ',' ? ',' : '.';
        if (st.Group != 0) for (int i = whole.Length - 3; i > 0; i -= 3) whole = whole.Insert(i, st.Group.ToString());
        return (v < 0 ? "-" : "") + whole + (frac.Length > 0 ? dec + frac : "");
    }

    class Bad : Exception { }
    class Parser
    {
        public string S; public int I, Ops; public Style St = new Style(); bool percent;
        void Ws()
        {
            for (;;)
            {
                while (I < S.Length && (S[I] == ' ' || S[I] == '\u00a0' || S[I] == '\t')) I++;
                if (string.Compare(S, I, "Rp", 0, 2, StringComparison.OrdinalIgnoreCase) == 0) { I += 2; if (I < S.Length && S[I] == '.') I++; }
                else if (I < S.Length && (S[I] == '$' || S[I] == '\u20ac')) I++;
                else return;
            }
        }
        char Peek() { Ws(); return I < S.Length ? S[I] : '\0'; }
        public decimal All() { decimal v = Sum(); if (Peek() != '\0') throw new Bad(); return v; }
        decimal Sum()
        {
            decimal v = Product();
            for (;;)
            {
                char c = Peek(); if (c != '+' && c != '-' && c != '\u2212') return v;
                I++; Ops++; decimal r = Product();
                if (percent) { r = v * r; percent = false; } // 200 + 10% = 220
                v = c == '+' ? v + r : v - r;
            }
        }
        decimal Product()
        {
            decimal v = Power();
            for (;;)
            {
                char c = Peek();
                if (c == '*' || c == 'x' || c == 'X' || c == '\u00d7') { I++; Ops++; decimal r = Power(); v *= r; percent = false; }
                else if (c == '/' || c == '\u00f7') { I++; Ops++; decimal r = Power(); v /= r; percent = false; }
                else return v;
            }
        }
        decimal Power()
        {
            decimal b = Unary();
            if (Peek() != '^') return b;
            I++; Ops++; decimal e = Power(); percent = false;
            if (e != Math.Floor(e) || Math.Abs(e) > 400) return (decimal)Math.Pow((double)b, (double)e);
            decimal r = 1; for (int i = 0; i < Math.Abs(e); i++) r *= b;
            return e < 0 ? 1 / r : r;
        }
        decimal Unary()
        {
            // "- 5" at the start of a line is a list bullet, "-5" is a negative number.
            if (Peek() == '-') { I++; if (I < S.Length && S[I] == ' ') throw new Bad(); return -Unary(); }
            percent = false; decimal v;
            if (Peek() == '(') { I++; v = Sum(); if (Peek() != ')') throw new Bad(); I++; }
            else
            {
                int a = I; while (I < S.Length && (S[I] >= '0' && S[I] <= '9' || ((S[I] == '.' || S[I] == ',') && I > a && I + 1 < S.Length && char.IsDigit(S[I + 1])))) I++;
                if (I == a || !Number(S.Substring(a, I - a), St, out v)) throw new Bad();
            }
            percent = false;
            if (Peek() == '%') { I++; Ops++; v /= 100; percent = true; }
            return v;
        }
    }

    public static bool Eval(string expr, out string result)
    {
        result = null; if (expr.Length > 300) return false;
        try
        {
            var p = new Parser { S = expr }; decimal v = p.All();
            if (p.Ops == 0) return false;
            result = Format(v, p.St); return true;
        }
        catch (Bad) { return false; }
        catch (ArithmeticException) { return false; } // overflow, division by zero
    }

    // 'before' is the text of the line up to the '='; 'above' are the lines before it.
    public static bool Line(string before, IList<string> above, out string result)
    {
        result = null;
        if (TotalWord.IsMatch(before)) return Total(above, out result);
        if (before.Length > 300) before = before.Substring(before.Length - 300);
        for (int i = 0; i < before.Length; i++)
            if ((i == 0 || char.IsWhiteSpace(before[i - 1]) || before[i - 1] == ':') && Eval(before.Substring(i), out result)) return true;
        return false;
    }

    static bool Total(IList<string> above, out string result)
    {
        result = null; decimal sum = 0; int n = 0; var st = new Style();
        try
        {
            for (int i = above.Count - 1; i >= 0; i--)
            {
                string l = above[i]; if (l.Trim().Length == 0 || TotalLine.IsMatch(l)) break;
                var m = NumberInText.Matches(l); decimal v;
                if (m.Count > 0 && Number(m[m.Count - 1].Value, st, out v)) { sum += v; n++; }
            }
        }
        catch (OverflowException) { return false; }
        if (n == 0) return false;
        result = Format(sum, st); return true;
    }

    public static bool Stats(string text, out string sum, out string avg, out int count)
    {
        sum = avg = null; count = 0; decimal t = 0; var st = new Style();
        try
        {
            foreach (Match m in NumberInText.Matches(text)) { decimal v; if (Number(m.Value, st, out v)) { t += v; count++; } }
            if (count == 0) return false;
            sum = Format(t, st); avg = Format(Math.Round(t / count, 2), st); return true;
        }
        catch (OverflowException) { return false; }
    }
}
