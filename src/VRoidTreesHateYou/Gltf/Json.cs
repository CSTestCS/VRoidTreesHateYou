using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace VRoidTreesHateYou.Gltf
{
    /// <summary>
    /// A small, dependency-free JSON reader. Objects become Dictionary&lt;string, object&gt;,
    /// arrays become List&lt;object&gt;, numbers become double.
    /// </summary>
    public static class Json
    {
        public static object Parse(string text)
        {
            var p = new Parser(text);
            p.SkipWs();
            var v = p.ReadValue();
            p.SkipWs();
            if (!p.End) throw new FormatException("Trailing characters after JSON value at " + p.Pos);
            return v;
        }

        private sealed class Parser
        {
            private readonly string _s;
            public int Pos;
            public Parser(string s) { _s = s; }
            public bool End => Pos >= _s.Length;

            public void SkipWs()
            {
                while (Pos < _s.Length)
                {
                    char c = _s[Pos];
                    if (c == ' ' || c == '\t' || c == '\n' || c == '\r' || c == '\uFEFF') Pos++;
                    else break;
                }
            }

            private char Peek()
            {
                if (Pos >= _s.Length) throw new FormatException("Unexpected end of JSON");
                return _s[Pos];
            }

            private void Expect(char c)
            {
                if (Peek() != c) throw new FormatException("Expected '" + c + "' at " + Pos);
                Pos++;
            }

            public object ReadValue()
            {
                SkipWs();
                char c = Peek();
                switch (c)
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't': ExpectWord("true"); return true;
                    case 'f': ExpectWord("false"); return false;
                    case 'n': ExpectWord("null"); return null;
                    default: return ReadNumber();
                }
            }

            private void ExpectWord(string w)
            {
                if (string.CompareOrdinal(_s, Pos, w, 0, w.Length) != 0)
                    throw new FormatException("Unexpected token at " + Pos);
                Pos += w.Length;
            }

            private Dictionary<string, object> ReadObject()
            {
                var d = new Dictionary<string, object>();
                Expect('{');
                SkipWs();
                if (Peek() == '}') { Pos++; return d; }
                while (true)
                {
                    SkipWs();
                    string key = ReadString();
                    SkipWs();
                    Expect(':');
                    d[key] = ReadValue();
                    SkipWs();
                    char c = Peek();
                    Pos++;
                    if (c == '}') return d;
                    if (c != ',') throw new FormatException("Expected ',' or '}' at " + (Pos - 1));
                }
            }

            private List<object> ReadArray()
            {
                var l = new List<object>();
                Expect('[');
                SkipWs();
                if (Peek() == ']') { Pos++; return l; }
                while (true)
                {
                    l.Add(ReadValue());
                    SkipWs();
                    char c = Peek();
                    Pos++;
                    if (c == ']') return l;
                    if (c != ',') throw new FormatException("Expected ',' or ']' at " + (Pos - 1));
                }
            }

            private string ReadString()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (true)
                {
                    char c = Peek();
                    Pos++;
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    char e = Peek();
                    Pos++;
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (Pos + 4 > _s.Length) throw new FormatException("Bad unicode escape");
                            sb.Append((char)int.Parse(_s.Substring(Pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            Pos += 4;
                            break;
                        default: throw new FormatException("Bad escape at " + Pos);
                    }
                }
            }

            private object ReadNumber()
            {
                int start = Pos;
                while (Pos < _s.Length)
                {
                    char c = _s[Pos];
                    if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E') Pos++;
                    else break;
                }
                if (start == Pos) throw new FormatException("Unexpected character '" + _s[Pos] + "' at " + Pos);
                return double.Parse(_s.Substring(start, Pos - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
    }

    /// <summary>Helpers for reading the loosely typed JSON tree.</summary>
    public static class J
    {
        public static Dictionary<string, object> Obj(object o, string key)
            => o is Dictionary<string, object> d && d.TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;

        public static List<object> Arr(object o, string key)
            => o is Dictionary<string, object> d && d.TryGetValue(key, out var v) ? v as List<object> : null;

        public static string Str(object o, string key, string def = null)
            => o is Dictionary<string, object> d && d.TryGetValue(key, out var v) && v is string s ? s : def;

        public static double Num(object o, string key, double def = 0)
            => o is Dictionary<string, object> d && d.TryGetValue(key, out var v) && v is double n ? n : def;

        public static float F(object o, string key, float def = 0) => (float)Num(o, key, def);

        public static int Int(object o, string key, int def = -1)
            => o is Dictionary<string, object> d && d.TryGetValue(key, out var v) && v is double n ? (int)n : def;

        public static bool Bool(object o, string key, bool def = false)
            => o is Dictionary<string, object> d && d.TryGetValue(key, out var v) && v is bool b ? b : def;

        public static bool Has(object o, string key)
            => o is Dictionary<string, object> d && d.ContainsKey(key);

        /// <summary>Reads a numeric array such as [1, 0, 0] into floats. Returns null when absent.</summary>
        public static float[] Floats(object o, string key)
        {
            var a = Arr(o, key);
            if (a == null) return null;
            var r = new float[a.Count];
            for (int i = 0; i < a.Count; i++) r[i] = a[i] is double n ? (float)n : 0f;
            return r;
        }

        /// <summary>Reads {"x":..,"y":..,"z":..} (VRM 0.x style vectors).</summary>
        public static float[] Xyz(object o, string key)
        {
            var v = Obj(o, key);
            if (v == null) return null;
            return new[] { F(v, "x"), F(v, "y"), F(v, "z") };
        }

        public static IEnumerable<Dictionary<string, object>> Objects(List<object> list)
        {
            if (list == null) yield break;
            foreach (var item in list)
                if (item is Dictionary<string, object> d) yield return d;
        }
    }
}
