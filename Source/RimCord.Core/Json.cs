using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RimCord.Core
{
    public sealed class JsonWriter
    {
        private readonly StringBuilder sb = new StringBuilder(256);
        private readonly Stack<bool> hasItems = new Stack<bool>();
        private bool afterName;

        public JsonWriter BeginObject() { Separator(); sb.Append('{'); hasItems.Push(false); return this; }
        public JsonWriter EndObject() { hasItems.Pop(); sb.Append('}'); return this; }
        public JsonWriter BeginArray() { Separator(); sb.Append('['); hasItems.Push(false); return this; }
        public JsonWriter EndArray() { hasItems.Pop(); sb.Append(']'); return this; }

        public JsonWriter Name(string name)
        {
            Separator();
            WriteString(name);
            sb.Append(':');
            afterName = true;
            return this;
        }

        private void Separator()
        {
            if (afterName) { afterName = false; return; }
            if (hasItems.Count == 0) return;
            if (hasItems.Peek()) sb.Append(',');
            else { hasItems.Pop(); hasItems.Push(true); }
        }

        public JsonWriter Value(string value)
        {
            Separator();
            if (value == null) sb.Append("null"); else WriteString(value);
            return this;
        }

        public JsonWriter Value(long value) { Separator(); sb.Append(value.ToString(CultureInfo.InvariantCulture)); return this; }
        public JsonWriter Value(double value) { Separator(); sb.Append(value.ToString("R", CultureInfo.InvariantCulture)); return this; }
        public JsonWriter Value(bool value) { Separator(); sb.Append(value ? "true" : "false"); return this; }
        public JsonWriter Null() { Separator(); sb.Append("null"); return this; }

        public JsonWriter Raw(string json) { Separator(); sb.Append(json); return this; }

        public JsonWriter Prop(string name, string value) => Name(name).Value(value);
        public JsonWriter Prop(string name, long value) => Name(name).Value(value);
        public JsonWriter Prop(string name, double value) => Name(name).Value(value);
        public JsonWriter Prop(string name, bool value) => Name(name).Value(value);

        private void WriteString(string s)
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
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20 || c == '\u2028' || c == '\u2029')
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        public override string ToString() => sb.ToString();
    }

    public static class JsonReader
    {
        public const int MaxDepth = 32;
        public const int MaxLength = 1024 * 1024;

        public static object Parse(string json)
        {
            if (json == null) throw new FormatException("JSON is null.");
            if (json.Length > MaxLength) throw new FormatException("JSON too large.");
            int i = 0;
            object result = ParseValue(json, ref i, 0);
            SkipWs(json, ref i);
            if (i != json.Length) throw new FormatException("Trailing characters at " + i);
            return result;
        }

        public static bool TryParse(string json, out object value)
        {
            try { value = Parse(json); return true; }
            catch (FormatException) { value = null; return false; }
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++;
        }

        private static object ParseValue(string s, ref int i, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("JSON nested too deeply.");
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("Unexpected end of JSON.");
            char c = s[i];
            switch (c)
            {
                case '{': return ParseObject(s, ref i, depth);
                case '[': return ParseArray(s, ref i, depth);
                case '"': return ParseString(s, ref i);
                case 't': Expect(s, ref i, "true"); return true;
                case 'f': Expect(s, ref i, "false"); return false;
                case 'n': Expect(s, ref i, "null"); return null;
                default:
                    if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber(s, ref i);
                    throw new FormatException("Unexpected character '" + c + "' at " + i);
            }
        }

        private static void Expect(string s, ref int i, string word)
        {
            if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0) throw new FormatException("Expected " + word + " at " + i);
            i += word.Length;
        }

        private static Dictionary<string, object> ParseObject(string s, ref int i, int depth)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            i++;
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return dict; }
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new FormatException("Expected property name at " + i);
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("Expected ':' at " + i);
                i++;
                dict[key] = ParseValue(s, ref i, depth + 1);
                SkipWs(s, ref i);
                if (i >= s.Length) throw new FormatException("Unterminated object.");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; return dict; }
                throw new FormatException("Expected ',' or '}' at " + i);
            }
        }

        private static List<object> ParseArray(string s, ref int i, int depth)
        {
            var list = new List<object>();
            i++;
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (true)
            {
                list.Add(ParseValue(s, ref i, depth + 1));
                SkipWs(s, ref i);
                if (i >= s.Length) throw new FormatException("Unterminated array.");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == ']') { i++; return list; }
                throw new FormatException("Expected ',' or ']' at " + i);
            }
        }

        private static string ParseString(string s, ref int i)
        {
            var sb = new StringBuilder();
            i++;
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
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
                        if (i + 4 > s.Length) throw new FormatException("Bad unicode escape.");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: throw new FormatException("Bad escape at " + i);
                }
            }
            throw new FormatException("Unterminated string.");
        }

        private static double ParseNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                throw new FormatException("Bad number at " + start);
            return d;
        }
    }

    public static class JsonObj
    {
        public static string Str(IDictionary<string, object> o, string key, string fallback = null)
            => o != null && o.TryGetValue(key, out var v) && v is string s ? s : fallback;

        public static bool Bool(IDictionary<string, object> o, string key, bool fallback)
            => o != null && o.TryGetValue(key, out var v) && v is bool b ? b : fallback;

        public static double Num(IDictionary<string, object> o, string key, double fallback)
            => o != null && o.TryGetValue(key, out var v) && v is double d && !double.IsNaN(d) && !double.IsInfinity(d) ? d : fallback;

        public static int Int(IDictionary<string, object> o, string key, int fallback, int min, int max)
        {
            double d = Num(o, key, fallback);
            if (d < min) return min;
            if (d > max) return max;
            return (int)Math.Round(d);
        }

        public static IDictionary<string, object> Obj(IDictionary<string, object> o, string key)
            => o != null && o.TryGetValue(key, out var v) ? v as IDictionary<string, object> : null;

        public static IList<object> Arr(IDictionary<string, object> o, string key)
            => o != null && o.TryGetValue(key, out var v) ? v as IList<object> : null;

        public static T Enum<T>(IDictionary<string, object> o, string key, T fallback) where T : struct
        {
            string s = Str(o, key);
            return s != null && System.Enum.TryParse(s, true, out T value) && System.Enum.IsDefined(typeof(T), value) ? value : fallback;
        }
    }
}
