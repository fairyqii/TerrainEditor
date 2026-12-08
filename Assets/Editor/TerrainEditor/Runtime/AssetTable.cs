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
        public List<float> occupy = new List<float>();
        /// <summary>拓扑ID（0=无拓扑，直接使用模型路径）</summary>
        public int topologyId;
        /// <summary>一级类型 1地形 2地砖 3地毯 4家具</summary>
        public int type1 = 1;
        /// <summary>二级类型（如草地、水地形）</summary>
        public int type2;
        /// <summary>物品堆叠上限（背包中一格最多叠放的数量）</summary>
        public int stack = DefaultStack;
        /// <summary>
        /// 材质路径（普通地砖用）：铺上后把同一格地形的「地砖面」换成这个材质。
        /// 不填材质的地砖（如斜边地砖）只输出自己拓扑中的 Prefab；拓扑中有勾选「地砖面」的输出时，铺了它的格子不再生成地形的地砖面
        /// </summary>
        public string material = "";

        public const int DefaultStack = 99;
        /// <summary>表中未知列，原样保留</summary>
        public List<string> extra = new List<string>();

        public int Slot => TEDefine.SlotOfType1(type1);
        public bool ValidType1 => TEDefine.IsValidType1(type1);
        public bool IsTile => type1 == (int)ObjectType1.Tile;
        public bool HasMaterial => !string.IsNullOrEmpty(material);

        public AssetRow Clone()
        {
            var r = (AssetRow)MemberwiseClone();
            r.occupy = new List<float>(occupy);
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

        public static readonly string[] ColDesc = { "ID", "名称", "图标", "模型路径", "占据空间", "拓扑ID", "一级类型", "二级类型", "物品堆叠", "材质" };
        public static readonly string[] ColName = { "id", "name", "icon", "modelPath", "occupy", "topologyId", "type1", "type2", "stack", "material" };
        public static readonly string[] ColType = { "int", "string", "string", "string", "list<float>", "int", "enum", "enum", "int", "string" };
        public static readonly float[] ColWidth = { 10, 14, 40, 46, 16, 9, 9, 9, 9, 46 };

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
                // 旧格式：占据空间列类型为 list<int>，按格子存储 → 读入时换算成米
                bool legacyOccupy = known[4] >= 0 && known[4] < typeRow.Count &&
                                    string.Equals(typeRow[known[4]].Trim(), "list<int>", StringComparison.OrdinalIgnoreCase);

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
                        occupy = legacyOccupy
                            ? OccupyUtil.FromLegacyCells(CsvUtil.ParseFloatList(Cell(line, known, 4)))
                            : CsvUtil.ParseFloatList(Cell(line, known, 4)),
                        topologyId = ParseInt(Cell(line, known, 5)),
                        type1 = ParseInt(Cell(line, known, 6), 1),
                        type2 = ParseInt(Cell(line, known, 7)),
                        // 没有这一列（旧表）或单元格为空时为 99
                        stack = ParseInt(Cell(line, known, 8), AssetRow.DefaultStack),
                        material = Cell(line, known, 9),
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
                    CsvUtil.FormatFloatList(r.occupy),
                    r.topologyId != 0 ? r.topologyId.ToString() : "",
                    r.type1.ToString(),
                    r.type2 != 0 ? r.type2.ToString() : "",
                    r.stack.ToString(),
                    r.material ?? "",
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

    /// <summary>占据空间 box（单位：米，相对模型坐标原点）</summary>
    public struct OccupyBox
    {
        /// <summary>box 中心相对模型原点的偏移。例：原点在地面中心、高 3 米的模型 → (0, 1.5, 0)</summary>
        public Vector3 center;
        /// <summary>box 尺寸</summary>
        public Vector3 size;
    }

    /// <summary>
    /// 占据空间：资产表中每 6 个数为一个 box —— 中心偏移 x,y,z + 尺寸 x,y,z（米）。
    /// 放到网格上时换算成占据的格子：水平按格子尺寸，竖直按层高；超出格子不到 10% 的部分忽略。
    /// </summary>
    public static class OccupyUtil
    {
        /// <summary>容差（格子比例）：模型略大于格子（如 1.02 米）时不算占据相邻格</summary>
        const float Tolerance = 0.1f;

        public static List<OccupyBox> Parse(List<float> data)
        {
            var list = new List<OccupyBox>();
            if (data == null) return list;
            for (int i = 0; i + 5 < data.Count; i += 6)
            {
                list.Add(new OccupyBox
                {
                    center = new Vector3(data[i], data[i + 1], data[i + 2]),
                    size = new Vector3(Mathf.Abs(data[i + 3]), Mathf.Abs(data[i + 4]), Mathf.Abs(data[i + 5])),
                });
            }
            return list;
        }

        public static void Write(List<OccupyBox> boxes, List<float> output)
        {
            output.Clear();
            foreach (var b in boxes)
            {
                output.Add(Round(b.center.x)); output.Add(Round(b.center.y)); output.Add(Round(b.center.z));
                output.Add(Round(b.size.x)); output.Add(Round(b.size.y)); output.Add(Round(b.size.z));
            }
        }

        public static float Round(float v) => Mathf.Round(v * 100f) / 100f;

        /// <summary>
        /// 旧格式（按格子）→ 米：每 6 个数为 偏移 x,y(层),z + 尺寸 x,y(层),z，覆盖 起点 = 偏移 - (尺寸-1)/2。
        /// 例：0,0,0,1,1,1（占 1 格 1 层）→ 0,0.75,0,1,1.5,1。
        /// </summary>
        public static List<float> FromLegacyCells(List<float> data)
        {
            float cs = TEDefine.DefaultCellSize, lh = TEDefine.DefaultLayerHeight;
            var boxes = new List<OccupyBox>();
            for (int i = 0; data != null && i + 5 < data.Count; i += 6)
            {
                int ox = Mathf.RoundToInt(data[i]), oy = Mathf.RoundToInt(data[i + 1]), oz = Mathf.RoundToInt(data[i + 2]);
                int sx = Mathf.Max(1, Mathf.RoundToInt(data[i + 3])), sy = Mathf.Max(1, Mathf.RoundToInt(data[i + 4])), sz = Mathf.Max(1, Mathf.RoundToInt(data[i + 5]));
                int ys = oy - (sy - 1) / 2;
                boxes.Add(new OccupyBox
                {
                    center = new Vector3(ox * cs, (ys + sy * 0.5f) * lh, oz * cs),
                    size = new Vector3(sx * cs, sy * lh, sz * cs),
                });
            }
            var result = new List<float>();
            Write(boxes, result);
            return result;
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

        public static void GetCells(List<float> occupy, Vector3Int anchor, int rot, List<Vector3Int> result) =>
            GetCells(occupy, anchor, rot, TEDefine.DefaultCellSize, TEDefine.DefaultLayerHeight, result);

        /// <summary>
        /// 计算物体在世界中占据的格子。锚点格水平范围为 [-cs/2, cs/2]，竖直范围为 [0, 层高)（模型原点在格子地面中心）。
        /// 占据空间为空时默认只占据锚点格。
        /// </summary>
        public static void GetCells(List<float> occupy, Vector3Int anchor, int rot, float cellSize, float layerHeight, List<Vector3Int> result)
        {
            result.Clear();
            var boxes = Parse(occupy);
            if (boxes.Count == 0)
            {
                result.Add(anchor);
                return;
            }
            cellSize = Mathf.Max(0.01f, cellSize);
            layerHeight = Mathf.Max(0.01f, layerHeight);

            var set = new HashSet<Vector3Int>();
            foreach (var b in boxes)
            {
                GetBoxRange(b, cellSize, layerHeight, out var lo, out var hi);
                for (int x = lo.x; x <= hi.x; x++)
                for (int y = lo.y; y <= hi.y; y++)
                for (int z = lo.z; z <= hi.z; z++)
                {
                    var cell = anchor + Rotate(new Vector3Int(x, y, z), rot);
                    if (set.Add(cell)) result.Add(cell);
                }
            }
            if (result.Count == 0) result.Add(anchor);
        }

        /// <summary>
        /// 逐个 box 计算占据的格子范围（已按 rot 旋转、加上锚点），每个 box 一项（最小格, 最大格，两端都包含），
        /// 用于把每个 box 单独显示出来。占据空间为空时只有锚点格。
        /// </summary>
        public static void GetBoxRanges(List<float> occupy, Vector3Int anchor, int rot, float cellSize, float layerHeight,
            List<(Vector3Int min, Vector3Int max)> result)
        {
            result.Clear();
            var boxes = Parse(occupy);
            if (boxes.Count == 0)
            {
                result.Add((anchor, anchor));
                return;
            }
            cellSize = Mathf.Max(0.01f, cellSize);
            layerHeight = Mathf.Max(0.01f, layerHeight);
            foreach (var b in boxes)
            {
                GetBoxRange(b, cellSize, layerHeight, out var lo, out var hi);
                // 旋转 90° 的倍数后，对角两格仍是对角，重新取最小/最大即可
                var a = anchor + Rotate(lo, rot);
                var c = anchor + Rotate(hi, rot);
                result.Add((Vector3Int.Min(a, c), Vector3Int.Max(a, c)));
            }
        }

        /// <summary>一个 box 占据的格子范围（未旋转，相对锚点，两端都包含）</summary>
        static void GetBoxRange(OccupyBox b, float cellSize, float layerHeight, out Vector3Int lo, out Vector3Int hi)
        {
            var min = b.center - b.size * 0.5f;
            var max = b.center + b.size * 0.5f;
            int x0 = Mathf.CeilToInt(min.x / cellSize - 0.5f + Tolerance), x1 = Mathf.FloorToInt(max.x / cellSize + 0.5f - Tolerance);
            int z0 = Mathf.CeilToInt(min.z / cellSize - 0.5f + Tolerance), z1 = Mathf.FloorToInt(max.z / cellSize + 0.5f - Tolerance);
            int y0 = Mathf.FloorToInt(min.y / layerHeight + Tolerance), y1 = Mathf.CeilToInt(max.y / layerHeight - Tolerance) - 1;
            // 很小的 box 至少占据它中心所在的格子
            var c = b.center;
            if (x1 < x0) x0 = x1 = Mathf.RoundToInt(c.x / cellSize);
            if (z1 < z0) z0 = z1 = Mathf.RoundToInt(c.z / cellSize);
            if (y1 < y0) y0 = y1 = Mathf.FloorToInt(c.y / layerHeight);
            // 物体放在所在层的地面上：埋在地面以下的部分（下沉的路面、半埋的石头、房屋地基）不占据下一层，
            // 否则这类物体会被算到下一层，在本层删不掉，还会挡住下一层的摆放
            if (y0 < 0) y0 = 0;
            if (y1 < y0) y1 = y0;
            lo = new Vector3Int(x0, y0, z0);
            hi = new Vector3Int(x1, y1, z1);
        }
    }
}
