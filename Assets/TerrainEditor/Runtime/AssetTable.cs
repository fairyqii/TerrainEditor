using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>资产表中的一行</summary>
    [Serializable]
    public class AssetRow
    {
        public int id;
        public string name = "";
        /// <summary>图标路径（不能为空）</summary>
        public string icon = "";
        /// <summary>模型路径（可以为空，为空时完全由拓扑决定输出）</summary>
        public string modelPath = "";
        /// <summary>占据空间：每6个int为一个box：中心偏移x,y,z + 尺寸x,y,z（单位：格，y为层）</summary>
        public List<int> occupy = new List<int>();
        /// <summary>拓扑ID（0=无拓扑，直接使用模型路径）</summary>
        public int topologyId;
        /// <summary>一级类型 1地形 2地砖 3地毯 4家具</summary>
        public int type1 = 1;
        /// <summary>二级类型（如草地、水地形）</summary>
        public int type2;
        /// <summary>表中未知列，原样保留</summary>
        public List<string> extra = new List<string>();

        public int Slot => TEDefine.SlotOfType1(type1);
        public bool ValidType1 => TEDefine.IsValidType1(type1);

        public AssetRow Clone()
        {
            var r = (AssetRow)MemberwiseClone();
            r.occupy = new List<int>(occupy);
            r.extra = new List<string>(extra);
            return r;
        }

        public string Label => $"{id} {name}";
    }

    /// <summary>一级/二级类型枚举项</summary>
    [Serializable]
    public class TypeDef
    {
        public int id;
        public string name = "";
        /// <summary>二级类型所属的一级类型（一级类型无此字段）</summary>
        public int type1;
        public string desc = "";

        public TypeDef Clone() => (TypeDef)MemberwiseClone();
    }

    /// <summary>
    /// 资产配置表（xlsx，三个页签）：
    /// 「资产表」「一级类型」「二级类型」。每个页签：
    /// 第1行中文字段描述；第2行字段名称；第3行值类型(int,float,enum,string,list&lt;int&gt;)；第4行起为数据。
    /// </summary>
    public class AssetTable
    {
        public const string SheetMain = "资产表";
        public const string SheetType1 = "一级类型";
        public const string SheetType2 = "二级类型";

        public static readonly string[] ColDesc = { "ID", "名称", "图标", "模型路径", "占据空间", "拓扑ID", "一级类型", "二级类型" };
        public static readonly string[] ColName = { "id", "name", "icon", "modelPath", "occupy", "topologyId", "type1", "type2" };
        public static readonly string[] ColType = { "int", "string", "string", "string", "list<int>", "int", "enum", "enum" };
        public static readonly float[] ColWidth = { 10, 14, 40, 46, 16, 9, 9, 9 };

        static readonly string[] T1Desc = { "一级类型ID", "名称", "说明" };
        static readonly string[] T1Name = { "id", "name", "desc" };
        static readonly string[] T1Type = { "int", "string", "string" };
        public static readonly float[] T1Width = { 12, 14, 40 };

        static readonly string[] T2Desc = { "二级类型ID", "名称", "所属一级类型", "说明" };
        static readonly string[] T2Name = { "id", "name", "type1", "desc" };
        static readonly string[] T2Type = { "int", "string", "enum", "string" };
        public static readonly float[] T2Width = { 12, 14, 14, 40 };

        public List<AssetRow> rows = new List<AssetRow>();
        public List<string> extraDesc = new List<string>();
        public List<string> extraName = new List<string>();
        public List<string> extraType = new List<string>();

        /// <summary>一级类型（固定 1~4，只能改名称/说明）</summary>
        public List<TypeDef> type1Defs = new List<TypeDef>();
        /// <summary>二级类型</summary>
        public List<TypeDef> type2Defs = new List<TypeDef>();

        Dictionary<int, AssetRow> m_Map;
        Dictionary<int, TypeDef> m_T2Map;
        bool m_Dirty = true;

        public void MarkDirty() => m_Dirty = true;

        void EnsureIndex()
        {
            if (!m_Dirty && m_Map != null) return;
            m_Map = new Dictionary<int, AssetRow>();
            foreach (var r in rows)
                if (r != null && !m_Map.ContainsKey(r.id)) m_Map.Add(r.id, r);
            m_T2Map = new Dictionary<int, TypeDef>();
            foreach (var t in type2Defs)
                if (t != null && !m_T2Map.ContainsKey(t.id)) m_T2Map.Add(t.id, t);
            m_Dirty = false;
        }

        public AssetRow Get(int id)
        {
            EnsureIndex();
            return m_Map.TryGetValue(id, out var r) ? r : null;
        }

        public bool Contains(int id) => Get(id) != null;

        public TypeDef GetType2(int id)
        {
            EnsureIndex();
            return m_T2Map.TryGetValue(id, out var t) ? t : null;
        }

        public TypeDef GetType1(int id) => type1Defs.Find(t => t.id == id);

        public string Type1Name(int id)
        {
            var t = GetType1(id);
            return t != null && !string.IsNullOrEmpty(t.name) ? t.name : TEDefine.DefaultType1Name(id);
        }

        public string Type2Name(int id)
        {
            var t = GetType2(id);
            return t != null ? t.name : null;
        }

        /// <summary>按一级类型建议下一个可用 ID（地形100001起，地砖200001起...）</summary>
        public int SuggestNextId(int type1)
        {
            int baseId = TEDefine.IdBaseOfType1(type1);
            int max = baseId;
            foreach (var r in rows)
                if (r.id > baseId && r.id < baseId + 100000 && r.id > max) max = r.id;
            int next = max + 1;
            while (Contains(next)) next++;
            return next;
        }

        /// <summary>建议下一个二级类型ID：一级类型×100 + 序号（地形 101、102…，家具 401…）</summary>
        public int SuggestNextType2(int type1)
        {
            int baseId = Mathf.Clamp(type1, 1, TEDefine.SlotCount) * 100;
            int max = baseId;
            foreach (var t in type2Defs)
                if (t.id > baseId && t.id < baseId + 100 && t.id > max) max = t.id;
            int next = max + 1;
            while (GetType2(next) != null) next++;
            return next;
        }

        public void CopyFrom(AssetTable other)
        {
            rows = other.rows;
            extraDesc = other.extraDesc;
            extraName = other.extraName;
            extraType = other.extraType;
            type1Defs = other.type1Defs;
            type2Defs = other.type2Defs;
            MarkDirty();
        }

        /// <summary>补齐一级类型 1~4；缺失的二级类型从资产中收集（名称为空）</summary>
        public void EnsureTypeDefs()
        {
            type1Defs.RemoveAll(t => t == null || !TEDefine.IsValidType1(t.id));
            for (int i = 1; i <= TEDefine.SlotCount; i++)
            {
                if (type1Defs.Exists(t => t.id == i)) continue;
                type1Defs.Add(new TypeDef { id = i, name = TEDefine.DefaultType1Name(i), desc = TEDefine.DefaultType1Desc(i) });
            }
            type1Defs.Sort((a, b) => a.id.CompareTo(b.id));
            type2Defs.RemoveAll(t => t == null);
            MarkDirty();
        }

        // ------------------------------------------------------------------ 页签数据（二维表）

        static int[] MapColumns(List<string> nameRow, string[] names, List<int> extraCols)
        {
            var known = new int[names.Length];
            for (int k = 0; k < known.Length; k++) known[k] = -1;
            for (int c = 0; nameRow != null && c < nameRow.Count; c++)
            {
                string n = nameRow[c].Trim();
                if (string.IsNullOrEmpty(n)) continue;
                int k = Array.FindIndex(names, x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase));
                if (k >= 0 && known[k] < 0) known[k] = c;
                else extraCols?.Add(c);
            }
            return known;
        }

        static string Cell(List<string> line, int[] known, int k) => known[k] >= 0 && known[k] < line.Count ? line[known[k]].Trim() : "";

        static int ParseInt(string s, int def = 0)
        {
            if (string.IsNullOrWhiteSpace(s)) return def;
            if (int.TryParse(s, out int v)) return v;
            // Excel 可能把整数存成 1.0
            return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) ? (int)Math.Round(d) : def;
        }

        /// <summary>从三个页签的数据构建（缺少的页签使用默认值）</summary>
        public static AssetTable FromSheets(List<List<string>> main, List<List<string>> type1, List<List<string>> type2, List<string> errors = null)
        {
            var table = new AssetTable();

            // ---- 资产表
            if (main == null || main.Count < 3)
            {
                errors?.Add("资产表格式错误：至少需要3行表头（中文描述/字段名/值类型）");
            }
            else
            {
                var descRow = main[0];
                var typeRow = main[2];
                var extraCols = new List<int>();
                var known = MapColumns(main[1], ColName, extraCols);
                foreach (var c in extraCols)
                {
                    table.extraName.Add(main[1][c].Trim());
                    table.extraDesc.Add(c < descRow.Count ? descRow[c] : "");
                    table.extraType.Add(c < typeRow.Count ? typeRow[c] : "string");
                }
                if (known[0] < 0) errors?.Add("资产表缺少 id 列");

                for (int r = 3; r < main.Count; r++)
                {
                    var line = main[r];
                    if (line.TrueForAll(string.IsNullOrWhiteSpace)) continue;
                    var idText = Cell(line, known, 0);
                    int id = ParseInt(idText, int.MinValue);
                    if (id == int.MinValue)
                    {
                        errors?.Add($"资产表第{r + 1}行 ID 不是整数：'{idText}'");
                        continue;
                    }
                    var row = new AssetRow
                    {
                        id = id,
                        name = Cell(line, known, 1),
                        icon = Cell(line, known, 2),
                        modelPath = Cell(line, known, 3),
                        occupy = CsvUtil.ParseIntList(Cell(line, known, 4)),
                        topologyId = ParseInt(Cell(line, known, 5)),
                        type1 = ParseInt(Cell(line, known, 6), 1),
                        type2 = ParseInt(Cell(line, known, 7)),
                    };
                    foreach (var c in extraCols) row.extra.Add(c < line.Count ? line[c] : "");
                    table.rows.Add(row);
                }
            }

            // ---- 一级类型
            if (type1 != null && type1.Count >= 3)
            {
                var known = MapColumns(type1[1], T1Name, null);
                for (int r = 3; r < type1.Count; r++)
                {
                    var line = type1[r];
                    if (line.TrueForAll(string.IsNullOrWhiteSpace)) continue;
                    int id = ParseInt(Cell(line, known, 0), int.MinValue);
                    if (!TEDefine.IsValidType1(id))
                    {
                        errors?.Add($"一级类型页签第{r + 1}行：ID '{Cell(line, known, 0)}' 无效，只能是 1~4");
                        continue;
                    }
                    if (table.type1Defs.Exists(t => t.id == id)) continue;
                    table.type1Defs.Add(new TypeDef { id = id, name = Cell(line, known, 1), desc = Cell(line, known, 2) });
                }
            }

            // ---- 二级类型
            if (type2 != null && type2.Count >= 3)
            {
                var known = MapColumns(type2[1], T2Name, null);
                for (int r = 3; r < type2.Count; r++)
                {
                    var line = type2[r];
                    if (line.TrueForAll(string.IsNullOrWhiteSpace)) continue;
                    int id = ParseInt(Cell(line, known, 0), int.MinValue);
                    if (id == int.MinValue)
                    {
                        errors?.Add($"二级类型页签第{r + 1}行：ID 不是整数");
                        continue;
                    }
                    table.type2Defs.Add(new TypeDef
                    {
                        id = id,
                        name = Cell(line, known, 1),
                        type1 = ParseInt(Cell(line, known, 2)),
                        desc = Cell(line, known, 3),
                    });
                }
            }
            else
            {
                // 没有二级类型页签（旧的 CSV）：从资产中收集
                foreach (var row in table.rows)
                {
                    if (row.type2 == 0 || table.type2Defs.Exists(t => t.id == row.type2)) continue;
                    table.type2Defs.Add(new TypeDef { id = row.type2, type1 = row.type1 });
                }
                table.type2Defs.Sort((a, b) => a.id.CompareTo(b.id));
            }

            table.EnsureTypeDefs();
            return table;
        }

        static List<List<string>> Header(string[] desc, string[] names, string[] types)
        {
            return new List<List<string>> { new List<string>(desc), new List<string>(names), new List<string>(types) };
        }

        public List<List<string>> MainSheet()
        {
            var data = Header(ColDesc, ColName, ColType);
            data[0].AddRange(extraDesc);
            data[1].AddRange(extraName);
            data[2].AddRange(extraType);
            foreach (var r in rows)
            {
                var line = new List<string>
                {
                    r.id.ToString(),
                    r.name ?? "",
                    r.icon ?? "",
                    r.modelPath ?? "",
                    CsvUtil.FormatIntList(r.occupy),
                    r.topologyId != 0 ? r.topologyId.ToString() : "",
                    r.type1.ToString(),
                    r.type2 != 0 ? r.type2.ToString() : "",
                };
                for (int i = 0; i < extraName.Count; i++) line.Add(i < r.extra.Count ? r.extra[i] : "");
                data.Add(line);
            }
            return data;
        }

        public List<List<string>> Type1Sheet()
        {
            var data = Header(T1Desc, T1Name, T1Type);
            foreach (var t in type1Defs) data.Add(new List<string> { t.id.ToString(), t.name ?? "", t.desc ?? "" });
            return data;
        }

        public List<List<string>> Type2Sheet()
        {
            var data = Header(T2Desc, T2Name, T2Type);
            foreach (var t in type2Defs)
                data.Add(new List<string> { t.id.ToString(), t.name ?? "", t.type1 != 0 ? t.type1.ToString() : "", t.desc ?? "" });
            return data;
        }

        // ------------------------------------------------------------------ 文本快照（用于撤销/脏标记/对比）

        const string SnapshotSeparator = "\n\u001eSHEET\u001e\n";

        /// <summary>三个页签拼成一段文本（CSV）</summary>
        public string ToText()
        {
            return CsvUtil.Write(MainSheet()) + SnapshotSeparator + CsvUtil.Write(Type1Sheet()) + SnapshotSeparator + CsvUtil.Write(Type2Sheet());
        }

        public static AssetTable FromText(string text, List<string> errors = null)
        {
            var parts = (text ?? "").Split(new[] { SnapshotSeparator }, StringSplitOptions.None);
            return FromSheets(CsvUtil.Parse(parts[0]),
                parts.Length > 1 ? CsvUtil.Parse(parts[1]) : null,
                parts.Length > 2 ? CsvUtil.Parse(parts[2]) : null, errors);
        }

        /// <summary>旧版单页 CSV</summary>
        public static AssetTable FromCsv(string text, List<string> errors = null) => FromSheets(CsvUtil.Parse(text), null, null, errors);
    }

    // ---------------------------------------------------------------------- 占据空间

    public struct OccupyBox
    {
        /// <summary>box 中心相对模型锚点格的偏移（x, y=层, z）</summary>
        public Vector3Int offset;
        /// <summary>box 尺寸（格）</summary>
        public Vector3Int size;
    }

    public static class OccupyUtil
    {
        public static List<OccupyBox> Parse(List<int> data)
        {
            var list = new List<OccupyBox>();
            if (data == null) return list;
            for (int i = 0; i + 5 < data.Count; i += 6)
            {
                list.Add(new OccupyBox
                {
                    offset = new Vector3Int(data[i], data[i + 1], data[i + 2]),
                    size = new Vector3Int(Mathf.Max(1, data[i + 3]), Mathf.Max(1, data[i + 4]), Mathf.Max(1, data[i + 5])),
                });
            }
            return list;
        }

        public static void Write(List<OccupyBox> boxes, List<int> output)
        {
            output.Clear();
            foreach (var b in boxes)
            {
                output.Add(b.offset.x); output.Add(b.offset.y); output.Add(b.offset.z);
                output.Add(b.size.x); output.Add(b.size.y); output.Add(b.size.z);
            }
        }

        /// <summary>绕Y轴顺时针（俯视）旋转 rot*90°</summary>
        public static Vector3Int Rotate(Vector3Int o, int rot)
        {
            int x = o.x, z = o.z;
            for (int i = 0; i < (rot & 3); i++)
            {
                int t = x; x = z; z = -t;
            }
            return new Vector3Int(x, o.y, z);
        }

        /// <summary>
        /// 计算物体在世界中占据的格子。每个 box 的覆盖范围：start = offset - (size-1)/2，长度 size。
        /// 占据空间为空时默认只占据锚点格。
        /// </summary>
        public static void GetCells(List<int> occupy, Vector3Int anchor, int rot, List<Vector3Int> result)
        {
            result.Clear();
            var boxes = Parse(occupy);
            if (boxes.Count == 0)
            {
                result.Add(anchor);
                return;
            }

            var set = new HashSet<Vector3Int>();
            foreach (var b in boxes)
            {
                var start = new Vector3Int(
                    b.offset.x - (b.size.x - 1) / 2,
                    b.offset.y - (b.size.y - 1) / 2,
                    b.offset.z - (b.size.z - 1) / 2);
                for (int x = 0; x < b.size.x; x++)
                for (int y = 0; y < b.size.y; y++)
                for (int z = 0; z < b.size.z; z++)
                {
                    var c = anchor + Rotate(start + new Vector3Int(x, y, z), rot);
                    if (set.Add(c)) result.Add(c);
                }
            }
            if (result.Count == 0) result.Add(anchor);
        }
    }
}
