using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    // ====================================================================== 格子判定条件

    /// <summary>格子判定类型（“是”与“不是”互斥，一个格子只能选其一）</summary>
    public enum CellCondType
    {
        Ignore = 0,   // 无需判断此格（默认）
        Empty = 1,    // 此格为空
        NotEmpty = 2, // 此格不为空（有任意物体）
        Is = 3,       // 是 列表中任意一个
        IsNot = 4,    // 不是 列表中任何一个
    }

    /// <summary>是/不是 的匹配字段：ID / 一级类型 / 二级类型</summary>
    public enum MatchField
    {
        Id = 0,
        Type1 = 1,
        Type2 = 2,
    }

    /// <summary>判定时检查格子中的哪个槽位</summary>
    public enum SlotScope
    {
        SameType = 0,  // 与当前绘制物体相同一级类型的槽位（默认）
        AnySlot = 1,   // 格子里任意槽位
        Terrain = 2,
        Tile = 3,
        Carpet = 4,
        Furniture = 5,
    }

    [Serializable]
    public class CellCondition
    {
        public CellCondType type = CellCondType.Ignore;
        public MatchField field = MatchField.Id;
        public SlotScope scope = SlotScope.SameType;

        /// <summary>值列表（ID / 一级类型 / 二级类型），列表内为“或”关系</summary>
        public List<int> values = new List<int>();
        /// <summary>引用的物体集合（仅 ID 模式），-1 = 自身ID</summary>
        public List<int> sets = new List<int>();

        public bool IsMatch => type == CellCondType.Is || type == CellCondType.IsNot;
        public bool HasValues => values.Count > 0 || (field == MatchField.Id && sets.Count > 0);

        public CellCondition Clone()
        {
            var c = new CellCondition();
            c.CopyFrom(this);
            return c;
        }

        public void CopyFrom(CellCondition o)
        {
            type = o.type;
            field = o.field;
            scope = o.scope;
            values = new List<int>(o.values);
            sets = new List<int>(o.sets);
        }

        public void Reset() => CopyFrom(new CellCondition());

        public void ClearValues()
        {
            values.Clear();
            sets.Clear();
        }

        public void Sanitize()
        {
            values ??= new List<int>();
            sets ??= new List<int>();
            if (!Enum.IsDefined(typeof(CellCondType), type)) type = CellCondType.Ignore;
        }

        /// <summary>用于比较两个条件是否相同</summary>
        public string Key()
        {
            if (!IsMatch) return (int)type + ":" + (int)scope;
            return $"{(int)type}:{(int)field}:{(int)scope}:{string.Join(",", Sorted(values))}|{string.Join(",", Sorted(sets))}";
        }

        static List<int> Sorted(List<int> l)
        {
            var c = new List<int>(l);
            c.Sort();
            return c;
        }
    }

    // ====================================================================== 输出

    [Serializable]
    public class OutputEntry
    {
        public int prefabId;
        /// <summary>随机模式下的权重</summary>
        public float weight = 1f;
        /// <summary>赋予的材质（Assets 路径）；为空 = 使用 Prefab 默认材质</summary>
        public string material = "";
        /// <summary>编辑器用 GUID，材质移动 / 改名后自动修复路径</summary>
        public string materialGuid = "";
        /// <summary>是否偏移；勾选后输出位置沿 Y 轴偏移 offsetY（米）</summary>
        public bool useOffset;
        public float offsetY;
        /// <summary>地砖面：这一格铺了普通地砖时，把该 Prefab 的材质换成地砖材质（例如地形顶面的通用片）</summary>
        public bool tileFace;

        public bool HasMaterial => !string.IsNullOrEmpty(material);
        public float OffsetY => useOffset ? offsetY : 0f;

        public OutputEntry Clone() => (OutputEntry)MemberwiseClone();
    }

    [Serializable]
    public class OutputGroup
    {
        /// <summary>false=输出列表中全部Prefab；true=按权重随机输出一个</summary>
        public bool random;
        public List<OutputEntry> entries = new List<OutputEntry>();

        public OutputGroup Clone()
        {
            var g = new OutputGroup { random = random };
            foreach (var e in entries) g.entries.Add(e.Clone());
            return g;
        }
    }

    // ====================================================================== 规则

    /// <summary>
    /// 一条拓扑规则。所有生效的规则都会参与判定，每条命中的规则（每个命中的角度）都会输出。
    /// </summary>
    [Serializable]
    public class TopoRule
    {
        public string name = "";
        /// <summary>隐藏后规则不生效</summary>
        public bool hidden;

        /// <summary>正向旋转判定：下标 0=0°(原始) 1=90° 2=180° 3=270°</summary>
        public bool[] rotations = { true, false, false, false };
        /// <summary>镜像(按Y轴对称)后的旋转判定：下标 0=0°(镜像不旋转) 1=90° 2=180° 3=270°</summary>
        public bool[] mirrorRotations = { false, false, false, false };

        /// <summary>27 个格子条件，下标见 <see cref="TopoGrid.Index(int,int,int)"/></summary>
        public List<CellCondition> cells = new List<CellCondition>();

        /// <summary>正向 Prefab 输出</summary>
        public OutputGroup forward = new OutputGroup();
        /// <summary>镜像 Prefab 输出（为空时使用正向 Prefab 沿 X 轴翻转）</summary>
        public OutputGroup mirror = new OutputGroup();

        public TopoRule()
        {
            for (int i = 0; i < TopoGrid.CellCount; i++) cells.Add(new CellCondition());
        }

        public bool AnyMirror => mirrorRotations[0] || mirrorRotations[1] || mirrorRotations[2] || mirrorRotations[3];

        public bool IsTransformEnabled(GridTransform t)
        {
            return t.mirror ? mirrorRotations[t.rot & 3] : rotations[t.rot & 3];
        }

        /// <summary>按判定顺序返回启用的变换：正向 0°,90°,180°,270°，镜像 0°,90°,180°,270°</summary>
        public void GetEnabledTransforms(List<GridTransform> result)
        {
            result.Clear();
            for (int i = 0; i < 8; i++)
            {
                var t = GridTransform.FromIndex(i);
                if (IsTransformEnabled(t)) result.Add(t);
            }
        }

        public CellCondition GetCell(int dx, int dy, int dz) => cells[TopoGrid.Index(dx, dy, dz)];

        public void Sanitize()
        {
            name ??= "";
            if (rotations == null || rotations.Length != 4) rotations = Resize(rotations, true);
            if (mirrorRotations == null || mirrorRotations.Length != 4) mirrorRotations = Resize(mirrorRotations, false);
            cells ??= new List<CellCondition>();
            while (cells.Count < TopoGrid.CellCount) cells.Add(new CellCondition());
            if (cells.Count > TopoGrid.CellCount) cells.RemoveRange(TopoGrid.CellCount, cells.Count - TopoGrid.CellCount);
            for (int i = 0; i < cells.Count; i++)
            {
                cells[i] ??= new CellCondition();
                cells[i].Sanitize();
            }
            forward ??= new OutputGroup();
            mirror ??= new OutputGroup();
            forward.entries ??= new List<OutputEntry>();
            mirror.entries ??= new List<OutputEntry>();
            foreach (var e in forward.entries) SanitizeEntry(e);
            foreach (var e in mirror.entries) SanitizeEntry(e);
        }

        static void SanitizeEntry(OutputEntry e)
        {
            if (e == null) return;
            e.material ??= "";
            e.materialGuid ??= "";
        }

        static bool[] Resize(bool[] src, bool firstDefault)
        {
            var arr = new bool[4];
            if (src == null) arr[0] = firstDefault;
            else for (int i = 0; i < 4 && i < src.Length; i++) arr[i] = src[i];
            return arr;
        }

        public TopoRule Clone()
        {
            var r = JsonUtility.FromJson<TopoRule>(JsonUtility.ToJson(this));
            r.Sanitize();
            return r;
        }
    }

    // ====================================================================== 拓扑

    /// <summary>一个拓扑ID对应一个数据文件</summary>
    [Serializable]
    public class TopologyData
    {
        public int topologyId;
        public string name = "";
        public string desc = "";
        /// <summary>变体：所有规则都未命中时，改用该ID（资产ID）进行绘制。0=无变体</summary>
        public int variantId;
        public List<TopoRule> rules = new List<TopoRule>();

        /// <summary>编辑器内部：文件加载时的路径</summary>
        [NonSerialized] public string loadedPath;

        public void Sanitize()
        {
            name ??= "";
            desc ??= "";
            rules ??= new List<TopoRule>();
            for (int i = 0; i < rules.Count; i++)
            {
                rules[i] ??= new TopoRule();
                rules[i].Sanitize();
            }
        }
    }

    // ====================================================================== 3x3x3 网格工具

    public static class TopoGrid
    {
        public const int CellCount = 27;
        public const int CenterIndex = 13;

        /// <summary>dx: -1左 +1右；dy: -1下层 +1上层；dz: -1后 +1前</summary>
        public static int Index(int dx, int dy, int dz) => (dy + 1) * 9 + (dz + 1) * 3 + (dx + 1);
        public static int Index(Vector3Int o) => Index(o.x, o.y, o.z);

        public static Vector3Int Offset(int index)
        {
            int dy = index / 9 - 1;
            int r = index % 9;
            int dz = r / 3 - 1;
            int dx = r % 3 - 1;
            return new Vector3Int(dx, dy, dz);
        }

        public static string LayerName(int dy) => dy > 0 ? "上层" : dy < 0 ? "下层" : "当前层";

        public static string PosName(int dx, int dz)
        {
            if (dx == 0 && dz == 0) return "中";
            string a = dz > 0 ? "前" : dz < 0 ? "后" : "";
            string b = dx < 0 ? "左" : dx > 0 ? "右" : "";
            return a + b;
        }

        public static string CellName(int index)
        {
            var o = Offset(index);
            if (index == CenterIndex) return "当前格";
            return $"{LayerName(o.y)}·{PosName(o.x, o.z)}";
        }
    }

    /// <summary>规则变换：先镜像（X取反，即按Y轴对称）再绕Y轴顺时针旋转 rot*90°</summary>
    [Serializable]
    public struct GridTransform : IEquatable<GridTransform>
    {
        public int rot;
        public bool mirror;

        public GridTransform(int rot, bool mirror)
        {
            this.rot = rot & 3;
            this.mirror = mirror;
        }

        public static GridTransform FromIndex(int i) => new GridTransform(i & 3, i >= 4);
        public int Index => (mirror ? 4 : 0) + (rot & 3);
        public float AngleY => (rot & 3) * 90f;

        public Vector3Int Apply(Vector3Int o)
        {
            int x = mirror ? -o.x : o.x;
            int z = o.z;
            for (int i = 0; i < (rot & 3); i++)
            {
                int t = x; x = z; z = -t;
            }
            return new Vector3Int(x, o.y, z);
        }

        public static string AngleName(int rot) => ((rot & 3) * 90) + "°";
        public string DisplayName => (mirror ? "镜像" : "正向") + AngleName(rot);

        public bool Equals(GridTransform o) => rot == o.rot && mirror == o.mirror;
        public override bool Equals(object obj) => obj is GridTransform o && Equals(o);
        public override int GetHashCode() => Index;
    }

    // ====================================================================== 物体集合

    [Serializable]
    public class ObjectCollection
    {
        public int id;
        public string name = "新集合";
        public string desc = "";
        public List<int> ids = new List<int>();
    }

    [Serializable]
    public class CollectionsData
    {
        /// <summary>特殊集合ID：自身（当前绘制物体的ID；执行变体的拓扑时为变体ID）</summary>
        public const int SelfSetId = -1;

        public List<ObjectCollection> collections = new List<ObjectCollection>();

        public ObjectCollection Get(int id) => collections.Find(c => c.id == id);

        public int NextId()
        {
            int max = 0;
            foreach (var c in collections) max = Mathf.Max(max, c.id);
            return max + 1;
        }

        public void Sanitize()
        {
            collections ??= new List<ObjectCollection>();
            foreach (var c in collections)
            {
                c.ids ??= new List<int>();
                c.name ??= "";
                c.desc ??= "";
            }
        }
    }

    // ====================================================================== Prefab 配置

    [Serializable]
    public class PrefabEntry
    {
        public int prefabId;
        public string name = "";
        /// <summary>资源路径，如 Assets/GameResources/Grass/Grass_C.prefab</summary>
        public string path = "";
        /// <summary>编辑器用 GUID，路径失效时自动修复</summary>
        public string guid = "";
        /// <summary>模型轴心修正偏移（Prefab本地坐标）</summary>
        public Vector3 offset;
    }

    [Serializable]
    public class PrefabConfigData
    {
        public List<PrefabEntry> prefabs = new List<PrefabEntry>();

        public int NextId()
        {
            int max = 0;
            foreach (var p in prefabs) max = Mathf.Max(max, p.prefabId);
            return max + 1;
        }

        public void Sanitize()
        {
            prefabs ??= new List<PrefabEntry>();
            foreach (var p in prefabs)
            {
                p.name ??= "";
                p.path ??= "";
                p.guid ??= "";
            }
        }
    }
}
