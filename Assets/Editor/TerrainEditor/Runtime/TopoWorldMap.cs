using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>场景中摆放的一个逻辑物体（只记录数据，表现由拓扑求解生成）</summary>
    [Serializable]
    public class PlacedObject
    {
        public int x;
        /// <summary>层（高度 = layer * 层高）</summary>
        public int layer;
        public int z;
        public int assetId;
        /// <summary>槽位 0地形 1地砖 2地毯 3家具（= 一级类型-1）</summary>
        public int slot;
        /// <summary>摆放旋转 0..3（×90°），仅对无拓扑的物体生效，同时影响占据空间</summary>
        public int rot;

        public Vector3Int Cell => new Vector3Int(x, layer, z);
        public CellSlot Key => new CellSlot(Cell, slot);
        /// <summary>锚点 + 资产ID：同一格同一槽位允许放下多个占据范围不重叠的物体（如棚子下面放箱子）</summary>
        public (CellSlot cellSlot, int assetId) AnchorKey => (new CellSlot(Cell, slot), assetId);

        public PlacedObject Clone() => (PlacedObject)MemberwiseClone();
    }

    /// <summary>
    /// 拓扑世界数据组件。保存所有摆放数据，并维护占据空间缓存，供拓扑求解查询。
    /// 场景层级：TopoWorld / Terrain（地形+地砖） 、 TopoWorld / Item（地毯+家具）
    /// </summary>
    [DisallowMultipleComponent]
    public class TopoWorldMap : MonoBehaviour, ITopoWorldQuery
    {
        [Tooltip("水平网格尺寸")] public float cellSize = TEDefine.DefaultCellSize;
        [Tooltip("层高：每1.5为一层")] public float layerHeight = TEDefine.DefaultLayerHeight;
        public Transform terrainRoot;
        public Transform itemRoot;
        [Tooltip("场景数据文件（Assets相对路径），为空时使用 SceneData/<场景名>.json")]
        public string dataPath = "";
        [Tooltip("保存Unity场景时自动保存数据文件")]
        public bool autoSaveOnSceneSave = true;

        [SerializeField] List<PlacedObject> objects = new List<PlacedObject>();

        /// <summary>锚点格 + 槽位 → 锚定在这一格的物体（同一格可以有多个，只要占据不重叠）</summary>
        [NonSerialized] Dictionary<CellSlot, List<PlacedObject>> m_Anchors;
        [NonSerialized] Dictionary<CellSlot, PlacedObject> m_Occupy;
        [NonSerialized] Dictionary<PlacedObject, List<Vector3Int>> m_OccCells;
        [NonSerialized] bool m_CacheValid;
        [NonSerialized] TopoDatabase m_CacheDb;

        static readonly List<Vector3Int> s_Cells = new List<Vector3Int>();
        static readonly List<PlacedObject> s_AnchorTmp = new List<PlacedObject>();

        public IReadOnlyList<PlacedObject> Objects => objects;

        /// <summary>重建缓存时修正过数据（槽位/重复项），需要标记场景已修改</summary>
        [NonSerialized] public bool DataFixed;
        public int Count => objects.Count;

        // ------------------------------------------------------------ 坐标

        public Vector3 CellToLocal(Vector3Int c) => new Vector3(c.x * cellSize, c.y * layerHeight, c.z * cellSize);
        public Vector3 CellToWorld(Vector3Int c) => transform.TransformPoint(CellToLocal(c));
        public float LayerToWorldY(int layer) => transform.position.y + layer * layerHeight;

        public Vector3Int WorldToCell(Vector3 world, int layer)
        {
            var l = transform.InverseTransformPoint(world);
            return new Vector3Int(Mathf.RoundToInt(l.x / cellSize), layer, Mathf.RoundToInt(l.z / cellSize));
        }

        // ------------------------------------------------------------ 缓存

        public void InvalidateCache() => m_CacheValid = false;

        public void EnsureCache(TopoDatabase db)
        {
            if (m_CacheValid && m_CacheDb == db && m_Anchors != null) return;
            m_CacheDb = db;
            m_Anchors = new Dictionary<CellSlot, List<PlacedObject>>();
            m_Occupy = new Dictionary<CellSlot, PlacedObject>();
            m_OccCells = new Dictionary<PlacedObject, List<Vector3Int>>();

            for (int i = objects.Count - 1; i >= 0; i--)
            {
                var p = objects[i];
                if (p == null) { objects.RemoveAt(i); continue; }
                // 槽位以资产表的一级类型为准（资产表修改了一级类型后自动修正）
                var a = db?.GetAsset(p.assetId);
                if (a != null && TEDefine.IsValidType1(a.type1) && a.Slot != p.slot)
                {
                    p.slot = a.Slot;
                    DataFixed = true;
                }
                // 同一格同一槽位可以放下多个不同的物体（占据不重叠）；只去掉锚点、资产都相同的重复数据
                bool hasList = m_Anchors.TryGetValue(p.Key, out var same);
                if (hasList && same.Exists(o => o.assetId == p.assetId)) { objects.RemoveAt(i); DataFixed = true; continue; }
                if (!hasList)
                {
                    same = new List<PlacedObject>();
                    m_Anchors.Add(p.Key, same);
                }
                same.Add(p);
            }
            foreach (var p in objects) AddOccupy(db, p);
            m_CacheValid = true;
        }

        void AddOccupy(TopoDatabase db, PlacedObject p)
        {
            var asset = db?.GetAsset(p.assetId);
            var cells = new List<Vector3Int>();
            if (asset != null) OccupyUtil.GetCells(asset.occupy, p.Cell, p.rot, cellSize, layerHeight, cells);
            else cells.Add(p.Cell);
            m_OccCells[p] = cells;
            foreach (var c in cells)
            {
                var k = new CellSlot(c, p.slot);
                if (!m_Occupy.ContainsKey(k)) m_Occupy[k] = p;
            }
        }

        void RemoveOccupy(PlacedObject p)
        {
            if (!m_OccCells.TryGetValue(p, out var cells)) return;
            foreach (var c in cells)
            {
                var k = new CellSlot(c, p.slot);
                if (m_Occupy.TryGetValue(k, out var o) && o == p) m_Occupy.Remove(k);
            }
            m_OccCells.Remove(p);
        }

        // ------------------------------------------------------------ 查询

        public int GetAssetAt(Vector3Int cell, int slot)
        {
            if (m_Occupy == null) return 0;
            return m_Occupy.TryGetValue(new CellSlot(cell, slot), out var p) ? p.assetId : 0;
        }

        /// <summary>获取占据该格该槽位的物体（可能是多格物体的非锚点格）</summary>
        public PlacedObject GetOwner(Vector3Int cell, int slot)
        {
            if (m_Occupy == null) return null;
            return m_Occupy.TryGetValue(new CellSlot(cell, slot), out var p) ? p : null;
        }

        /// <summary>锚定在这一格这一槽位的第一个物体</summary>
        public PlacedObject GetAnchor(Vector3Int cell, int slot)
        {
            if (m_Anchors == null || !m_Anchors.TryGetValue(new CellSlot(cell, slot), out var list) || list.Count == 0) return null;
            return list[0];
        }

        /// <summary>锚定在这一格这一槽位的指定资产</summary>
        public PlacedObject GetAnchor(Vector3Int cell, int slot, int assetId)
        {
            if (m_Anchors == null || !m_Anchors.TryGetValue(new CellSlot(cell, slot), out var list)) return null;
            for (int i = 0; i < list.Count; i++)
                if (list[i].assetId == assetId) return list[i];
            return null;
        }

        /// <summary>锚定在这一格这一槽位的所有物体</summary>
        public void GetAnchors(Vector3Int cell, int slot, List<PlacedObject> result)
        {
            result.Clear();
            if (m_Anchors != null && m_Anchors.TryGetValue(new CellSlot(cell, slot), out var list)) result.AddRange(list);
        }

        /// <summary>锚定在这一格（所有槽位）的所有物体</summary>
        public void GetAnchors(Vector3Int cell, List<PlacedObject> result)
        {
            result.Clear();
            if (m_Anchors == null) return;
            for (int s = 0; s < TEDefine.SlotCount; s++)
                if (m_Anchors.TryGetValue(new CellSlot(cell, s), out var list)) result.AddRange(list);
        }

        void AddAnchor(PlacedObject p)
        {
            if (!m_Anchors.TryGetValue(p.Key, out var list))
            {
                list = new List<PlacedObject>();
                m_Anchors.Add(p.Key, list);
            }
            list.Add(p);
        }

        void RemoveAnchor(PlacedObject p)
        {
            if (m_Anchors == null || !m_Anchors.TryGetValue(p.Key, out var list)) return;
            list.Remove(p);
            if (list.Count == 0) m_Anchors.Remove(p.Key);
        }

        public List<Vector3Int> GetOccupiedCells(PlacedObject p)
        {
            return m_OccCells != null && m_OccCells.TryGetValue(p, out var c) ? c : null;
        }

        static readonly int TerrainSlot = TEDefine.SlotOfType1((int)ObjectType1.Terrain);

        /// <summary>
        /// 地形保留替换：在同一格画另一种地形时，直接替换掉锚点在这一格的地形（含「补全下层」换掉下方的地形）。
        /// 其它槽位（地砖/地毯/家具）没有替换，占据范围重叠就阻挡
        /// </summary>
        public static bool ReplacesSameAnchor(int slot) => slot == TerrainSlot;

        /// <summary>
        /// 检查放置阻挡：同槽位、占据范围重叠的物体都算阻挡。
        /// 例外：地形槽位中锚点就在这一格的地形会被替换，不算阻挡。
        /// ignore：忽略这个物体（变体替换时忽略被替换的物体本身）。
        /// </summary>
        public bool CanPlace(TopoDatabase db, Vector3Int cell, AssetRow asset, int rot, List<PlacedObject> conflicts,
            PlacedObject ignore = null)
        {
            EnsureCache(db);
            conflicts?.Clear();
            int slot = asset.Slot;
            bool replace = ReplacesSameAnchor(slot);
            OccupyUtil.GetCells(asset.occupy, cell, rot, cellSize, layerHeight, s_Cells);
            bool ok = true;
            foreach (var c in s_Cells)
            {
                if (!m_Occupy.TryGetValue(new CellSlot(c, slot), out var owner)) continue;
                if (owner == ignore) continue;
                if (replace && owner.Cell == cell) continue;
                ok = false;
                if (conflicts != null && !conflicts.Contains(owner)) conflicts.Add(owner);
            }
            return ok;
        }

        // ------------------------------------------------------------ 修改（调用前请 Undo.RecordObject）

        /// <summary>
        /// 放置物体。返回 null 表示被占据冲突阻止（forceReplace=false 时）。
        /// changedCells 输出所有受影响的格子（用于刷新周围拓扑）。
        /// </summary>
        public PlacedObject Place(TopoDatabase db, Vector3Int cell, AssetRow asset, int rot, bool forceReplace,
            List<Vector3Int> changedCells)
        {
            EnsureCache(db);
            int slot = asset.Slot;
            rot &= 3;
            var existing = GetAnchor(cell, slot, asset.id);
            // 已经是这个物体（同资产、同朝向）：什么也不做
            if (existing != null && existing.rot == rot) return existing;

            // 占据范围有重叠就阻挡（地形除外，见 ReplacesSameAnchor）。
            // forceReplace 只给内部的自动同步（地砖等）用
            var conflicts = new List<PlacedObject>();
            if (!CanPlace(db, cell, asset, rot, conflicts))
            {
                if (!forceReplace) return null;
                foreach (var o in conflicts) Remove(o, changedCells);
            }
            if (ReplacesSameAnchor(slot))
            {
                // 地形：替换掉锚点在这一格的地形
                GetAnchors(cell, slot, s_AnchorTmp);
                foreach (var o in s_AnchorTmp) Remove(o, changedCells);
            }
            else if (existing != null) Remove(existing, changedCells);

            var p = new PlacedObject { x = cell.x, layer = cell.y, z = cell.z, assetId = asset.id, slot = slot, rot = rot };
            objects.Add(p);
            AddAnchor(p);
            AddOccupy(db, p);
            if (changedCells != null) changedCells.AddRange(m_OccCells[p]);
            return p;
        }

        public bool Remove(PlacedObject p, List<Vector3Int> changedCells)
        {
            if (p == null) return false;
            if (m_OccCells != null && m_OccCells.TryGetValue(p, out var cells) && changedCells != null)
                changedCells.AddRange(cells);
            // 锚点格也要刷新：中空物体的锚点可能不在自己的占据范围内，不刷新的话实例会留在场景里
            changedCells?.Add(p.Cell);
            RemoveOccupy(p);
            RemoveAnchor(p);
            return objects.Remove(p);
        }

        public bool RemoveAt(TopoDatabase db, Vector3Int cell, int slot, List<Vector3Int> changedCells)
        {
            EnsureCache(db);
            return Remove(GetOwner(cell, slot), changedCells);
        }

        public void ClearAll()
        {
            objects.Clear();
            InvalidateCache();
        }

        public void SetAll(List<PlacedObject> list)
        {
            objects = new List<PlacedObject>();
            if (list != null) foreach (var p in list) if (p != null) objects.Add(p.Clone());
            InvalidateCache();
        }

        /// <summary>最上层的物体（家具 > 地毯 > 地砖 > 地形）</summary>
        public PlacedObject GetTopmost(Vector3Int cell)
        {
            for (int s = TEDefine.SlotCount - 1; s >= 0; s--)
            {
                var p = GetOwner(cell, s);
                if (p != null) return p;
            }
            return null;
        }

        void OnValidate() => InvalidateCache();
    }
}
