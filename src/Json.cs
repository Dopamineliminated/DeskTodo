using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DeskTodo
{
    /// <summary>작은 JSON 도구. 없는 키를 따라가도 예외 대신 빈 값이 나온다.</summary>
    struct J
    {
        readonly object v;

        public J(object value) { v = value; }

        public J this[string key]
        {
            get
            {
                object x;
                var d = v as Dictionary<string, object>;
                return d != null && d.TryGetValue(key, out x) ? new J(x) : default(J);
            }
        }

        public bool IsNull { get { return v == null; } }
        public bool IsObject { get { return v is Dictionary<string, object>; } }
        public string Str { get { return v as string; } }
        public bool True { get { return v is bool && (bool)v; } }
        public bool Bool(bool fallback) { return v is bool ? (bool)v : fallback; }
        public double Num(double fallback) { return v is double ? (double)v : fallback; }

        public IEnumerable<J> Items
        {
            get
            {
                var list = v as List<object>;
                if (list == null) yield break;
                foreach (var x in list) yield return new J(x);
            }
        }

        public IEnumerable<KeyValuePair<string, J>> Props
        {
            get
            {
                var d = v as Dictionary<string, object>;
                if (d == null) yield break;
                foreach (var p in d) yield return new KeyValuePair<string, J>(p.Key, new J(p.Value));
            }
        }

        public static J Parse(string text) { return new J(new Reader(text).Read()); }

        public static string Write(object o)
        {
            var sb = new StringBuilder();
            Write(sb, o);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object o)
        {
            if (o is J) o = ((J)o).v;
            if (o == null) { sb.Append("null"); return; }
            var s = o as string;
            if (s != null) { WriteString(sb, s); return; }
            if (o is bool) { sb.Append((bool)o ? "true" : "false"); return; }
            if (o is IDictionary)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry e in (IDictionary)o)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, (string)e.Key);
                    sb.Append(':');
                    Write(sb, e.Value);
                }
                sb.Append('}');
                return;
            }
            if (o is IEnumerable)
            {
                sb.Append('[');
                bool first = true;
                foreach (var x in (IEnumerable)o)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Write(sb, x);
                }
                sb.Append(']');
                return;
            }
            sb.Append(Convert.ToString(o, CultureInfo.InvariantCulture));
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        sealed class Reader
        {
            const int MaxDepth = 200;
            readonly string s;
            int i;

            public Reader(string text) { s = text ?? ""; }

            public object Read()
            {
                if (s.Length > 0 && s[0] == '\uFEFF') i = 1;
                var value = Value(0);
                Space();
                if (i != s.Length) throw Bad();
                return value;
            }

            FormatException Bad() { return new FormatException("JSON 형식 오류 (위치 " + i + ")"); }

            void Space()
            {
                while (i < s.Length && (s[i] == ' ' || s[i] == '\n' || s[i] == '\r' || s[i] == '\t')) i++;
            }

            object Value(int depth)
            {
                if (depth > MaxDepth) throw Bad();
                Space();
                if (i >= s.Length) throw Bad();
                switch (s[i])
                {
                    case '{': return Object(depth);
                    case '[': return Array(depth);
                    case '"': return String();
                    case 't': Word("true"); return true;
                    case 'f': Word("false"); return false;
                    case 'n': Word("null"); return null;
                    default: return Number();
                }
            }

            void Word(string w)
            {
                if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0) throw Bad();
                i += w.Length;
            }

            object Number()
            {
                int start = i;
                while (i < s.Length && ("+-.eE".IndexOf(s[i]) >= 0 || (s[i] >= '0' && s[i] <= '9'))) i++;
                double d;
                if (i == start || !double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) throw Bad();
                return d;
            }

            Dictionary<string, object> Object(int depth)
            {
                var d = new Dictionary<string, object>();
                i++;
                Space();
                if (i < s.Length && s[i] == '}') { i++; return d; }
                while (true)
                {
                    Space();
                    if (i >= s.Length || s[i] != '"') throw Bad();
                    string key = String();
                    Space();
                    if (i >= s.Length || s[i++] != ':') throw Bad();
                    d[key] = Value(depth + 1);
                    Space();
                    if (i >= s.Length) throw Bad();
                    char c = s[i++];
                    if (c == '}') return d;
                    if (c != ',') throw Bad();
                }
            }

            List<object> Array(int depth)
            {
                var list = new List<object>();
                i++;
                Space();
                if (i < s.Length && s[i] == ']') { i++; return list; }
                while (true)
                {
                    list.Add(Value(depth + 1));
                    Space();
                    if (i >= s.Length) throw Bad();
                    char c = s[i++];
                    if (c == ']') return list;
                    if (c != ',') throw Bad();
                }
            }

            string String()
            {
                i++;
                int start = i;
                while (i < s.Length && s[i] != '"' && s[i] != '\\') i++;
                if (i >= s.Length) throw Bad();
                if (s[i] == '"') return s.Substring(start, i++ - start);

                var sb = new StringBuilder(s, start, i - start, i - start + 32);
                while (true)
                {
                    if (i >= s.Length) throw Bad();
                    char c = s[i++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (i >= s.Length) throw Bad();
                    c = s[i++];
                    switch (c)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            int code;
                            if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code)) throw Bad();
                            sb.Append((char)code);
                            i += 4;
                            break;
                        case '"': case '\\': case '/': sb.Append(c); break;
                        default: throw Bad();
                    }
                }
            }
        }
    }
}
