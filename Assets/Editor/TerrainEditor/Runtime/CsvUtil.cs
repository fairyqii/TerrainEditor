using System.Collections.Generic;
using System.Text;

namespace TerrainEditor
{
    /// <summary>简单 CSV 读写（支持引号、逗号、换行转义，UTF-8 BOM）</summary>
    public static class CsvUtil
    {
        static readonly char[] s_needQuote = { ',', '"', '\n', '\r' };
        static readonly char[] s_listSeparators = { ',', ';', '|', ' ', '\t', '，', '；' };

        public static List<List<string>> Parse(string text)
        {
            var rows = new List<List<string>>();
            if (string.IsNullOrEmpty(text)) return rows;

            var row = new List<string>();
            var sb = new StringBuilder();
            bool inQuote = false;
            int i = text[0] == (char)0xFEFF ? 1 : 0;
            for (; i < text.Length; i++)
            {
                char c = text[i];
                if (inQuote)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                        else inQuote = false;
                    }
                    else sb.Append(c);
                    continue;
                }

                switch (c)
                {
                    case '"': inQuote = true; break;
                    case ',': row.Add(sb.ToString()); sb.Clear(); break;
                    case '\r': break;
                    case '\n':
                        row.Add(sb.ToString()); sb.Clear();
                        rows.Add(row); row = new List<string>();
                        break;
                    default: sb.Append(c); break;
                }
            }

            if (sb.Length > 0 || row.Count > 0)
            {
                row.Add(sb.ToString());
                rows.Add(row);
            }
            return rows;
        }

        public static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOfAny(s_needQuote) >= 0) return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        public static string Write(List<List<string>> rows)
        {
            var sb = new StringBuilder();
            foreach (var row in rows)
            {
                for (int i = 0; i < row.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(Escape(row[i]));
                }
                sb.Append("\r\n");
            }
            return sb.ToString();
        }

        /// <summary>解析 list&lt;int&gt;，兼容 , ; | 空格 等分隔符</summary>
        public static List<int> ParseIntList(string s)
        {
            var list = new List<int>();
            if (string.IsNullOrWhiteSpace(s)) return list;
            s = s.Trim().Trim('[', ']');
            foreach (var part in s.Split(s_listSeparators, System.StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(part.Trim(), out int v)) list.Add(v);
            }
            return list;
        }

        public static string FormatIntList(List<int> list)
        {
            return list == null || list.Count == 0 ? "" : string.Join(",", list);
        }

        /// <summary>解析 list&lt;float&gt;，兼容 , ; | 空格 等分隔符</summary>
        public static List<float> ParseFloatList(string s)
        {
            var list = new List<float>();
            if (string.IsNullOrWhiteSpace(s)) return list;
            s = s.Trim().Trim('[', ']');
            foreach (var part in s.Split(s_listSeparators, System.StringSplitOptions.RemoveEmptyEntries))
            {
                if (float.TryParse(part.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v))
                    list.Add(v);
            }
            return list;
        }

        /// <summary>小数列表，逗号分隔，最多保留两位小数（0,1.5,0,1,3,1）</summary>
        public static string FormatFloatList(List<float> list)
        {
            if (list == null || list.Count == 0) return "";
            var parts = new string[list.Count];
            for (int i = 0; i < list.Count; i++) parts[i] = list[i].ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            return string.Join(",", parts);
        }
    }
}
