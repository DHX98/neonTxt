using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace NeonTxt
{
    /// <summary>
    /// Lightweight zero-dependency RFC-8259 JSON parser & serializer.
    /// Eliminates System.Web.Extensions.dll (ASP.NET) assembly load on startup,
    /// saving ~80-120 ms cold start time and avoiding reflection overhead.
    /// </summary>
    public static class MiniJson
    {
        public static object Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            int idx = 0;
            return ParseValue(json, ref idx);
        }

        public static Dictionary<string, object> ParseObject(string json)
        {
            return Parse(json) as Dictionary<string, object>;
        }

        public static string Serialize(object obj)
        {
            StringBuilder sb = new StringBuilder(256);
            WriteValue(obj, sb);
            return sb.ToString();
        }

        public static string GetString(Dictionary<string, object> map, string key, string fallback)
        {
            object v;
            if (map != null && map.TryGetValue(key, out v) && v != null)
            {
                return Convert.ToString(v, CultureInfo.InvariantCulture);
            }
            return fallback;
        }

        public static bool GetBool(Dictionary<string, object> map, string key, bool fallback)
        {
            object v;
            if (map != null && map.TryGetValue(key, out v) && v != null)
            {
                if (v is bool) return (bool)v;
                bool b;
                if (bool.TryParse(v.ToString(), out b)) return b;
            }
            return fallback;
        }

        public static double GetDouble(Dictionary<string, object> map, string key, double fallback)
        {
            object v;
            if (map != null && map.TryGetValue(key, out v) && v != null)
            {
                if (v is double) return (double)v;
                if (v is long) return (double)(long)v;
                if (v is int) return (double)(int)v;
                double d;
                if (double.TryParse(v.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out d)) return d;
            }
            return fallback;
        }

        public static int GetInt(Dictionary<string, object> map, string key, int fallback)
        {
            return (int)Math.Round(GetDouble(map, key, fallback));
        }

        public static List<string> GetStringList(Dictionary<string, object> map, string key)
        {
            var result = new List<string>();
            object v;
            if (map != null && map.TryGetValue(key, out v))
            {
                List<object> arr = v as List<object>;
                if (arr != null)
                {
                    for (int i = 0; i < arr.Count; i++)
                    {
                        if (arr[i] != null) result.Add(arr[i].ToString());
                    }
                }
            }
            return result;
        }

        private static void SkipWs(string s, ref int i)
        {
            int len = s.Length;
            while (i < len)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') i++;
                else break;
            }
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{') return ParseObjectCore(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't' && i + 4 <= s.Length && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (c == 'f' && i + 5 <= s.Length && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (c == 'n' && i + 4 <= s.Length && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            return ParseNumber(s, ref i);
        }

        private static Dictionary<string, object> ParseObjectCore(string s, ref int i)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            i++; // '{'
            int len = s.Length;
            SkipWs(s, ref i);
            if (i < len && s[i] == '}') { i++; return dict; }

            while (i < len)
            {
                SkipWs(s, ref i);
                if (i >= len || s[i] != '"') break;
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i < len && s[i] == ':') i++;
                object val = ParseValue(s, ref i);
                dict[key] = val;
                SkipWs(s, ref i);
                if (i < len && s[i] == ',') { i++; continue; }
                if (i < len && s[i] == '}') { i++; break; }
                break;
            }
            return dict;
        }

        private static List<object> ParseArray(string s, ref int i)
        {
            var list = new List<object>();
            i++; // '['
            int len = s.Length;
            SkipWs(s, ref i);
            if (i < len && s[i] == ']') { i++; return list; }

            while (i < len)
            {
                object val = ParseValue(s, ref i);
                list.Add(val);
                SkipWs(s, ref i);
                if (i < len && s[i] == ',') { i++; continue; }
                if (i < len && s[i] == ']') { i++; break; }
                break;
            }
            return list;
        }

        private static string ParseString(string s, ref int i)
        {
            i++; // opening '"'
            int len = s.Length;
            int start = i;
            // Fast path: no escape characters
            while (i < len)
            {
                char c = s[i];
                if (c == '"')
                {
                    string plain = s.Substring(start, i - start);
                    i++;
                    return plain;
                }
                if (c == '\\') break;
                i++;
            }

            StringBuilder sb = new StringBuilder(Math.Max(16, i - start + 16));
            if (i > start) sb.Append(s, start, i - start);

            while (i < len)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\' && i < len)
                {
                    char esc = s[i++];
                    switch (esc)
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
                            if (i + 4 <= len)
                            {
                                int code;
                                if (int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                {
                                    sb.Append((char)code);
                                }
                                i += 4;
                            }
                            break;
                        default: sb.Append(esc); break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static object ParseNumber(string s, ref int i)
        {
            int start = i;
            int len = s.Length;
            bool isFloat = false;
            if (i < len && s[i] == '-') i++;
            while (i < len)
            {
                char c = s[i];
                if (c >= '0' && c <= '9') { i++; }
                else if (c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-')
                {
                    isFloat = true;
                    i++;
                }
                else break;
            }
            string numStr = s.Substring(start, i - start);
            if (!isFloat)
            {
                long l;
                if (long.TryParse(numStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return l;
            }
            double d;
            if (double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return 0.0;
        }

        private static void WriteValue(object val, StringBuilder sb)
        {
            if (val == null) { sb.Append("null"); return; }
            if (val is string) { WriteString((string)val, sb); return; }
            if (val is bool) { sb.Append((bool)val ? "true" : "false"); return; }
            if (val is int || val is long || val is short || val is byte)
            {
                sb.Append(Convert.ToInt64(val, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (val is double || val is float || val is decimal)
            {
                sb.Append(Convert.ToDouble(val, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            IDictionary dict = val as IDictionary;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry de in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(de.Key != null ? de.Key.ToString() : "", sb);
                    sb.Append(':');
                    WriteValue(de.Value, sb);
                }
                sb.Append('}');
                return;
            }
            IEnumerable arr = val as IEnumerable;
            if (arr != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in arr)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteValue(item, sb);
                }
                sb.Append(']');
                return;
            }
            WriteString(val.ToString(), sb);
        }

        private static void WriteString(string s, StringBuilder sb)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c);
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
