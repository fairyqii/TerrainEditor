using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace TerrainEditor.EditorTools
{
    /// <summary>
    /// 极简 xlsx 读写（无第三方依赖）。
    /// 读取：返回 页签名 → 二维字符串表。
    /// 写入：只替换/新增指定页签，工作簿中其它页签、样式、列宽、冻结窗格等原样保留。
    /// </summary>
    public static class XlsxUtil
    {
        const string NsMain = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string NsRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string NsPkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";
        const string NsCt = "http://schemas.openxmlformats.org/package/2006/content-types";
        const string RelWorksheet = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet";
        const string CtWorksheet = "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";

        public class SheetData
        {
            public string name;
            public List<List<string>> rows;
            /// <summary>列宽（字符数），仅新建页签时使用</summary>
            public float[] widths;
            /// <summary>冻结的表头行数，仅新建页签时使用</summary>
            public int headerRows = 3;
        }

        // ================================================================== 读取

        public static Dictionary<string, List<List<string>>> Read(string path)
        {
            var result = new Dictionary<string, List<List<string>>>();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                var shared = ReadSharedStrings(zip);
                foreach (var (name, part) in ListSheets(zip))
                {
                    var entry = zip.GetEntry(part);
                    if (entry == null) continue;
                    var doc = LoadXml(entry);
                    result[name] = ReadSheet(doc, shared);
                }
            }
            return result;
        }

        static XmlDocument LoadXml(ZipArchiveEntry entry)
        {
            var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            using (var s = entry.Open()) doc.Load(s);
            return doc;
        }

        static XmlDocument LoadXml(byte[] data)
        {
            var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            using (var s = new MemoryStream(data)) doc.Load(s);
            return doc;
        }

        static IEnumerable<XmlElement> Children(XmlNode n, string localName)
        {
            foreach (XmlNode c in n.ChildNodes)
                if (c is XmlElement e && e.LocalName == localName) yield return e;
        }

        static XmlElement Child(XmlNode n, string localName)
        {
            foreach (var e in Children(n, localName)) return e;
            return null;
        }

        static string RelId(XmlElement sheet)
        {
            foreach (XmlAttribute a in sheet.Attributes)
                if (a.LocalName == "id" && a.NamespaceURI.Contains("relationships")) return a.Value;
            return null;
        }

        static string ResolvePart(string baseDir, string target)
        {
            if (target.StartsWith("/")) return target.Substring(1);
            var parts = new List<string>((baseDir + "/" + target).Split('/'));
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i] == "..") { parts.RemoveAt(i); if (i > 0) parts.RemoveAt(i - 1); i -= 2; }
                else if (parts[i] == "." || parts[i] == "") { parts.RemoveAt(i); i--; }
            }
            return string.Join("/", parts);
        }

        /// <summary>(页签名, 部件路径)</summary>
        static List<(string, string)> ListSheets(ZipArchive zip)
        {
            var list = new List<(string, string)>();
            var wbEntry = zip.GetEntry("xl/workbook.xml");
            var relEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
            if (wbEntry == null || relEntry == null) return list;
            var rels = new Dictionary<string, string>();
            foreach (XmlElement r in LoadXml(relEntry).DocumentElement.ChildNodes.OfElements())
                rels[r.GetAttribute("Id")] = r.GetAttribute("Target");
            var sheets = Child(LoadXml(wbEntry).DocumentElement, "sheets");
            if (sheets == null) return list;
            foreach (var s in Children(sheets, "sheet"))
            {
                var rid = RelId(s);
                if (rid != null && rels.TryGetValue(rid, out var target)) list.Add((s.GetAttribute("name"), ResolvePart("xl", target)));
            }
            return list;
        }

        static List<string> ReadSharedStrings(ZipArchive zip)
        {
            var list = new List<string>();
            var e = zip.GetEntry("xl/sharedStrings.xml");
            if (e == null) return list;
            foreach (var si in Children(LoadXml(e).DocumentElement, "si")) list.Add(TextOf(si));
            return list;
        }

        /// <summary>单元格文本：直接的 t，或富文本 r/t（忽略拼音 rPh）</summary>
        static string TextOf(XmlElement si)
        {
            var sb = new StringBuilder();
            foreach (XmlNode n in si.ChildNodes)
            {
                if (!(n is XmlElement e)) continue;
                if (e.LocalName == "t") sb.Append(e.InnerText);
                else if (e.LocalName == "r")
                {
                    var t = Child(e, "t");
                    if (t != null) sb.Append(t.InnerText);
                }
            }
            return sb.ToString();
        }

        static List<List<string>> ReadSheet(XmlDocument doc, List<string> shared)
        {
            var rows = new List<List<string>>();
            var data = Child(doc.DocumentElement, "sheetData");
            if (data == null) return rows;
            int nextRow = 1;
            foreach (var row in Children(data, "row"))
            {
                int r = int.TryParse(row.GetAttribute("r"), out var rr) ? rr : nextRow;
                nextRow = r + 1;
                while (rows.Count < r) rows.Add(new List<string>());
                var line = rows[r - 1];
                int nextCol = 0;
                foreach (var c in Children(row, "c"))
                {
                    var refAttr = c.GetAttribute("r");
                    int col = string.IsNullOrEmpty(refAttr) ? nextCol : ColumnIndex(refAttr);
                    nextCol = col + 1;
                    while (line.Count <= col) line.Add("");
                    line[col] = CellValue(c, shared);
                }
            }
            // 去掉每行末尾的空单元格
            foreach (var line in rows)
                while (line.Count > 0 && string.IsNullOrEmpty(line[line.Count - 1])) line.RemoveAt(line.Count - 1);
            return rows;
        }

        static string CellValue(XmlElement c, List<string> shared)
        {
            var t = c.GetAttribute("t");
            if (t == "inlineStr")
            {
                var isEl = Child(c, "is");
                return isEl != null ? TextOf(isEl) : "";
            }
            var v = Child(c, "v")?.InnerText ?? "";
            switch (t)
            {
                case "s": return int.TryParse(v, out int i) && i >= 0 && i < shared.Count ? shared[i] : "";
                case "str":
                case "e":
                    return v;
                case "b": return v == "1" ? "TRUE" : "FALSE";
                default:
                    // 数字：整数去掉小数，浮点用最短表示（避免 0.1 显示成 0.10000000000000001）
                    if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                    {
                        if (Math.Abs(d) < 1e15 && Math.Abs(d - Math.Round(d)) < 1e-9) return ((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture);
                        return d.ToString("R", CultureInfo.InvariantCulture);
                    }
                    return v;
            }
        }

        public static int ColumnIndex(string cellRef)
        {
            int col = 0;
            foreach (char ch in cellRef)
            {
                if (ch >= 'A' && ch <= 'Z') col = col * 26 + (ch - 'A' + 1);
                else if (ch >= 'a' && ch <= 'z') col = col * 26 + (ch - 'a' + 1);
                else break;
            }
            return col - 1;
        }

        public static string ColumnName(int index)
        {
            var sb = new StringBuilder();
            index++;
            while (index > 0)
            {
                int m = (index - 1) % 26;
                sb.Insert(0, (char)('A' + m));
                index = (index - 1) / 26;
            }
            return sb.ToString();
        }

        // ================================================================== 写入

        /// <summary>写入页签。文件已存在时只替换这些页签，其它内容保留。</summary>
        public static void Write(string path, IList<SheetData> sheets)
        {
            var parts = new Dictionary<string, byte[]>();
            var order = new List<string>();
            bool existing = File.Exists(path);
            if (existing)
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    foreach (var e in zip.Entries)
                    {
                        if (e.FullName.EndsWith("/")) continue;
                        using (var s = e.Open())
                        using (var ms = new MemoryStream())
                        {
                            s.CopyTo(ms);
                            parts[e.FullName] = ms.ToArray();
                        }
                        order.Add(e.FullName);
                    }
                }
            }

            if (!existing || !parts.ContainsKey("xl/workbook.xml"))
            {
                parts.Clear();
                order.Clear();
                CreateSkeleton(parts, order);
                existing = false;
            }

            var wbDoc = LoadXml(parts["xl/workbook.xml"]);
            var relDoc = LoadXml(parts["xl/_rels/workbook.xml.rels"]);
            var ctDoc = LoadXml(parts["[Content_Types].xml"]);
            var sheetsEl = Child(wbDoc.DocumentElement, "sheets");

            // 公式计算链会引用被替换的单元格，删除后 Excel 会自动重建
            RemoveCalcChain(parts, order, relDoc, ctDoc);

            var rels = new Dictionary<string, XmlElement>();
            foreach (XmlElement r in relDoc.DocumentElement.ChildNodes.OfElements()) rels[r.GetAttribute("Id")] = r;

            foreach (var sheet in sheets)
            {
                string part = null;
                foreach (var s in Children(sheetsEl, "sheet"))
                {
                    if (s.GetAttribute("name") != sheet.name) continue;
                    var rid = RelId(s);
                    if (rid != null && rels.TryGetValue(rid, out var rel)) part = ResolvePart("xl", rel.GetAttribute("Target"));
                    break;
                }

                if (part != null && parts.TryGetValue(part, out var oldXml))
                {
                    parts[part] = ReplaceSheet(LoadXml(oldXml), sheet);
                }
                else
                {
                    part = AddSheet(wbDoc, sheetsEl, relDoc, ctDoc, parts, sheet.name);
                    parts[part] = NewSheet(sheet, !existing);
                    order.Add(part);
                }
            }

            parts["xl/workbook.xml"] = Save(wbDoc);
            parts["xl/_rels/workbook.xml.rels"] = Save(relDoc);
            parts["[Content_Types].xml"] = Save(ctDoc);

            // 先写临时文件再替换，避免写一半损坏
            var tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var written = new HashSet<string>();
                void Put(string name)
                {
                    if (!written.Add(name) || !parts.TryGetValue(name, out var data)) return;
                    var e = zip.CreateEntry(name, CompressionLevel.Optimal);
                    using (var s = e.Open()) s.Write(data, 0, data.Length);
                }
                Put("[Content_Types].xml");
                foreach (var name in order) Put(name);
                foreach (var name in parts.Keys) Put(name);
            }
            try
            {
                File.Copy(tmp, path, true);
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        static byte[] Save(XmlDocument doc)
        {
            var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false };
            using (var ms = new MemoryStream())
            {
                using (var w = XmlWriter.Create(ms, settings)) doc.Save(w);
                return ms.ToArray();
            }
        }

        static void RemoveCalcChain(Dictionary<string, byte[]> parts, List<string> order, XmlDocument relDoc, XmlDocument ctDoc)
        {
            if (!parts.Remove("xl/calcChain.xml")) return;
            order.Remove("xl/calcChain.xml");
            foreach (XmlElement r in new List<XmlElement>(relDoc.DocumentElement.ChildNodes.OfElements()))
                if (r.GetAttribute("Type").EndsWith("/calcChain")) relDoc.DocumentElement.RemoveChild(r);
            foreach (XmlElement o in new List<XmlElement>(ctDoc.DocumentElement.ChildNodes.OfElements()))
                if (o.GetAttribute("PartName") == "/xl/calcChain.xml") ctDoc.DocumentElement.RemoveChild(o);
        }

        static string AddSheet(XmlDocument wbDoc, XmlElement sheetsEl, XmlDocument relDoc, XmlDocument ctDoc, Dictionary<string, byte[]> parts, string name)
        {
            int n = 1;
            while (parts.ContainsKey($"xl/worksheets/sheet{n}.xml")) n++;
            string part = $"xl/worksheets/sheet{n}.xml";

            var usedIds = new HashSet<string>();
            foreach (XmlElement r in relDoc.DocumentElement.ChildNodes.OfElements()) usedIds.Add(r.GetAttribute("Id"));
            int ri = 1;
            while (usedIds.Contains("rId" + ri)) ri++;
            string rid = "rId" + ri;

            var rel = relDoc.CreateElement("Relationship", NsPkgRel);
            rel.SetAttribute("Id", rid);
            rel.SetAttribute("Type", RelWorksheet);
            rel.SetAttribute("Target", $"worksheets/sheet{n}.xml");
            relDoc.DocumentElement.AppendChild(rel);

            int maxSheetId = 0;
            foreach (var s in Children(sheetsEl, "sheet"))
                if (int.TryParse(s.GetAttribute("sheetId"), out int id)) maxSheetId = Math.Max(maxSheetId, id);
            var sheet = wbDoc.CreateElement("sheet", wbDoc.DocumentElement.NamespaceURI);
            sheet.SetAttribute("name", name);
            sheet.SetAttribute("sheetId", (maxSheetId + 1).ToString());
            var attr = wbDoc.CreateAttribute("r", "id", NsRel);
            attr.Value = rid;
            sheet.Attributes.Append(attr);
            sheetsEl.AppendChild(sheet);

            var ov = ctDoc.CreateElement("Override", NsCt);
            ov.SetAttribute("PartName", "/" + part);
            ov.SetAttribute("ContentType", CtWorksheet);
            ctDoc.DocumentElement.AppendChild(ov);
            return part;
        }

        // ------------------------------------------------------------------ 页签内容

        static bool IsNumericType(string t)
        {
            t = (t ?? "").Trim().ToLowerInvariant();
            return t == "int" || t == "float" || t == "enum" || t == "long" || t == "double";
        }

        static bool IsNumber(string v)
        {
            if (string.IsNullOrEmpty(v) || v.Trim() != v) return false;
            if (v.Length > 1 && v[0] == '0' && v[1] != '.') return false; // 保留前导 0 的文本
            return double.TryParse(v, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _);
        }

        /// <summary>生成 sheetData 的行（styleOf: 单元格引用 → 样式索引）</summary>
        static void BuildRows(StringBuilder sb, SheetData sheet, Func<int, int, int> styleOf)
        {
            var rows = sheet.rows;
            var types = rows.Count > 2 ? rows[2] : null;
            for (int r = 0; r < rows.Count; r++)
            {
                var line = rows[r];
                sb.Append("<row r=\"").Append(r + 1).Append("\">");
                for (int c = 0; c < line.Count; c++)
                {
                    var v = line[c] ?? "";
                    int style = styleOf(r, c);
                    if (v.Length == 0 && style <= 0) continue;
                    sb.Append("<c r=\"").Append(ColumnName(c)).Append(r + 1).Append('"');
                    if (style > 0) sb.Append(" s=\"").Append(style).Append('"');
                    if (v.Length == 0)
                    {
                        sb.Append("/>");
                        continue;
                    }
                    bool numeric = r >= sheet.headerRows && types != null && c < types.Count && IsNumericType(types[c]) && IsNumber(v);
                    if (numeric)
                    {
                        sb.Append("><v>").Append(v).Append("</v></c>");
                    }
                    else
                    {
                        sb.Append(" t=\"inlineStr\"><is><t");
                        if (v.Trim() != v || v.Contains("\n")) sb.Append(" xml:space=\"preserve\"");
                        sb.Append('>').Append(Escape(v)).Append("</t></is></c>");
                    }
                }
                sb.Append("</row>");
            }
        }

        static string Escape(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    default:
                        // 去掉 XML 不允许的控制字符
                        if (ch < 0x20 && ch != '\t' && ch != '\n' && ch != '\r') continue;
                        sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }

        /// <summary>新建页签：冻结表头、列宽、表头样式（新建工作簿时才有表头样式）</summary>
        static byte[] NewSheet(SheetData sheet, bool headerStyles)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<worksheet xmlns=\"").Append(NsMain).Append("\" xmlns:r=\"").Append(NsRel).Append("\">");
            if (sheet.headerRows > 0)
            {
                sb.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"").Append(sheet.headerRows)
                    .Append("\" topLeftCell=\"A").Append(sheet.headerRows + 1).Append("\" activePane=\"bottomLeft\" state=\"frozen\"/>")
                    .Append("<selection pane=\"bottomLeft\" activeCell=\"A").Append(sheet.headerRows + 1).Append("\" sqref=\"A").Append(sheet.headerRows + 1).Append("\"/>")
                    .Append("</sheetView></sheetViews>");
            }
            sb.Append("<sheetFormatPr defaultRowHeight=\"16.5\"/>");
            if (sheet.widths != null && sheet.widths.Length > 0)
            {
                sb.Append("<cols>");
                for (int i = 0; i < sheet.widths.Length; i++)
                    sb.Append("<col min=\"").Append(i + 1).Append("\" max=\"").Append(i + 1).Append("\" width=\"")
                        .Append(sheet.widths[i].ToString(CultureInfo.InvariantCulture)).Append("\" customWidth=\"1\"/>");
                sb.Append("</cols>");
            }
            sb.Append("<sheetData>");
            BuildRows(sb, sheet, (r, c) => headerStyles && r < sheet.headerRows ? (r == 0 ? 1 : 2) : 0);
            sb.Append("</sheetData>");
            sb.Append("<pageMargins left=\"0.7\" right=\"0.7\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/>");
            sb.Append("</worksheet>");
            return new UTF8Encoding(false).GetBytes(sb.ToString());
        }

        /// <summary>替换已有页签的数据，保留列宽、冻结窗格、单元格样式等</summary>
        static byte[] ReplaceSheet(XmlDocument doc, SheetData sheet)
        {
            var root = doc.DocumentElement;
            var dataEl = Child(root, "sheetData");

            // 记录原有单元格样式：表头按单元格，数据行按列（取最后一个数据行）
            var cellStyle = new Dictionary<(int, int), int>();
            var colStyle = new Dictionary<int, int>();
            if (dataEl != null)
            {
                int nextRow = 1;
                foreach (var row in Children(dataEl, "row"))
                {
                    int r = int.TryParse(row.GetAttribute("r"), out var rr) ? rr : nextRow;
                    nextRow = r + 1;
                    int nextCol = 0;
                    foreach (var c in Children(row, "c"))
                    {
                        var refAttr = c.GetAttribute("r");
                        int col = string.IsNullOrEmpty(refAttr) ? nextCol : ColumnIndex(refAttr);
                        nextCol = col + 1;
                        if (!int.TryParse(c.GetAttribute("s"), out int s)) continue;
                        cellStyle[(r - 1, col)] = s;
                        if (r > sheet.headerRows) colStyle[col] = s;
                    }
                }
            }

            int StyleOf(int r, int c)
            {
                if (cellStyle.TryGetValue((r, c), out int s)) return s;
                if (r >= sheet.headerRows && colStyle.TryGetValue(c, out s)) return s;
                return 0;
            }

            var sb = new StringBuilder();
            BuildRows(sb, sheet, StyleOf);
            var frag = LoadXml(new UTF8Encoding(false).GetBytes($"<sheetData xmlns=\"{root.NamespaceURI}\">{sb}</sheetData>"));
            var newData = (XmlElement)doc.ImportNode(frag.DocumentElement, true);
            newData.RemoveAttribute("xmlns"); // 与父节点相同的默认命名空间，无需重复声明

            if (dataEl != null) root.ReplaceChild(newData, dataEl);
            else root.AppendChild(newData);

            // 尺寸信息由 Excel 重新计算
            var dim = Child(root, "dimension");
            if (dim != null) root.RemoveChild(dim);
            return Save(doc);
        }

        // ------------------------------------------------------------------ 新建工作簿骨架

        static void CreateSkeleton(Dictionary<string, byte[]> parts, List<string> order)
        {
            var utf8 = new UTF8Encoding(false);
            const string decl = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
            void Add(string name, string xml)
            {
                parts[name] = utf8.GetBytes(decl + xml);
                order.Add(name);
            }

            Add("[Content_Types].xml",
                "<Types xmlns=\"" + NsCt + "\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
                "</Types>");
            Add("_rels/.rels",
                "<Relationships xmlns=\"" + NsPkgRel + "\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                "</Relationships>");
            Add("xl/workbook.xml",
                "<workbook xmlns=\"" + NsMain + "\" xmlns:r=\"" + NsRel + "\">" +
                "<bookViews><workbookView xWindow=\"0\" yWindow=\"0\" windowWidth=\"28800\" windowHeight=\"16000\"/></bookViews>" +
                "<sheets/></workbook>");
            Add("xl/_rels/workbook.xml.rels",
                "<Relationships xmlns=\"" + NsPkgRel + "\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
                "</Relationships>");
            // 样式：0 默认；1 第一行表头（加粗+浅蓝底）；2 第二/三行表头（灰字+浅灰底）
            Add("xl/styles.xml",
                "<styleSheet xmlns=\"" + NsMain + "\">" +
                "<fonts count=\"3\">" +
                "<font><sz val=\"11\"/><name val=\"等线\"/><family val=\"2\"/><charset val=\"134\"/></font>" +
                "<font><b/><sz val=\"11\"/><name val=\"等线\"/><family val=\"2\"/><charset val=\"134\"/></font>" +
                "<font><sz val=\"10\"/><color rgb=\"FF7F7F7F\"/><name val=\"等线\"/><family val=\"2\"/><charset val=\"134\"/></font>" +
                "</fonts>" +
                "<fills count=\"4\">" +
                "<fill><patternFill patternType=\"none\"/></fill>" +
                "<fill><patternFill patternType=\"gray125\"/></fill>" +
                "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFDDEBF7\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
                "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF2F2F2\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
                "</fills>" +
                "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
                "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                "<cellXfs count=\"3\">" +
                "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
                "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/>" +
                "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"3\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/>" +
                "</cellXfs>" +
                "<cellStyles count=\"1\"><cellStyle name=\"常规\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
                "</styleSheet>");
        }

        static IEnumerable<XmlElement> OfElements(this XmlNodeList list)
        {
            foreach (XmlNode n in list)
                if (n is XmlElement e) yield return e;
        }
    }
}
