using System;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// 物体一级类型。同时也是一列(同一格)中由下到上的摆放槽位：地形 → 地砖 → 地毯 → 家具。
    /// </summary>
    public enum ObjectType1
    {
        None = 0,
        Terrain = 1,   // 地形
        Tile = 2,      // 地砖
        Carpet = 3,    // 地毯
        Furniture = 4, // 家具
    }

    public static class TEDefine
    {
        /// <summary>每格的槽位数（= 一级类型数量）</summary>
        public const int SlotCount = 4;
        /// <summary>水平网格尺寸默认值</summary>
        public const float DefaultCellSize = 1f;
        /// <summary>层高：每 1.5 为一层（高度0=0层，高度1.5=1层）</summary>
        public const float DefaultLayerHeight = 1.5f;

        static readonly string[] s_DefaultType1Names = { "无", "地形", "地砖", "地毯", "家具" };
        static readonly string[] s_DefaultType1Desc =
        {
            "", "格子最下层，放入 Terrain 节点", "地形之上，放入 Terrain 节点", "地砖之上，放入 Item 节点", "最上层，放入 Item 节点",
        };

        /// <summary>一级类型名称来源（编辑器中指向资产表“一级类型”页签）</summary>
        public static Func<int, string> Type1NameProvider;

        public static bool IsValidType1(int t) => t >= 1 && t <= SlotCount;
        public static int SlotOfType1(int type1) => Mathf.Clamp(type1, 1, SlotCount) - 1;
        public static int Type1OfSlot(int slot) => slot + 1;

        public static string DefaultType1Name(int t) => (t >= 0 && t < s_DefaultType1Names.Length) ? s_DefaultType1Names[t] : $"未知({t})";
        public static string DefaultType1Desc(int t) => (t >= 0 && t < s_DefaultType1Desc.Length) ? s_DefaultType1Desc[t] : "";

        public static string Type1Name(int t)
        {
            if (IsValidType1(t) && Type1NameProvider != null)
            {
                var n = Type1NameProvider(t);
                if (!string.IsNullOrEmpty(n)) return n;
            }
            return DefaultType1Name(t);
        }

        public static string SlotName(int slot) => Type1Name(Type1OfSlot(slot));

        /// <summary>地形、地砖放入 Terrain 节点；地毯、家具放入 Item 节点</summary>
        public static bool SlotInTerrainRoot(int slot) => slot <= 1;

        /// <summary>按一级类型给出建议的 ID 段：地形1xxxxx 地砖2xxxxx 地毯3xxxxx 家具4xxxxx</summary>
        public static int IdBaseOfType1(int type1) => Mathf.Clamp(type1, 1, SlotCount) * 100000;
    }

    /// <summary>格子坐标 + 槽位</summary>
    [Serializable]
    public struct CellSlot : IEquatable<CellSlot>
    {
        public Vector3Int cell;
        public int slot;

        public CellSlot(Vector3Int cell, int slot)
        {
            this.cell = cell;
            this.slot = slot;
        }

        public bool Equals(CellSlot o) => cell == o.cell && slot == o.slot;
        public override bool Equals(object obj) => obj is CellSlot o && Equals(o);

        public override int GetHashCode()
        {
            unchecked
            {
                return (cell.x * 73856093) ^ (cell.y * 19349663) ^ (cell.z * 83492791) ^ (slot * 1000003);
            }
        }

        public override string ToString() => $"({cell.x},{cell.y},{cell.z})#{slot}";
    }
}
